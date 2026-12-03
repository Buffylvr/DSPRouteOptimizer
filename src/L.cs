// Shared file: kept identical in Dashboard Alarms and Route Optimizer (only the namespace differs). Change both together.
namespace RouteOptimizer
{
    /// <summary>
    /// English / Simplified Chinese text. The game's language picks one; every other language shows English.
    /// The Chinese text was written by an AI language model (the author doesn't know Chinese): corrections are welcome.
    /// </summary>
    internal static class L
    {
        /// <summary>True when the game is set to Simplified Chinese.</summary>
        public static bool Zh
        {
            get
            {
                try
                {
                    return Localization.isZHCN;
                }
                catch
                {
                    return false; // before the game's localization is loaded
                }
            }
        }

        public static string T(string en, string zh) => Zh ? zh : en;
    }
}
