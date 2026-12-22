using System.Collections.Generic;

namespace RIMAPI.Models
{
    public class GravshipStatusDto
    {
        public int MapId { get; set; }
        public int GameTick { get; set; }
        public int EngineId { get; set; }
        public float Fuel { get; set; }
        public float FuelCapacity { get; set; }
        public int MaxLaunchDistance { get; set; }
        public int CooldownTicksRemaining { get; set; }
        public bool HasPilotConsole { get; set; }
        public bool CanUsePilotConsole { get; set; }
        public List<GravshipColonistDto> Colonists { get; set; }
        public List<GravshipCargoDto> Cargo { get; set; }
    }

    public class GravshipColonistDto
    {
        public int PawnId { get; set; }
        public bool IsOnboard { get; set; }
    }

    public class GravshipCargoDto
    {
        public string DefName { get; set; }
        public int Count { get; set; }
    }
}
