using HarmonyLib;

namespace RouteOptimizer
{
    /// <summary>
    /// Escape closes our window first (user 2026-12-07: "if one of our windows is open and we hit Escape, get rid of
    /// our window, not a game window"). Runs right after the game reads the key (VFInput.OnUpdate), before any game
    /// window, tool or the menu sees it, and consumes it with VFInput.UseEscape(). One window per press; with none
    /// of ours open, Escape works as normal.
    /// </summary>
    internal static class EscapeClose
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput.OnUpdate))]
        public static void Postfix()
        {
            if (!VFInput.escape || GameMain.isPaused) return;
            if (IlsWindow.Open)
            {
                IlsWindow.Toggle();
                VFInput.UseEscape();
            }
        }
    }
}
