namespace RouteOptimizer
{
    /// <summary>
    /// For the author's Dashboard Alarms mod, which finds this class by reflection when both are installed.
    /// Neither mod depends on the other. Keep these signatures stable.
    /// </summary>
    public static class Api
    {
        /// <summary>Opens or closes the Route Optimizer window (Ctrl+Shift+I).</summary>
        public static void ToggleWindow()
        {
            if (IlsCensus.Enabled)
            {
                IlsWindow.Toggle();
            }
        }
    }
}
