using System;
using System.Collections.Generic;

namespace RIMAPI.Models
{
    public class GameLogEntryDto
    {
        public long Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Level { get; set; }
        public string Message { get; set; }
        public string StackTrace { get; set; }
        public int ThreadId { get; set; }
        public bool MessageTruncated { get; set; }
        public bool StackTraceTruncated { get; set; }
    }

    public class GameLogReadDto
    {
        public string SessionId { get; set; }
        public List<GameLogEntryDto> Entries { get; set; } = new List<GameLogEntryDto>();
        public int Count => Entries.Count;
        public long OldestId { get; set; }
        public long LatestId { get; set; }
        public long NextAfterId { get; set; }
        public bool HasMore { get; set; }
        public bool CursorLost { get; set; }
        public long DroppedCount { get; set; }
        public int Capacity { get; set; }
        public int RetainedCount { get; set; }
    }
}
