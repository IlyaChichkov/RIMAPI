namespace RIMAPI.Models
{
    public class LetterDto
    {
        public int LetterId { get; set; }
        public string DefName { get; set; }
        public string Label { get; set; }
        public string Text { get; set; }
        public int ArrivalTick { get; set; }
        public bool CanDismiss { get; set; }
    }
}
