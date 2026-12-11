using System.Net;
using Newtonsoft.Json;
using RIMAPI.Models;
using RIMAPI.Services;

internal static class GameStepChecks
{
    public static async Task Run()
    {
        foreach (var json in new[] { "{\"ticks\":1.5}", "{\"ticks\":1.0}", "{\"ticks\":\"60\"}",
            "{\"ticks\":true}", "{\"ticks\":[]}", "{\"ticks\":2147483648}" })
        {
            try
            {
                JsonConvert.DeserializeObject<GameStepRequestDto>(json);
                throw new Exception("A non-integer JSON count was accepted: " + json);
            }
            catch (JsonException) { }
        }
        Require(JsonConvert.DeserializeObject<GameStepRequestDto>("{\"ticks\":60}").Ticks == 60,
            "A JSON integer is accepted exactly");

        var driver = new Driver();
        var service = new GameStepService(driver);
        foreach (int? count in new int?[] { null, -1, 0, 60001 })
            Require((await service.Step(new() { Ticks = count })).StatusCode == HttpStatusCode.BadRequest,
                "Missing and out-of-range counts fail before changing time");
        Require((await service.Step(null)).StatusCode == HttpStatusCode.BadRequest, "A body is required");
        Require(driver.Tick == 21 && !service.IsStepping, "Validation has no tick side effect");
        driver.IsPaused = false;
        Require((await service.Step(new() { Ticks = 1 })).StatusCode == HttpStatusCode.Conflict,
            "A running game must first be paused");
        driver.IsPaused = true;
        driver.UnavailableReason = "blocking dialog";
        Require((await service.Step(new() { Ticks = 1 })).StatusCode == HttpStatusCode.Conflict,
            "A dialog blocks stepping without advancing time");
        driver.UnavailableReason = null;

        var pending = service.Step(new() { Ticks = 250 });
        Require(!pending.IsCompleted && driver.Tick == 21, "Request acceptance does not synchronously tick the game");
        Require((await service.Step(new() { Ticks = 1 })).StatusCode == HttpStatusCode.Conflict,
            "Concurrent steps cannot consume ticks");
        service.ProcessPending();
        Require(driver.Tick > 21 && driver.Tick <= 121 && !pending.IsCompleted,
            "A frame yields within 100 ticks, leaving reads and other requests possible");
        while (!pending.IsCompleted) service.ProcessPending();
        var result = await pending;
        Require(result.Success && result.Data.StartTick == 21 && result.Data.EndTick == 271 &&
            result.Data.TicksAdvanced == 250 && result.Data.IsPaused && driver.IsPaused,
            "Exactly the requested ticks execute and the response confirms pause");
        service.ProcessPending();
        Require(driver.Tick == 271, "Finished steps never keep ticking");
        pending = service.Step(new() { Ticks = 1 });
        service.ProcessPending();
        Require((await pending).Data.EndTick == 272, "Sequential steps use the actual previous end tick");

        pending = service.Step(new() { Ticks = 1000 });
        service.ProcessPending();
        int partial = driver.Tick - 272;
        driver.UnavailableReason = "dialog opened";
        service.ProcessPending();
        result = await pending;
        Require(result.StatusCode == HttpStatusCode.Conflict && result.Data.TicksAdvanced == partial &&
            result.Data.IsPaused && !service.IsStepping, "Interrupted steps report partial progress and stop");
        driver.UnavailableReason = null;

        pending = service.Step(new() { Ticks = 1 });
        driver.Tick++;
        service.ProcessPending();
        Require((await pending).StatusCode == HttpStatusCode.Conflict,
            "An external tick change is not counted as our step");

        pending = service.Step(new() { Ticks = 1 });
        driver.Game = new object();
        driver.IsPaused = false;
        int pauses = driver.PauseCalls;
        service.ProcessPending();
        result = await pending;
        Require(!result.Success && result.Data.TicksAdvanced == 0 && !result.Data.IsPaused && driver.PauseCalls == pauses,
            "A replacement game is neither advanced nor paused");
        driver.IsPaused = true;

        driver.AfterTick = () => throw new InvalidOperationException("tick fixture");
        pending = service.Step(new() { Ticks = 10 });
        service.ProcessPending();
        result = await pending;
        Require(result.StatusCode == HttpStatusCode.InternalServerError && result.Data.TicksAdvanced == 1 &&
            result.Data.IsPaused && !service.IsStepping, "A throwing tick reports real partial progress and releases the operation");
        driver.AfterTick = () => driver.IsPaused = false;
        pending = service.Step(new() { Ticks = 1 });
        service.ProcessPending();
        result = await pending;
        Require(result.StatusCode == HttpStatusCode.Conflict && result.Data.TicksAdvanced == 1 && driver.IsPaused,
            "A mod changing speed on the final tick does not produce a false success");

        driver.AfterTick = () => driver.Tick += 1999;
        pending = service.Step(new() { Ticks = 10 });
        service.ProcessPending();
        result = await pending;
        Require(!result.Success && result.Data.TicksAdvanced == 2000,
            "Nonstandard tick increments stop rather than looping past the target");
        driver.AfterTick = null;
        driver.Tick = int.MaxValue;
        Require((await service.Step(new() { Ticks = 1 })).StatusCode == HttpStatusCode.BadRequest,
            "Tick counter overflow is rejected before execution");
        driver.Tick = 21;

        var timedService = new GameStepService(driver, TimeSpan.FromMilliseconds(20));
        pending = timedService.Step(new() { Ticks = 1000 });
        timedService.ProcessPending();
        partial = driver.Tick - 21;
        await Task.Delay(30);
        timedService.ProcessPending();
        result = await pending;
        Require(result.StatusCode == HttpStatusCode.GatewayTimeout && result.ErrorCode == "operation_timeout" &&
            result.Data.TicksAdvanced == partial && result.Data.IsPaused && !timedService.IsStepping,
            "Timeout cancels further ticking and returns progress");
        timedService.ProcessPending();
        Require(driver.Tick == 21 + partial, "No ticks execute after the timeout response");

        pending = service.Step(new() { Ticks = 1 });
        service.Cancel();
        Require(!(await pending).Success && (await pending).Data.TicksAdvanced == 0 && !service.IsStepping,
            "Server shutdown releases the pending step without executing it");
        driver.Tick = 21;
        pending = service.Step(new() { Ticks = 60000 });
        while (!pending.IsCompleted) service.ProcessPending();
        result = await pending;
        Require(result.Success && result.Data.EndTick == 60021 && result.Data.TicksAdvanced == 60000,
            "The maximum accepted count completes without an off-by-one error");
        Console.WriteLine("PASS time stepping: exact ticks, frame budget, strict input, conflicts, interruption, errors, pause, overflow and timeout");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private sealed class Driver : IGameStepDriver
    {
        public object Game { get; set; } = new object();
        public int Tick { get; set; } = 21;
        public bool IsPaused { get; set; } = true;
        public string UnavailableReason { get; set; }
        public int PauseCalls;
        public Action AfterTick;
        public void TickOnce() { Tick++; AfterTick?.Invoke(); }
        public void Pause() { PauseCalls++; IsPaused = true; }
    }
}
