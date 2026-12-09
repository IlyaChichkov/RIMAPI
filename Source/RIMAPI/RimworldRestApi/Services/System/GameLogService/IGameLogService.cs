using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public interface IGameLogService
    {
        ApiResult<GameLogReadDto> GetLogs(string afterId, string limit, string level, string filter,
            bool includeStackTrace, string sessionId);
    }
}
