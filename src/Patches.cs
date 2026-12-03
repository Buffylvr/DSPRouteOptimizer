using HarmonyLib;

namespace RouteOptimizer
{
    internal static class Patches
    {
        /// <summary>Keeps clicks and typing in our window from reaching the game.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput.UpdateGameStates))]
        public static void VFInput_UpdateGameStates_Postfix()
        {
            if (IlsWindow.MouseOverUs)
            {
                VFInput.onGUI = true;
                VFInput.onGUIOperate = true;
            }
            if (IlsWindow.Typing)
            {
                VFInput.inputing = true;
            }
        }
    }
}
