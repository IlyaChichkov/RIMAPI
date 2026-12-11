using HarmonyLib;
using RIMAPI.Services;
using Waylith.UnityCompat;

namespace RIMAPI.Hooks
{
    // ScreenshotModeHandler intentionally leaves some UI visible. Suppress the
    // GUI passes for one captured frame, preserving the normal map post-effects
    // and the player's screenshot mode, developer mode and other UI settings.
    [HarmonyPatch(typeof(UnityWorld), nameof(UnityWorld.DispatchOnGUI))]
    internal static class ScreenshotHooks
    {
        private static bool Prefix() => !CameraService.HideCaptureUI;
    }
}
