using System.Net;
using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;

namespace RIMAPI.Controllers
{
    public class DevToolsController
    {
        private readonly IDevToolsService _devToolsService;
        private readonly IDebugActionService _debugActionService;

        public DevToolsController(IDevToolsService gameStateService, IDebugActionService debugActionService)
        {
            _devToolsService = gameStateService;
            _debugActionService = debugActionService;
        }

        [Post("/api/v1/dev/console")]
        [EndpointMetadata("Send message to the debug console")]
        public async Task PostConsoleAction(RimApiContext context)
        {
            DebugConsoleRequest body;
            if (context.Request.HasEntityBody)
            {
                body = await context.Request.ReadBodyAsync<DebugConsoleRequest>();
            }
            else
            {
                body = new DebugConsoleRequest
                {
                    Action = RequestParser.GetStringParameter(context, "action"),
                    Message = RequestParser.GetStringParameter(context, "message"),
                };
            }

            var result = _devToolsService.ConsoleAction(body);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/dev/materials-atlas")]
        [ResponseExample(typeof(MaterialsAtlasList))]
        public async Task GetMaterialsAtlasList(RimApiContext context)
        {
            var result = _devToolsService.GetMaterialsAtlasList();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/dev/materials-atlas/clear")]
        public async Task PostMaterialsAtlasPoolClear(RimApiContext context)
        {
            var result = _devToolsService.MaterialsAtlasPoolClear();
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/dev/stuff/color")]
        [EndpointMetadata("Change stuff color")]
        public async Task PostStuffColor(RimApiContext context)
        {
            var body = await context.Request.ReadBodyAsync<StuffColorRequest>();
            var result = _devToolsService.SetStuffColor(body);
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/dev/endpoints")]
        [EndpointMetadata("Get list of all registered endpoints")]
        public async Task GetEndpoints(RimApiContext context)
        {
            var result = _devToolsService.GetEndpoints();
            await context.SendJsonResponse(result);
        }

        [Get("/api/v1/dev/debug-actions")]
        [EndpointMetadata("List debug actions; the optional filter matches name, category, assembly, type, signature or id")]
        [ResponseExample(typeof(DebugActionListDto))]
        public async Task GetDebugActions(RimApiContext context)
        {
            var filter = RequestParser.GetStringParameter(context, "filter", required: false);
            var result = _debugActionService.GetDebugActions(filter);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/dev/debug-actions/run")]
        [EndpointMetadata("Run a listed parameterless static debug action by id")]
        [ResponseExample(typeof(DebugActionDto))]
        public async Task PostRunDebugAction(RimApiContext context)
        {
            var id = RequestParser.GetStringParameter(context, "id", required: false);
            var result = _debugActionService.RunDebugAction(id);
            await context.SendJsonResponse(result);
        }
    }
}
