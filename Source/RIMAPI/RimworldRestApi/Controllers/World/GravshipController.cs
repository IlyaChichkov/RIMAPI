using System.Threading.Tasks;
using RIMAPI.Core;
using RIMAPI.Http;
using RIMAPI.Models;
using RIMAPI.Services;

namespace RIMAPI.Controllers
{
    public class GravshipController
    {
        private readonly IGravshipService _gravshipService;

        public GravshipController(IGravshipService gravshipService)
        {
            _gravshipService = gravshipService;
        }

        [Get("/api/v1/map/gravship")]
        [EndpointMetadata("Inspect a landed Odyssey gravship, its fuel, console, colonists and cargo.",
            Notes = "Requires integer map_id from GET /api/v1/maps. Read-only snapshot on the game thread. " +
                "Colonists are spawned free colonists on that map. Cargo counts visible item stacks on valid ship substructure, excluding inventories. " +
                "400 for missing or malformed map_id, 404 for an unknown map or no placed player ship, 409 without Odyssey or during a game transition.")]
        [ResponseExample(typeof(GravshipStatusDto))]
        public async Task GetGravshipStatus(RimApiContext context)
        {
            var mapId = RequestParser.GetMapId(context);
            var result = _gravshipService.GetStatus(mapId);
            await context.SendJsonResponse(result);
        }

        [Post("/api/v1/map/gravship/pilot")]
        [EndpointMetadata("Order a colonist to use a gravship pilot console.",
            Notes = "Requires integer query parameters map_id and pawn_id on the selected Odyssey map. " +
                "Success acknowledges the pilot job only. Run time for the pawn to reach the console and open the launch dialog. " +
                "The player still chooses the crew and destination. No automatic unpause or launch. " +
                "400 for invalid parameters, 404 for a missing map, ship or colonist, 409 if the order is currently unavailable.")]
        public async Task OrderPilot(RimApiContext context)
        {
            var mapId = RequestParser.GetMapId(context);
            var pawnId = RequestParser.GetIntParameter(context, "pawn_id");
            var result = _gravshipService.OrderPilot(mapId, pawnId);
            await context.SendJsonResponse(result);
        }
    }
}
