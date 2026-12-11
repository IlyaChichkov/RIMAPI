using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Newtonsoft.Json;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;
using RIMAPI.Services.Interfaces;
using RimWorld;

namespace RIMAPI.Controllers
{
    public class GameController
    {
        private readonly IGameStateService _gameStateService;
        private readonly IGameDataService _gameDataService;
        private readonly RIMAPI_Settings _settings;
        private readonly ICachingService _cachingService;
        private readonly IModService _modService;
        private readonly IUIService _uiService;
        private readonly ISelectionService _selectionService;

        public GameController(
            IGameStateService gameStateService,
            IGameDataService gameDataService,
            RIMAPI_Settings settings,
            ICachingService cachingService,
            IModService modService,
            IUIService uiService,
            ISelectionService selectionService
        )
        {
            _gameStateService = gameStateService;
            _gameDataService = gameDataService;
            _settings = settings;
            _cachingService = cachingService;
            _modService = modService;
            _uiService = uiService;
            _selectionService = selectionService;
        }

        [Get("/api/v1/version")]
        [EndpointMetadata("Get versions of: game, mod, API")]
        public async Task GetVersion(RimApiContext context)
        {
            await _cachingService.CacheAwareResponseAsync(
                context,
                "/api/v1/version",
                dataFactory: () => Task.FromResult(ApiResult<VersionDto>.Ok(
                    new VersionDto
                    {
                        RimWorldVersion = VersionControl.CurrentVersionString,
                        ModVersion = _settings.version,
                        ApiVersion = _settings.apiVersion,
                    }
                )),
                expiration: TimeSpan.FromMinutes(5),
                priority: CachePriority.Low,
                expirationType: CacheExpirationType.Absolute
            );
        }

        [Get("/api/v1/game/state")]
        public async Task GetGameState(RimApiContext context)
        {
            var result = _gameStateService.GetGameState();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/mods/configure")]
        public async Task ConfigureMods(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<ConfigureModsRequestDto>();
            var result = _modService.ConfigureMods(body);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/mods/list")]
        [EndpointMetadata("Get list of active mods or single mod info if package_id/uid is provided")]
        [ResponseExample(typeof(ApiResponse<List<ModInfoDto>>))]
        public async Task GetModsInfo(RimApiContext context)
        {
            await _cachingService.CacheAwareResponseAsync(
                context,
                "/api/v1/mods/list",
                dataFactory: () => Task.FromResult(_modService.GetModsInfo()),
                expiration: TimeSpan.FromMinutes(1),
                priority: CachePriority.Normal,
                expirationType: CacheExpirationType.Absolute
            );
        }

        [Get("/api/v1/mods/info")]
        [EndpointMetadata("Get single mod info by package_id or uid")]
        [ResponseExample(typeof(ApiResponse<ModInfoDto>))]
        public async Task GetModInfo(RimApiContext context)
        {
            string packageId = RequestParser.HasParameter(context, "package_id")
                ? RequestParser.GetStringParameter(context, "package_id")
                : RequestParser.GetStringParameter(context, "uid");

            var result = _modService.GetModInfo(packageId);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/mods/preview")]
        [EndpointMetadata("Get mod preview image as base64")]
        [ResponseExample(typeof(ApiResponse<string>))]
        public async Task GetModPreview(RimApiContext context)
        {
            string packageId = RequestParser.HasParameter(context, "package_id")
                ? RequestParser.GetStringParameter(context, "package_id")
                : RequestParser.GetStringParameter(context, "uid");

            var result = _modService.GetModPreview(packageId);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/select-area")]
        [EndpointMetadata("Select an area on the map")]
        public async Task SelectArea(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<SelectAreaRequestDto>();
            var result = _selectionService.SelectArea(body);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/select")]
        [EndpointMetadata("Select game object")]
        public async Task Select(RimApiContext context)
        {
            var objType = RequestParser.GetStringParameter(context, "type");
            var id = RequestParser.GetIntParameter(context, "id");
            var result = _selectionService.Select(objType, id);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/deselect")]
        [EndpointMetadata("Clear game selection")]
        public async Task DeselectAll(RimApiContext context)
        {
            var result = _selectionService.DeselectAll();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/open-tab")]
        [EndpointMetadata("Open interface tab")]
        public async Task OpenTab(RimApiContext context)
        {
            var tabName = RequestParser.GetStringParameter(context, "name");
            var result = _uiService.OpenTab(tabName);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/def/all")]
        [EndpointMetadata("Get all game definitions with optional filtering")]
        public async Task GetAllDefs(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<AllDefsRequestDto>();

            // Support filters via query string if body is empty (e.g., ?include=things_defs,biome_defs)
            if (body == null || body.Filters == null || body.Filters.Count == 0)
            {
                var filterParam = context.Request.QueryString["include"] ?? context.Request.QueryString["filter"];
                if (!string.IsNullOrEmpty(filterParam))
                {
                    body = new AllDefsRequestDto
                    {
                        Filters = filterParam.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                            .Select(s => s.Trim())
                                            .ToList()
                    };
                }
            }

            await _cachingService.CacheAwareResponseAsync(
                context,
                "/api/v1/def/all:" + JsonConvert.SerializeObject(body?.Filters),
                dataFactory: () => Task.FromResult(_gameDataService.GetAllDefs(body)),
                expiration: TimeSpan.FromMinutes(5),
                priority: CachePriority.Normal,
                expirationType: CacheExpirationType.Absolute
            );
        }

        [Post("/api/v1/game/send/letter")]
        public async Task PostLetter(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<SendLetterRequestDto>();
            var result = _uiService.SendLetterSimple(body);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/speed")]
        [EndpointMetadata("Set game speed; success confirms the requested value was applied",
            Notes = "Required integer query speed: 0..4. Invalid values return 400. " +
                "No Playing game, unavailable player control (including screen fades), an active time step or a rejected change returns 409. " +
                "Speed 0 sets an explicit pause; blocking dialogs can still prevent time stepping.")]
        public async Task SetGameSpeed(RimApiContext context)
        {
            var speed = RequestParser.GetIntParameter(context, "speed");
            var result = _gameStateService.SetGameSpeed(speed);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/step")]
        [EndpointMetadata("Advance a paused game by an exact number of ticks and wait for completion",
            Notes = "Required JSON: {\"ticks\":60}, integer 1..60000. Requires Playing and explicit pause (speed=0), " +
                "no blocking dialogs/long events, and fast ecology disabled. Returns start_tick, end_tick, ticks_advanced and is_paused. " +
                "The game stays paused; work spans frames so reads remain available. Concurrent step/speed/save/start/load/menu/quit requests return 409. " +
                "On interruption or the 120-second timeout the step stops; the failed response includes partial progress. Do not blindly retry.")]
        [ResponseExample(typeof(ApiResponse<GameStepResultDto>))]
        public async Task StepGame(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<GameStepRequestDto>();
            await context.SendJsonResponse(await _gameStateService.StepGame(body));
        }

        [Post("/api/v1/game/save")]
        [EndpointMetadata("Save the current game; with wait_for_write, answer once the file is written")]
        public async Task GameSave(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<GameSaveRequestDto>();
            if (body != null && body.WaitForWrite)
            {
                await context.SendJsonResponse(await _gameStateService.GameSaveAndWait(body));
                return;
            }
            var result = _gameStateService.GameSave(body);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/load")]
        [EndpointMetadata("Load a save; optionally wait_for_completion until the requested game is ready",
            Notes = "JSON body: file_name, check_version, skip_mod_mismatch, wait_for_completion (default false). " +
                "With wait_for_completion=true, return data containing GameStateDto after the requested save is initialized and long events finish. " +
                "Waits at most 300 seconds; HTTP 504/operation_timeout does not cancel the load. Version/mod mismatch dialogs still require resolution.")]
        [ResponseExample(typeof(ApiResponse<GameStateDto>))]
        public async Task GameLoad(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<GameLoadRequestDto>();
            if (body != null && body.WaitForCompletion)
            {
                await context.SendJsonResponse(await _gameStateService.GameLoadAndWait(body));
                return;
            }
            var result = _gameStateService.GameLoad(body);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/main-menu")]
        [EndpointMetadata("Return to the main menu from an active game")]
        public async Task GoToMainMenu(RimApiContext context)
        {
            var result = _gameStateService.GoToMainMenu();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/quit")]
        [EndpointMetadata("Completely close and exit the RimWorld application")]
        public async Task QuitGame(RimApiContext context)
        {
            var result = _gameStateService.QuitGame();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/start/devquick")]
        [EndpointMetadata("Start a quick test game; an optional JSON body can set wait_for_completion",
            Notes = "An empty body retains the immediate scheduling response. Optional JSON: {\"wait_for_completion\":true}. " +
                "When waiting, return GameStateDto in data after generation and long-event finalization. " +
                "Waits at most 300 seconds; HTTP 504/operation_timeout does not cancel generation.")]
        [ResponseExample(typeof(ApiResponse<GameStateDto>))]
        public async Task GameDevQuickStart(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<GameWaitRequestDto>();
            if (body != null && body.WaitForCompletion)
            {
                await context.SendJsonResponse(await _gameStateService.GameDevQuickStartAndWait());
                return;
            }
            var result = _gameStateService.GameDevQuickStart();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/game/start")]
        [EndpointMetadata("Start a configured game; optionally wait_for_completion until it is ready",
            Notes = "Add optional wait_for_completion=true to the existing NewGameStartRequestDto JSON. " +
                "When waiting, return GameStateDto in data after generation and long-event finalization; without it, retain the immediate response. " +
                "Waits at most 300 seconds; HTTP 504/operation_timeout does not cancel generation.")]
        [ResponseExample(typeof(ApiResponse<GameStateDto>))]
        public async Task GameStart(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<NewGameStartRequestDto>();
            if (body != null && body.WaitForCompletion)
            {
                await context.SendJsonResponse(await _gameStateService.GameStartAndWait(body));
                return;
            }
            var result = _gameStateService.GameStart(body);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/game/settings")]
        public async Task GetGameSettings(RimApiContext context)
        {
            await _cachingService.CacheAwareResponseAsync(
                context,
                "/api/v1/game/settings",
                dataFactory: () => Task.FromResult(_gameStateService.GetCurrentSettings()),
                expiration: TimeSpan.FromSeconds(15),
                priority: CachePriority.Low,
                expirationType: CacheExpirationType.Absolute
            );
        }

        [Post("/api/v1/game/settings/toggle/run-in-background")]
        public async Task ToggleRunInBackground(RimApiContext context)
        {
            var result = _gameStateService.ToggleRunInBackground();
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/game/settings/run-in-background")]
        public async Task GetRunInBackground(RimApiContext context)
        {
            var result = _gameStateService.GetRunInBackground();
            await context.SendJsonResponse(result);
        }
    }
}
