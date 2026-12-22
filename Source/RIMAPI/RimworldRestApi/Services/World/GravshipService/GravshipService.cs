using System;
using System.Linq;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Helpers;
using RIMAPI.Models;
using RimWorld;
using Verse;

namespace RIMAPI.Services
{
    public class GravshipService : IGravshipService
    {
        public ApiResult<GravshipStatusDto> GetStatus(int mapId)
        {
            if (!ModsConfig.OdysseyActive)
                return ApiResult<GravshipStatusDto>.Fail("Odyssey is not active.", HttpStatusCode.Conflict);
            if (LongEventHandler.AnyEventNowOrWaiting || Current.ProgramState != ProgramState.Playing ||
                Current.Game == null || WorldComponent_GravshipController.CutsceneInProgress)
                return ApiResult<GravshipStatusDto>.Fail("A stable playing game is required.", HttpStatusCode.Conflict);

            var map = MapHelper.GetMapByID(mapId);
            if (map == null)
                return ApiResult<GravshipStatusDto>.NotFound($"Map not found: {mapId}");

            // The engine utility can also return a minified engine. Only a placed player ship has a manifest.
            var engine = map.listerBuildings.allBuildingsColonist.OfType<Building_GravEngine>().FirstOrDefault();
            if (engine == null)
                return ApiResult<GravshipStatusDto>.NotFound($"No player gravship on map {mapId}.");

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
