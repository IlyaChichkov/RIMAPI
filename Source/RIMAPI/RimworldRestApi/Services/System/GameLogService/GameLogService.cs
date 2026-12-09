using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using RIMAPI.Core;
using RIMAPI.Models;

namespace RIMAPI.Services
{
    public sealed class GameLogService : IGameLogService
    {
        private readonly GameLogBuffer buffer;
        public GameLogService(GameLogBuffer buffer) { this.buffer = buffer; }

        public ApiResult<GameLogReadDto> GetLogs(string afterId, string limit, string level, string filter,
            bool includeStackTrace, string sessionId)
        {
            if (!long.TryParse(afterId ?? "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out long after) || after < 0)
                return ApiResult<GameLogReadDto>.ValidationFail("after_id must be a non-negative 64-bit integer.");
            if (!int.TryParse(limit ?? "100", NumberStyles.Integer, CultureInfo.InvariantCulture, out int pageSize) || pageSize < 1 || pageSize > 500)
                return ApiResult<GameLogReadDto>.ValidationFail("limit must be between 1 and 500.");
            if (filter?.Length > 512)
                return ApiResult<GameLogReadDto>.ValidationFail("filter must not exceed 512 characters.");
            HashSet<string> levels = null;
            if (level != null)
            {
                levels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string part in level.Split(','))
                {
                    string value = part.Trim().ToLowerInvariant();
                    if (value != "info" && value != "warning" && value != "error")
                        return ApiResult<GameLogReadDto>.ValidationFail("level must be info, warning, error, or a comma-separated combination.");
                    levels.Add(value);
                }
            }
            if (sessionId != null && !string.Equals(sessionId, buffer.SessionId, StringComparison.Ordinal))
                return ApiResult<GameLogReadDto>.Fail("The log session changed. Read without session_id and after_id to obtain the current session.",
                    HttpStatusCode.Conflict, "log_session_changed");
            try { return ApiResult<GameLogReadDto>.Ok(buffer.Read(after, pageSize, levels, filter, includeStackTrace)); }
            catch (ArgumentOutOfRangeException)
            {
                return ApiResult<GameLogReadDto>.ValidationFail("after_id is ahead of this log session. Reset the cursor and use session_id to detect game restarts.");
            }
        }
    }
}
