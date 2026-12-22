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
        router.AddRoute("GET", Path + "/route", controller.GetGravshipRoute);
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

        foreach (var (query, status, code) in new[]
        {
            ("?tile_id=42", 400, "validation_error"),
            ("?map_id=7", 400, "validation_error"),
            ("?map_id=7&tile_id=2.5", 400, "validation_error"),
            ("?map_id=7&tile_id=2147483648", 400, "validation_error"),
            ("?map_id=7&tile_id=-1", 404, "not_found"),
            ("?map_id=0&tile_id=42", 404, "not_found"),
            ("?map_id=7&tile_id=9", 409, "conflict"),
        })
        {
            using var failure = await client.GetAsync(Path + "/route" + query);
            using var body = JsonDocument.Parse(await failure.Content.ReadAsStringAsync());
            Require((int)failure.StatusCode == status && body.RootElement.GetProperty("error_code").GetString() == code,
                $"gravship route {query} should return {status}/{code}");
        }

        using var preview = await client.GetAsync(Path + "/route?map_id=7&tile_id=42");
        preview.EnsureSuccessStatusCode();
        using var routeJson = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        var route = routeJson.RootElement.GetProperty("data");
        Require(route.GetProperty("map_id").GetInt32() == 7 && route.GetProperty("tile_id").GetInt32() == 42,
            "map and destination passed to service");
        Require(route.GetProperty("fuel_cost").GetSingle() == 225.5f &&
            route.GetProperty("fuel_available").GetSingle() == 400, "route fuel estimate");
        Require(!route.GetProperty("is_in_range").GetBoolean() &&
            route.GetProperty("has_enough_fuel").GetBoolean(), "range and fuel are independent");
        Console.WriteLine("PASS gravship route query, fuel, range and error contracts");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FixtureService : IGravshipService
    {
        public ApiResult<GravshipRouteDto> GetRoute(int mapId, int tileId)
        {
            if (mapId != 7 || tileId < 0) return ApiResult<GravshipRouteDto>.NotFound("Missing map or tile.");
            if (tileId == 9) return ApiResult<GravshipRouteDto>.Fail("Occupied.", HttpStatusCode.Conflict);
            return ApiResult<GravshipRouteDto>.Ok(new GravshipRouteDto
            {
                MapId = mapId,
                TileId = tileId,
                Distance = 23,
                MaxDistance = 20,
                FuelCost = 225.5f,
                FuelAvailable = 400,
                IsInRange = false,
                HasEnoughFuel = true
            });
        }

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
