namespace RIMAPI.Models
{
    public class GravshipRouteDto
    {
        public int MapId { get; set; }
        public int TileId { get; set; }
        public int Distance { get; set; }
        public int MaxDistance { get; set; }
        public float FuelCost { get; set; }
        public float FuelAvailable { get; set; }
        public bool IsInRange { get; set; }
        public bool HasEnoughFuel { get; set; }
    }
}
