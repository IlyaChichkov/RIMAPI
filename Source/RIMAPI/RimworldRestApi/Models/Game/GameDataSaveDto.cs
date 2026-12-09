namespace RIMAPI.Models
{
    public class GameLoadRequestDto
    {
        public string FileName { get; set; }
        public bool CheckVersion { get; set; }
        public bool SkipModMismatch { get; set; }
        public bool WaitForCompletion { get; set; }
    }

    public class GameWaitRequestDto
    {
        public bool WaitForCompletion { get; set; }
    }

    public class GameSaveRequestDto
    {
        public string FileName { get; set; }
        public bool WaitForWrite { get; set; }
    }

    public class GameSaveResultDto
    {
        public string FileName { get; set; }
        public string Path { get; set; }
        public long Bytes { get; set; }
        public int Tick { get; set; }
    }
}
