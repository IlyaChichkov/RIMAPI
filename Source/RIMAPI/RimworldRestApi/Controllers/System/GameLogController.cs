using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;

namespace RIMAPI.Controllers
{
    public class GameLogController
    {
        private readonly IGameLogService service;
        public GameLogController(IGameLogService service) { this.service = service; }

        [Get("/api/v1/dev/logs")]
        [EndpointMetadata("Read bounded game, engine and mod log history, including logged exceptions.",
            Notes = "GET is non-destructive and works without a map. Query: after_id (exclusive, default 0), limit (1..500, default 100), level (info/warning/error, comma-separated), filter (case-insensitive message/stack text, max 512 characters), include_stack_trace (default false), session_id (reuse the returned ID). Entries ascend by ID. Continue with next_after_id while has_more; cursor_lost reports evicted history. A changed session returns 409/log_session_changed. Capture begins at RIMAPI initialization and survives save/load and server restarts; game restarts reset it. It does not read old Player.log files.")]
        [ResponseExample(typeof(GameLogReadDto))]
        public async Task GetLogs(RimApiContext context)
        {
            var result = service.GetLogs(
                context.Request.QueryString["after_id"],
                context.Request.QueryString["limit"],
                context.Request.QueryString["level"],
                context.Request.QueryString["filter"],
                RequestParser.GetBooleanParameter(context, "include_stack_trace"),
                context.Request.QueryString["session_id"]);
            // This endpoint owns filtering/cursors and must not echo its own payload into logs.
            await ResponseBuilder.SendApiResult(context.Response, result, logResponse: false);
        }
    }
}
