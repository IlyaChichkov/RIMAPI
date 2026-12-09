using System.Net;
using RIMAPI.Core;
using RIMAPI.Models;

internal static class GameCompletionChecks
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static GameStateDto State() => new GameStateDto { ProgramState = "Playing", GameTick = 42, MapCount = 1 };

    public static async Task Run()
    {
        var oldGame = new object();
        var newGame = new object();
        var start = new GameCompletionWaiter("start", null, oldGame, TimeSpan.FromSeconds(5));
        start.CheckReady(oldGame, false, true, 1, State);
        Require(!start.Task.IsCompleted, "The old Playing game does not complete a queued start");
        start.MarkStarted();
        start.ExpectGame(newGame);
        start.GameInitialized(oldGame, false);
        start.CheckReady(oldGame, true, true, 1, State);
        Require(!start.Task.IsCompleted, "An unrelated/old game is not the initialized target");
        start.GameInitialized(newGame, false);
        start.CheckReady(newGame, true, true, 1, () => throw new Exception("State read while long events run"));
        Require(!start.Task.IsCompleted, "Lifecycle completion still waits for long-event finalization");
        start.CheckReady(newGame, false, true, 1, State);
        Require((await start.Task).Data.GameTick == 42, "A ready new game returns its actual state");

        var load = new GameCompletionWaiter("load", "Baseline", oldGame, TimeSpan.FromSeconds(5));
        load.MarkStarted();
        load.GameInitialized(newGame, true);
        load.LoadFinished("OtherSave", newGame, null);
        Require(!load.Task.IsCompleted, "Another save's lifecycle cannot finish the requested load");
        load.LoadFinished("Baseline", newGame, null);
        load.CheckReady(newGame, false, true, 0, () => new GameStateDto { ProgramState = "Playing", MapCount = 0 });
        Require((await load.Task).Success && (await load.Task).Data.MapCount == 0,
            "Loading a valid mapless/caravan game is allowed");

        var replaced = new GameCompletionWaiter("devquick", null, oldGame, TimeSpan.FromSeconds(5));
        replaced.MarkStarted();
        replaced.ExpectGame(newGame);
        replaced.GameInitialized(newGame, false);
        replaced.CheckReady(new object(), false, true, 1, State);
        Require(!(await replaced.Task).Success, "A different game cannot satisfy the postcondition");

        var missingMap = new GameCompletionWaiter("start", null, oldGame, TimeSpan.FromSeconds(5));
        missingMap.MarkStarted();
        missingMap.ExpectGame(newGame);
        missingMap.GameInitialized(newGame, false);
        missingMap.CheckReady(newGame, false, true, 0, State);
        Require(!(await missingMap.Task).Success, "Starting a game requires its generated map");

        var failed = new GameCompletionWaiter("load", "Broken", oldGame, TimeSpan.FromSeconds(5));
        failed.MarkStarted();
        failed.GameInitialized(newGame, true);
        failed.LoadFinished("Broken", newGame, new Exception("load fixture failure"));
        failed.CheckReady(newGame, false, true, 1, State);
        Require(!(await failed.Task).Success && (await failed.Task).Errors[0].Contains("load fixture failure"),
            "A loader failure after Game.LoadGame is not reported as success");

        var incomplete = new GameCompletionWaiter("load", "NoGameNode", oldGame, TimeSpan.FromSeconds(5));
        incomplete.MarkStarted();
        incomplete.LoadFinished("NoGameNode", newGame, null);
        Require(!(await incomplete.Task).Success, "A loader returning without game initialization fails");

        var timeout = new GameCompletionWaiter("load", "PendingDialog", oldGame, TimeSpan.FromMilliseconds(20));
        var timeoutResult = await timeout.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Require(timeoutResult.StatusCode == HttpStatusCode.GatewayTimeout && timeoutResult.ErrorCode == "operation_timeout",
            "An unconfirmed/delayed operation has a bounded wait and an explicit timeout");
        timeout.MarkStarted();
        timeout.GameInitialized(newGame, true);
        timeout.LoadFinished("PendingDialog", newGame, null);
        timeout.CheckReady(newGame, false, true, 1, State);
        Require(ReferenceEquals(timeoutResult, await timeout.Task), "A late completion cannot replace a returned timeout");
        Console.WriteLine("PASS game completion: target identity, nested events, save correlation, mapless load, failures and timeout");
    }
}
