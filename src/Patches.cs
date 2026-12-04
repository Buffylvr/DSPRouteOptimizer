using HarmonyLib;

namespace RouteOptimizer
{
    internal static class Patches
    {
        /// <summary>Keeps clicks and typing in our window from reaching the game.</summary>
        private static readonly System.Action<float> setMouseWheel =
            AccessTools.MethodDelegate<System.Action<float>>(AccessTools.PropertySetter(typeof(VFInput), "mouseWheel"));

        /// <summary>
        /// Camera zoom also comes from rebound zoom keys (read straight from Unity, not from mouseWheel): every camera
        /// reads these two, so zero them while the mouse is over our windows.
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput._cameraZoomIn), MethodType.Getter)]
        public static void VFInput_cameraZoomIn_Postfix(ref float __result)
        {
            if (IlsWindow.MouseOverUs) __result = 0f;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput._cameraZoomOut), MethodType.Getter)]
        public static void VFInput_cameraZoomOut_Postfix(ref float __result)
        {
            if (IlsWindow.MouseOverUs) __result = 0f;
        }

        /// <summary>Keeps the mouse wheel over our windows from also zooming the game camera behind them.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput.OnUpdate))]
        public static void VFInput_OnUpdate_Postfix()
        {
            if (IlsWindow.MouseOverUs && setMouseWheel != null)
            {
                setMouseWheel(0f);
            }
        }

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
