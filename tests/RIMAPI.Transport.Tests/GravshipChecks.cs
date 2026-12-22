using System.Net;
using System.Text.Json;
using RIMAPI.Controllers;
using RIMAPI.Core;
using RIMAPI.Models;
using RIMAPI.Services;

internal static class GravshipChecks
{
    private const string Path = "/api/v1/map/gravship";

    public static Router CreateRouter()
    {
        var controller = new GravshipController(new FixtureService());
        var router = new Router();
        router.AddRoute("GET", Path, controller.GetGravshipStatus);
        router.AddRoute("POST", Path + "/pilot", controller.OrderPilot);
        return router;
    }

    public static async Task Run(HttpClient client)
    {
        foreach (var (query, status, code) in new[]
        {
            ("", 400, "validation_error"),
            ("?map_id=invalid", 400, "validation_error"),
            ("?map_id=2147483648", 400, "validation_error"),
            ("?map_id=0", 404, "not_found"),
            ("?map_id=8", 409, "conflict"),
        })
        {
            using var failure = await client.GetAsync(Path + query);
            using var body = JsonDocument.Parse(await failure.Content.ReadAsStringAsync());
            Require((int)failure.StatusCode == status && body.RootElement.GetProperty("error_code").GetString() == code,
                $"gravship status {query} should return {status}/{code}");
        }

        using var response = await client.GetAsync(Path + "?map_id=7");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Require(data.GetProperty("map_id").GetInt32() == 7, "map ID passed to service");
        Require(data.GetProperty("cooldown_ticks_remaining").GetInt32() == 200 &&
            !data.GetProperty("can_use_pilot_console").GetBoolean(), "cooldown and console availability");
        Require(!data.GetProperty("colonists")[0].GetProperty("is_onboard").GetBoolean(), "off-ship colonist");
        Require(data.GetProperty("cargo")[0].GetProperty("def_name").GetString() == "Steel", "cargo definition");
        Console.WriteLine("PASS gravship status query, manifest and error contracts");

        foreach (var (query, status, code) in new[]
        {
            ("?pawn_id=10", 400, "validation_error"),
            ("?map_id=7", 400, "validation_error"),
            ("?map_id=7&pawn_id=1.5", 400, "validation_error"),
            ("?map_id=7&pawn_id=99", 404, "not_found"),
            ("?map_id=0&pawn_id=10", 404, "not_found"),
            ("?map_id=7&pawn_id=11", 409, "conflict"),
            ("?map_id=7&pawn_id=10", 200, null),
        })
        {
            using var order = await client.PostAsync(Path + "/pilot" + query, null);
            using var body = JsonDocument.Parse(await order.Content.ReadAsStringAsync());
            var root = body.RootElement;
            Require((int)order.StatusCode == status, $"pilot order {query} should return {status}");
            Require(root.GetProperty("success").GetBoolean() == (status == 200), "pilot order success");
            if (code != null) Require(root.GetProperty("error_code").GetString() == code, "pilot order error code");
        }
        Console.WriteLine("PASS gravship pilot order parameters, conflicts and acceptance");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FixtureService : IGravshipService
    {
        public ApiResult OrderPilot(int mapId, int pawnId)
        {
            if (mapId != 7 || (pawnId != 10 && pawnId != 11)) return ApiResult.NotFound("Missing map or pawn.");
            return pawnId == 11 ? ApiResult.Fail("Busy.", HttpStatusCode.Conflict) : ApiResult.Ok();
        }

        public ApiResult<GravshipStatusDto> GetStatus(int mapId)
        {
            if (mapId == 8) return ApiResult<GravshipStatusDto>.Fail("Game loading.", HttpStatusCode.Conflict);
            if (mapId != 7) return ApiResult<GravshipStatusDto>.NotFound("No ship.");
            return ApiResult<GravshipStatusDto>.Ok(new GravshipStatusDto
            {
                MapId = mapId,
                CooldownTicksRemaining = 200,
                HasPilotConsole = true,
                CanUsePilotConsole = false,
                Colonists = new() { new GravshipColonistDto { PawnId = 10, IsOnboard = false } },
                Cargo = new() { new GravshipCargoDto { DefName = "Steel", Count = 75 } }
            });
        }
    }
}
