using Verse;

namespace RIMAPI.Services
{
    internal sealed class RimWorldGameStepDriver : IGameStepDriver
    {
        public object Game => Current.Game;
        public int Tick => Find.TickManager.TicksGame;
        public bool IsPaused => Find.TickManager.CurTimeSpeed == TimeSpeed.Paused;
        public string UnavailableReason
        {
            get
            {
                if (Current.Game == null || Current.ProgramState != ProgramState.Playing)
                    return "Time stepping requires an active Playing game.";
                if (LongEventHandler.AnyEventNowOrWaiting)
                    return "Time stepping is unavailable while a long event is pending.";
                if (!Current.Game.PlayerHasControl || Find.TickManager.ForcePaused)
                    return "Close blocking dialogs and finish game transitions before stepping time.";
                if (DebugSettings.fastEcology)
                    return "Disable fast ecology before stepping time; it changes the tick increment.";
                return null;
            }
        }

        public void TickOnce() => Find.TickManager.DoSingleTick();
        public void Pause() => Find.TickManager.Pause();
    }
}
