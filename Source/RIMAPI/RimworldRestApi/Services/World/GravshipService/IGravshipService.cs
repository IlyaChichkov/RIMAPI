using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public interface IGravshipService
    {
        ApiResult<GravshipStatusDto> GetStatus(int mapId);
        ApiResult OrderPilot(int mapId, int pawnId);
        ApiResult<GravshipRouteDto> GetRoute(int mapId, int tileId);
    }
}
