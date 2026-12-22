using System.Collections.Generic;
using System.Linq;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    internal static class BlueprintPlacement
    {
        // Reject malformed entries before placing any part of the layout.
        public static ApiResult Validate(PasteAreaRequestDto request)
        {
            if (request == null || !request.HasMapId || request.Position == null || request.Blueprint == null)
                return ApiResult.ValidationFail("map_id, position and blueprint are required.");
            var plan = request.Blueprint;
            if (plan.Floors == null || plan.Buildings == null || (plan.Floors.Count == 0 && plan.Buildings.Count == 0))
                return ApiResult.ValidationFail("Provide at least one floor or building.");
            if (plan.Floors.Any(f => string.IsNullOrWhiteSpace(f?.DefName)) ||
                plan.Buildings.Any(b => string.IsNullOrWhiteSpace(b?.DefName)))
                return ApiResult.ValidationFail("Each blueprint entry requires a def_name.");
            if (plan.Buildings.Any(b => b.Rotation < 0 || b.Rotation > 3))
                return ApiResult.ValidationFail("Building rotation must be between 0 and 3.");
            return null;
        }

        public static ApiResult Complete(int requested, List<string> skipped)
        {
            if (skipped.Count == 0) return ApiResult.Ok();
            if (skipped.Count == requested)
                return ApiResult.Fail(string.Join(" ", skipped), HttpStatusCode.Conflict);
            return ApiResult.Partial(skipped);
        }
    }
}
