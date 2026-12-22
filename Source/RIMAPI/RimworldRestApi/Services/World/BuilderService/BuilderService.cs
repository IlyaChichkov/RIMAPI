using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Helpers;
using RIMAPI.Models;
using RimWorld;
using UnityEngine;
using Verse;

namespace RIMAPI.Services
{
    public class BuilderService : IBuilderService
    {
        public ApiResult<BlueprintDto> CopyArea(CopyAreaRequestDto request)
        {
            try
            {
                if (request?.PointA == null || request.PointB == null)
                {
                    return ApiResult<BlueprintDto>.ValidationFail("map_id, point_a and point_b are required");
                }

                var map = MapHelper.GetMapByID(request.MapId);
                if (map == null) return ApiResult<BlueprintDto>.NotFound($"Map {request.MapId} not found.");

                // Normalize Coordinates (ensure min/max are correct regardless of A/B order)
                int minX = Mathf.Min(request.PointA.X, request.PointB.X);
                int minZ = Mathf.Min(request.PointA.Z, request.PointB.Z);
                int maxX = Mathf.Max(request.PointA.X, request.PointB.X);
                int maxZ = Mathf.Max(request.PointA.Z, request.PointB.Z);

                var blueprint = new BlueprintDto
                {
                    Width = (maxX - minX) + 1,
                    Height = (maxZ - minZ) + 1
                };

                // Track added things to avoid duplicates for multi-tile buildings (like Geothermal Generators)
                HashSet<Thing> addedThings = new HashSet<Thing>();

                CellRect rect = new CellRect(minX, minZ, blueprint.Width, blueprint.Height);

                // Iterate every cell
                foreach (IntVec3 cell in rect)
                {
                    if (!cell.InBounds(map)) continue;

                    // 1. Save Terrain (Floor)
                    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
                    if (terrain != null && terrain.Removable) // Only copy constructed floors, not soil/sand
                    {
                        blueprint.Floors.Add(new SavedTerrainDto
                        {
                            DefName = terrain.defName,
                            RelX = cell.x - minX,
                            RelZ = cell.z - minZ
                        });
                    }

                    // 2. Save Buildings
                    List<Thing> things = cell.GetThingList(map);
                    foreach (var thing in things)
                    {
                        // We only want Buildings, created by players, that we haven't added yet
                        if (thing.def.category == ThingCategory.Building &&
                            thing.def.saveCompressible == false && // Skip filth/motes
                            !addedThings.Contains(thing))
                        {
                            // Important: For multi-tile buildings, only add them if their "InteractionCell" or "Position" is inside or near our rect.
                            // To be safe, we just check if it's the first time we see it.
                            addedThings.Add(thing);

                            blueprint.Buildings.Add(new SavedBuildingDto
                            {
                                DefName = thing.def.defName,
                                StuffDefName = thing.Stuff?.defName, // Material (WoodLog, Steel, etc)
                                RelX = thing.Position.x - minX, // Save relative to anchor
                                RelZ = thing.Position.z - minZ,
                                Rotation = thing.Rotation.AsInt
                            });
                        }
                    }
                }

                return ApiResult<BlueprintDto>.Ok(blueprint);
            }
            catch (Exception ex)
            {
                LogApi.Error($"Copy Error: {ex}");
                return ApiResult<BlueprintDto>.Fail(ex.Message);
            }
        }

        public ApiResult PasteArea(PasteAreaRequestDto request)
        {
            try
            {
                if (request.Blueprint == null) return ApiResult.Fail("Blueprint is null");

                var map = MapHelper.GetMapByID(request.MapId);
                if (map == null) return ApiResult.NotFound($"Map {request.MapId} not found.");

                int anchorX = request.Position.X;
                int anchorZ = request.Position.Z;

                // 1. Paste Floors
                foreach (var floorDto in request.Blueprint.Floors)
                {
                    IntVec3 pos = new IntVec3(anchorX + floorDto.RelX, 0, anchorZ + floorDto.RelZ);
                    if (pos.InBounds(map))
                    {
                        var terrainDef = DefDatabase<TerrainDef>.GetNamedSilentFail(floorDto.DefName);
                        if (terrainDef != null)
                        {
                            map.terrainGrid.SetTerrain(pos, terrainDef);
                        }
                    }
                }

                // 2. Paste Buildings
                foreach (var buildDto in request.Blueprint.Buildings)
                {
                    IntVec3 pos = new IntVec3(anchorX + buildDto.RelX, 0, anchorZ + buildDto.RelZ);

                    if (!pos.InBounds(map)) continue;

                    // Resolve Definitions
                    ThingDef thingDef = DefDatabase<ThingDef>.GetNamedSilentFail(buildDto.DefName);
                    if (thingDef == null) continue;

                    ThingDef stuffDef = null;
                    if (!string.IsNullOrEmpty(buildDto.StuffDefName))
                    {
                        stuffDef = DefDatabase<ThingDef>.GetNamedSilentFail(buildDto.StuffDefName);
                    }

                    // Optional: Clear obstacles in the spot before spawning
                    if (request.ClearObstacles)
                    {
                        var obstacles = pos.GetThingList(map).ToList(); // Copy list
                        foreach (var obs in obstacles)
                        {
                            // Destroy items/buildings in the way. Don't destroy pawns.
                            if (obs.def.category == ThingCategory.Building || obs.def.category == ThingCategory.Item || obs.def.category == ThingCategory.Plant)
                            {
                                obs.Destroy();
                            }
                        }
                    }

                    // Create & Spawn
                    Thing thing = ThingMaker.MakeThing(thingDef, stuffDef);
                    thing.Rotation = new Rot4(buildDto.Rotation);

                    // Force the faction to be the player's
                    if (thing.def.CanHaveFaction)
                    {
                        thing.SetFaction(Faction.OfPlayer);
                    }

                    GenSpawn.Spawn(thing, pos, map, thing.Rotation);
                }

                return ApiResult.Ok();
            }
            catch (Exception ex)
            {
                LogApi.Error($"Paste Error: {ex}");
                return ApiResult.Fail(ex.Message);
            }
        }

        public ApiResult PlaceBlueprints(PasteAreaRequestDto request)
        {
            var invalid = BlueprintPlacement.Validate(request);
            if (invalid != null) return invalid;
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null || LongEventHandler.AnyEventNowOrWaiting)
                return ApiResult.Fail("A playing game is required.", HttpStatusCode.Conflict);

            var map = MapHelper.GetMapByID(request.MapId);
            if (map == null) return ApiResult.NotFound($"Map {request.MapId} not found.");

            var plan = request.Blueprint;
            var skipped = new List<string>();
            // Validate each cell against the current map, including earlier blueprints in this request.
            foreach (var floor in plan.Floors)
            {
                var terrain = DefDatabase<TerrainDef>.GetNamedSilentFail(floor.DefName);
                Place(floor.DefName, terrain, floor.RelX, floor.RelZ, Rot4.North, null);
            }
            foreach (var building in plan.Buildings)
            {
                var def = DefDatabase<ThingDef>.GetNamedSilentFail(building.DefName);
                Place(building.DefName, def, building.RelX, building.RelZ, new Rot4(building.Rotation), building.StuffDefName);
            }
            return BlueprintPlacement.Complete(plan.Floors.Count + plan.Buildings.Count, skipped);

            void Place(string name, BuildableDef def, int relX, int relZ, Rot4 rotation, string stuffName)
            {
                long x = (long)request.Position.X + relX;
                long z = (long)request.Position.Z + relZ;
                if (x < 0 || z < 0 || x >= map.Size.x || z >= map.Size.z)
                {
                    skipped.Add($"{name} at ({x}, {z}) is outside the map.");
                    return;
                }
                if (def == null || !def.BuildableByPlayer || def.blueprintDef == null || !def.IsResearchFinished ||
                    def is ThingDef thing && thing.category != ThingCategory.Building)
                {
                    skipped.Add($"{name} at ({x}, {z}) is unavailable for construction.");
                    return;
                }

                ThingDef stuff = null;
                if (!string.IsNullOrEmpty(stuffName))
                    stuff = DefDatabase<ThingDef>.GetNamedSilentFail(stuffName);
                bool validMaterial = def.MadeFromStuff
                    ? stuff != null && GenStuff.AllowedStuffsFor(def).Contains(stuff)
                    : string.IsNullOrEmpty(stuffName);
                if (!validMaterial)
                {
                    skipped.Add($"Invalid construction material for {name} at ({x}, {z}).");
                    return;
                }

                var pos = new IntVec3((int)x, 0, (int)z);
                var report = GenConstruct.CanPlaceBlueprintAt(def, pos, rotation, map, stuffDef: stuff);
                if (!report.Accepted)
                {
                    skipped.Add($"{name} at ({x}, {z}) could not be placed. {report.Reason}".TrimEnd());
                    return;
                }
                // The game permits replacing some building blueprints, even with an identical plan.
                if (pos.GetThingList(map).Any(t => (t is Blueprint || t is Frame) && t.def.entityDefToBuild == def))
                {
                    skipped.Add($"Construction of {name} at ({x}, {z}) is already planned.");
                    return;
                }
                if (GenConstruct.PlaceBlueprintForBuild(def, pos, map, rotation, Faction.OfPlayer, stuff) == null)
                    skipped.Add($"No blueprint created for {name} at ({x}, {z}).");
            }
        }

        public ApiResult<CheckZoneResultDto> CheckZone(CheckZoneRequestDto request)
        {
            try
            {
                var map = MapHelper.GetMapByID(request.MapId);
                if (map == null) return ApiResult<CheckZoneResultDto>.NotFound($"Map {request.MapId} not found.");

                if (request.PointA == null || request.PointB == null)
                    return ApiResult<CheckZoneResultDto>.Fail("PointA and PointB are required.");

                int minX = Mathf.Min(request.PointA.X, request.PointB.X);
                int minZ = Mathf.Min(request.PointA.Z, request.PointB.Z);
                int maxX = Mathf.Max(request.PointA.X, request.PointB.X);
                int maxZ = Mathf.Max(request.PointA.Z, request.PointB.Z);

                var issues = new CheckZoneIssuesDto();
                HashSet<Thing> processedThings = new HashSet<Thing>();

                CellRect rect = new CellRect(minX, minZ, (maxX - minX) + 1, (maxZ - minZ) + 1);

                foreach (IntVec3 cell in rect)
                {
                    if (!cell.InBounds(map)) continue;

                    // 1. Check Terrain (affordances)
                    TerrainDef terrain = map.terrainGrid.TerrainAt(cell);
                    if (terrain != null)
                    {
                        bool hasHeavyAffordance = terrain.affordances != null && 
                            terrain.affordances.Contains(TerrainAffordanceDefOf.Heavy);
                        if (!hasHeavyAffordance)
                        {
                            issues.Terrain.Add(new CheckZoneIssueDto
                            {
                                X = cell.x,
                                Z = cell.z,
                                DefName = terrain.defName,
                                Label = terrain.label
                            });
                        }
                    }

                    // 2. Check Things (Ores and Buildings)
                    List<Thing> things = cell.GetThingList(map);
                    foreach (var thing in things)
                    {
                        if (processedThings.Contains(thing)) continue;

                        // Check for mineable ores
                        if (thing.def.mineable)
                        {
                            processedThings.Add(thing);
                            issues.Ores.Add(new CheckZoneIssueDto
                            {
                                X = thing.Position.x,
                                Z = thing.Position.z,
                                DefName = thing.def.defName,
                                Label = thing.def.label
                            });
                        }
                        // Check for buildings
                        else if (thing.def.category == ThingCategory.Building)
                        {
                            processedThings.Add(thing);
                            issues.Buildings.Add(new CheckZoneIssueDto
                            {
                                X = thing.Position.x,
                                Z = thing.Position.z,
                                DefName = thing.def.defName,
                                Label = thing.def.label
                            });
                        }
                    }
                }

                // 3. Check Zones (Growing and Stockpile)
                foreach (Zone zone in map.zoneManager.AllZones)
                {
                    if (zone is Zone_Growing || zone is Zone_Stockpile)
                    {
                        foreach (IntVec3 cell in zone.cells)
                        {
                            if (cell.x >= minX && cell.x <= maxX && cell.z >= minZ && cell.z <= maxZ)
                            {
                                issues.Zones.Add(new CheckZoneIssueDto
                                {
                                    X = cell.x,
                                    Z = cell.z,
                                    DefName = zone.GetType().Name,
                                    Label = zone.label,
                                    ZoneType = zone is Zone_Growing ? "Growing" : "Stockpile"
                                });
                                break;
                            }
                        }
                    }
                }

                bool canBuild = issues.Terrain.Count == 0 && 
                                issues.Ores.Count == 0 && 
                                issues.Buildings.Count == 0 && 
                                issues.Zones.Count == 0;

                return ApiResult<CheckZoneResultDto>.Ok(new CheckZoneResultDto
                {
                    CanBuild = canBuild,
                    Issues = issues
                });
            }
            catch (Exception ex)
            {
                LogApi.Error($"CheckZone Error: {ex}");
                return ApiResult<CheckZoneResultDto>.Fail(ex.Message);
            }
        }
    }
}