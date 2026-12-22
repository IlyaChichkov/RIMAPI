using System;
using System.Linq;
using System.Net;
using System.Text;
using RIMAPI.Core;
using RIMAPI.Helpers;
using RIMAPI.Models;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace RIMAPI.Services
{
    public class GravshipService : IGravshipService
    {
        private static ApiResult FindShip(int mapId, out Building_GravEngine engine)
        {
            engine = null;
            if (!ModsConfig.OdysseyActive)
                return ApiResult.Fail("Odyssey is not active.", HttpStatusCode.Conflict);
            if (LongEventHandler.AnyEventNowOrWaiting || Current.ProgramState != ProgramState.Playing ||
                Current.Game == null || WorldComponent_GravshipController.CutsceneInProgress)
                return ApiResult.Fail("A stable playing game is required.", HttpStatusCode.Conflict);

            var map = MapHelper.GetMapByID(mapId);
            if (map == null)
                return ApiResult.NotFound($"Map not found: {mapId}");

            // The engine utility can also return a minified engine. Only a placed player ship has a manifest.
            engine = map.listerBuildings.allBuildingsColonist.OfType<Building_GravEngine>().FirstOrDefault();
            return engine == null ? ApiResult.NotFound($"No player gravship on map {mapId}.") : null;
        }

        public ApiResult OrderPilot(int mapId, int pawnId)
        {
            var invalid = FindShip(mapId, out var engine);
            if (invalid != null) return invalid;
            if (engine.Map != Find.CurrentMap || !Current.Game.PlayerHasControl || Find.TickManager.ForcePaused ||
                Find.TilePicker.Active)
                return ApiResult.Fail("Select the ship map and close blocking dialogs first.", HttpStatusCode.Conflict);

            var colonists = engine.Map.mapPawns.FreeColonistsSpawned;
            var pawn = colonists.FirstOrDefault(p => p.thingIDNumber == pawnId);
            if (pawn == null)
                return ApiResult.NotFound($"No spawned free colonist {pawnId} on map {mapId}.");
            if (colonists.Any(p => p.CurJobDef == JobDefOf.PilotConsole))
                return ApiResult.Fail("A pilot is already using a console.", HttpStatusCode.Conflict);
            if (!pawn.IsColonistPlayerControlled || pawn.Downed || pawn.Drafted || !pawn.jobs.IsCurrentJobPlayerInterruptible())
                return ApiResult.Fail("The colonist is unavailable for piloting.", HttpStatusCode.Conflict);

            // Let the game check skill, reachability and launch restrictions through its own pilot option.
            var console = engine.GravshipComponents.OfType<CompPilotConsole>()
                .FirstOrDefault(c => c.CanUseNow().Accepted && pawn.CanReserve(c.parent) &&
                    c.CompFloatMenuOptions(pawn).Any(option => !option.Disabled && option.action != null));
            if (console == null)
                return ApiResult.Fail("No available pilot console for this colonist.", HttpStatusCode.Conflict);

            var job = JobMaker.MakeJob(JobDefOf.PilotConsole, console.parent);
            return pawn.jobs.TryTakeOrderedJob(job)
                ? ApiResult.Ok()
                : ApiResult.Fail("The game rejected the pilot job.", HttpStatusCode.Conflict);
        }

        public ApiResult<GravshipRouteDto> GetRoute(int mapId, int tileId)
        {
            var invalid = FindShip(mapId, out var engine);
            if (invalid != null)
                return ApiResult<GravshipRouteDto>.Fail(invalid.Errors[0], invalid.StatusCode, invalid.ErrorCode);

            var surface = Find.WorldGrid.Surface;
            if (tileId < 0 || tileId >= surface.TilesCount)
                return ApiResult<GravshipRouteDto>.NotFound($"Surface tile not found: {tileId}");

            var origin = engine.Map.Tile;
            var destination = new PlanetTile(tileId, surface);
            if (destination == origin || Find.WorldObjects.AnyMapParentAt(destination))
                return ApiResult<GravshipRouteDto>.Fail("Choose an empty surface tile.", HttpStatusCode.Conflict);
            var reason = new StringBuilder();
            if (!TileFinder.IsValidTileForNewSettlement(destination, reason, true))
                return ApiResult<GravshipRouteDto>.Fail(reason.ToString(), HttpStatusCode.Conflict);

            // FuelPerTile already accounts for the engine's fuel savings. Layer changes can add a fixed cost.
            if (!GravshipUtility.TryGetPathFuelCost(origin, destination, out float cost, out int distance,
                engine.FuelPerTile, 1f))
                return ApiResult<GravshipRouteDto>.Fail("No gravship path to this tile.", HttpStatusCode.Conflict);

            int maxDistance = (int)Math.Floor(engine.MaxLaunchDistance / surface.Def.rangeDistanceFactor);
            float fuel = engine.TotalFuel;
            return ApiResult<GravshipRouteDto>.Ok(new GravshipRouteDto
            {
                MapId = mapId,
                TileId = tileId,
                Distance = distance,
                MaxDistance = maxDistance,
                FuelCost = cost,
                FuelAvailable = fuel,
                IsInRange = distance <= maxDistance,
                HasEnoughFuel = cost <= fuel
            });
        }

        public ApiResult<GravshipStatusDto> GetStatus(int mapId)
        {
            var invalid = FindShip(mapId, out var engine);
            if (invalid != null)
                return ApiResult<GravshipStatusDto>.Fail(invalid.Errors[0], invalid.StatusCode, invalid.ErrorCode);

            var map = engine.Map;
            int tick = Find.TickManager.TicksGame;
            var consoles = engine.GravshipComponents.OfType<CompPilotConsole>().ToList();
            var cells = engine.ValidSubstructure;
            return ApiResult<GravshipStatusDto>.Ok(new GravshipStatusDto
            {
                MapId = map.uniqueID,
                GameTick = tick,
                EngineId = engine.thingIDNumber,
                Fuel = engine.TotalFuel,
                FuelCapacity = engine.MaxFuel,
                MaxLaunchDistance = engine.MaxLaunchDistance,
                CooldownTicksRemaining = Math.Max(0, engine.cooldownCompleteTick - tick),
                HasPilotConsole = consoles.Count > 0,
                CanUsePilotConsole = consoles.Any(console => console.CanUseNow().Accepted),
                Colonists = map.mapPawns.FreeColonistsSpawned
                    .OrderBy(pawn => pawn.thingIDNumber)
                    .Select(pawn => new GravshipColonistDto
                    {
                        PawnId = pawn.thingIDNumber,
                        IsOnboard = cells.Contains(pawn.Position)
                    }).ToList(),
                Cargo = cells.Where(cell => !cell.Fogged(map))
                    .SelectMany(cell => cell.GetThingList(map)
                        .Where(thing => thing.def.category == ThingCategory.Item && thing.Position == cell))
                    .GroupBy(thing => thing.def.defName, StringComparer.Ordinal)
                    .OrderBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => new GravshipCargoDto
                    {
                        DefName = group.Key,
                        Count = group.Sum(thing => thing.stackCount)
                    }).ToList()
            });
        }
    }
}
