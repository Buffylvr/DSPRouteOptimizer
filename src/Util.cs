using System.Globalization;

namespace RouteOptimizer
{
    /// <summary>State of the ILS shortage alarm.</summary>
    public enum AlarmState
    {
        Normal = 0,
        Alarming = 2,     // banner pulses, sound played once
        Snoozed = 4,      // silenced for a while; cleared when the shortage is gone
    }

    public static class Util
    {
        /// <summary>Accepts 1234, 1,234, 1.5k, 2M, 0.5G.</summary>
        public static bool TryParse(string s, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }
            s = s.Trim().Replace(",", "").Replace("_", "");
            double mul = 1;
            char last = char.ToLowerInvariant(s[s.Length - 1]);
            if (last == 'k') { mul = 1e3; s = s.Substring(0, s.Length - 1); }
            else if (last == 'm') { mul = 1e6; s = s.Substring(0, s.Length - 1); }
            else if (last == 'g' || last == 'b') { mul = 1e9; s = s.Substring(0, s.Length - 1); }
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                return false;
            }
            value = v * mul;
            return true;
        }
    }
}
