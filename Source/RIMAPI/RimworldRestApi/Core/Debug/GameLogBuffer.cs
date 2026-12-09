using System;
using System.Collections.Generic;
using RIMAPI.Models;

namespace RIMAPI.Core
{
    /// <summary>A bounded, non-destructive history shared by log callbacks and HTTP readers.</summary>
    public sealed class GameLogBuffer
    {
        public const int DefaultCapacity = 2000;
        public const int DefaultCharacterBudget = 2 * 1024 * 1024;
        public const int DefaultMessageLimit = 16384;
        public const int DefaultStackTraceLimit = 32768;
        private readonly object gate = new object();
        private readonly Queue<GameLogEntryDto> entries = new Queue<GameLogEntryDto>();
        private readonly int capacity;
        private readonly int characterBudget;
        private readonly int messageLimit;
        private readonly int stackTraceLimit;
        private int retainedCharacters;
        private long latestId;
        private long droppedCount;

        public string SessionId { get; } = Guid.NewGuid().ToString("N");

        public GameLogBuffer(int capacity = DefaultCapacity, int characterBudget = DefaultCharacterBudget,
            int messageLimit = DefaultMessageLimit, int stackTraceLimit = DefaultStackTraceLimit)
        {
            if (capacity < 1 || messageLimit < 1 || stackTraceLimit < 1 ||
                characterBudget < (long)messageLimit + stackTraceLimit)
                throw new ArgumentOutOfRangeException(nameof(capacity), "Limits must be positive and one entry must fit the character budget.");
            this.capacity = capacity;
            this.characterBudget = characterBudget;
            this.messageLimit = messageLimit;
            this.stackTraceLimit = stackTraceLimit;
        }

        public void Append(string level, string message, string stackTrace, int threadId)
        {
            message ??= string.Empty;
            stackTrace ??= string.Empty;
            var entry = new GameLogEntryDto
            {
                Level = level,
                Message = Clip(message, messageLimit),
                StackTrace = Clip(stackTrace, stackTraceLimit),
                ThreadId = threadId,
                MessageTruncated = message.Length > messageLimit,
                StackTraceTruncated = stackTrace.Length > stackTraceLimit
            };
            lock (gate)
            {
                entry.Id = ++latestId;
                entry.Timestamp = DateTime.UtcNow;
                entries.Enqueue(entry);
                retainedCharacters += entry.Message.Length + entry.StackTrace.Length;
                while (entries.Count > capacity || retainedCharacters > characterBudget)
                {
                    var removed = entries.Dequeue();
                    retainedCharacters -= removed.Message.Length + removed.StackTrace.Length;
                    droppedCount++;
                }
            }
        }

        public GameLogReadDto Read(long afterId, int limit, ISet<string> levels, string filter, bool includeStackTrace)
        {
            if (afterId < 0 || limit < 1 || limit > 500) throw new ArgumentOutOfRangeException(nameof(afterId));
            lock (gate)
            {
                if (afterId > latestId) throw new ArgumentOutOfRangeException(nameof(afterId), "after_id is ahead of this log session.");
                var result = new GameLogReadDto
                {
                    SessionId = SessionId,
                    Entries = new List<GameLogEntryDto>(),
                    OldestId = entries.Count == 0 ? 0 : entries.Peek().Id,
                    LatestId = latestId,
                    NextAfterId = latestId,
                    DroppedCount = droppedCount,
                    Capacity = capacity,
                    RetainedCount = entries.Count
                };
                result.CursorLost = result.OldestId > 0 && afterId < result.OldestId - 1;
                foreach (var entry in entries)
                {
                    if (entry.Id <= afterId || (levels != null && !levels.Contains(entry.Level))) continue;
                    if (!string.IsNullOrEmpty(filter) &&
                        entry.Message.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                        entry.StackTrace.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (result.Entries.Count == limit)
                    {
                        result.HasMore = true;
                        result.NextAfterId = result.Entries[result.Entries.Count - 1].Id;
                        break;
                    }
                    // Return copies so readers cannot mutate retained entries or remove traces.
                    result.Entries.Add(new GameLogEntryDto
                    {
                        Id = entry.Id,
                        Timestamp = entry.Timestamp,
                        Level = entry.Level,
                        Message = entry.Message,
                        StackTrace = includeStackTrace ? entry.StackTrace : null,
                        ThreadId = entry.ThreadId,
                        MessageTruncated = entry.MessageTruncated,
                        StackTraceTruncated = entry.StackTraceTruncated
                    });
                }
                return result;
            }
        }

        private static string Clip(string value, int limit)
        {
            if (value.Length <= limit) return value;
            // Do not split UTF-16 surrogate pairs when bounding text.
            if (char.IsHighSurrogate(value[limit - 1]) && char.IsLowSurrogate(value[limit])) limit--;
            return value.Substring(0, limit);
        }
    }
}
