using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RouteOptimizer
{
    /// <summary>
    /// The ILS shortage alarm: goes off when an item's ILS demand slots are dry more than ThresholdPct of the time
    /// across the cluster, or any one planet's starved ILS of it are dry PlanetThresholdPct of the time or more,
    /// for HoldWindows windows in a row. Settings are saved with the game (set in the Route Optimizer window).
    /// </summary>
    public static class IlsAlarm
    {
        // saved settings
        public static bool Enabled = true;
        public static double ThresholdPct = 5;
        public static double PlanetThresholdPct = 25;
        public static int HoldWindows = 2;
        public static bool PlaySound = true;
        public static float SnoozeMinutes = 10f;
        public static readonly HashSet<int> IgnoredItems = new HashSet<int>();

        // runtime
        public static AlarmState State { get; private set; } = AlarmState.Normal;
        public static readonly List<ItemShortage> Raised = new List<ItemShortage>();
        /// <summary>Starved planets (ILS dry 10%+ of the time) per raised item, worst first, for the notice text.</summary>
        public static readonly Dictionary<int, List<PlanetAdvice>> StarvedPlanets = new Dictionary<int, List<PlanetAdvice>>();
        private static int windowsOver;
        private static long snoozeUntilTick;
        /// <summary>Game minutes an item stays out of the alarm after a fix for it is applied from the window.</summary>
        public const float FixQuietMinutes = 10f;
        // item -> game tick until which it stays out of the alarm (a route or local receive was just set for it)
        private static readonly Dictionary<int, long> quietUntil = new Dictionary<int, long>();
        // items whose quiet time just ended: if still short they alarm at once, without waiting HoldWindows again
        private static readonly HashSet<int> quietEnded = new HashSet<int>();

        public static bool IsShown => State == AlarmState.Alarming || State == AlarmState.Snoozed;

        /// <summary>The notice is on screen only while alarming: Snooze hides it entirely (Unsnooze is in the window).</summary>
        public static bool NoticeShown => State == AlarmState.Alarming;

        public static void ResetRuntime()
        {
            State = AlarmState.Normal;
            Raised.Clear();
            StarvedPlanets.Clear();
            windowsOver = 0;
            snoozeUntilTick = 0;
            quietUntil.Clear();
            quietEnded.Clear();
        }

        /// <summary>
        /// A fix for the item was applied from the window (route added, local receive set): leave the item out of the
        /// alarm for FixQuietMinutes so the ILS can catch up, and take it off the notice now.
        /// </summary>
        public static void FixApplied(int itemId)
        {
            if (itemId <= 0 || GameMain.data == null)
            {
                return;
            }
            quietUntil[itemId] = GameMain.gameTick + (long)(FixQuietMinutes * 60 * 60);
            quietEnded.Remove(itemId);
            DropFromNotice(itemId);
        }

        /// <summary>Take an item off the notice now (ignored, or a fix applied); the notice goes away if it was the last one.</summary>
        public static void DropFromNotice(int itemId)
        {
            if (Raised.RemoveAll(s => s.ItemId == itemId) > 0)
            {
                StarvedPlanets.Remove(itemId);
                if (Raised.Count == 0)
                {
                    State = AlarmState.Normal;
                    windowsOver = 0;
                }
            }
        }

        /// <summary>Game seconds the item stays quiet after a fix (0 when it isn't).</summary>
        public static float QuietSecondsLeft(int itemId) =>
            GameMain.data != null && quietUntil.TryGetValue(itemId, out long until) && until > GameMain.gameTick ? (until - GameMain.gameTick) / 60f : 0f;

        private static bool Quiet(int itemId) => QuietSecondsLeft(itemId) > 0;

        public static void ResetSettings()
        {
            Enabled = true;
            ThresholdPct = 5;
            PlanetThresholdPct = 25;
            HoldWindows = 2;
            PlaySound = true;
            SnoozeMinutes = 10f;
            IgnoredItems.Clear();
        }

        /// <summary>Over the threshold, worst first (ignored items left out).</summary>
        public static List<ItemShortage> Over(IlsReport report) =>
            report.Shortages.Where(s => !IgnoredItems.Contains(s.ItemId) && !Quiet(s.ItemId)
                && ((s.DryPct >= ThresholdPct && s.SlotsDry10 > 0)
                    || report.Planets.Any(p => p.ItemId == s.ItemId && p.DryPct >= PlanetThresholdPct))).ToList();

        /// <summary>Called with every new report.</summary>
        public static void Evaluate(IlsReport report)
        {
            if (!Enabled)
            {
                ResetRuntime();
                return;
            }
            // quiet times that have run out
            foreach (int item in quietUntil.Where(kv => !Quiet(kv.Key)).Select(kv => kv.Key).ToList())
            {
                quietUntil.Remove(item);
                quietEnded.Add(item);
            }
            List<ItemShortage> over = Over(report);
            bool backFromQuiet = over.Any(s => quietEnded.Contains(s.ItemId));
            quietEnded.Clear();
            Raised.Clear();
            Raised.AddRange(over);
            StarvedPlanets.Clear();
            foreach (ItemShortage s in over)
            {
                List<PlanetAdvice> starved = report.Planets.Where(p => p.ItemId == s.ItemId).OrderByDescending(p => p.DryPct).ToList();
                if (starved.Count > 0) StarvedPlanets[s.ItemId] = starved;
            }
            if (over.Count == 0)
            {
                windowsOver = 0;
                State = AlarmState.Normal; // a snoozed alarm clears when the shortage is gone
                return;
            }
            windowsOver++;
            if (State == AlarmState.Snoozed)
            {
                if (GameMain.gameTick < snoozeUntilTick)
                {
                    return;
                }
                State = AlarmState.Alarming; // snooze over and still short: alarm again at once
                PlayAlarm();
                return;
            }
            // still short after the fix had its time: alarm again at once
            if (State == AlarmState.Normal && (windowsOver >= HoldWindows || backFromQuiet))
            {
                State = AlarmState.Alarming;
                PlayAlarm();
            }
        }

        public static void Snooze()
        {
            if (State == AlarmState.Alarming)
            {
                State = AlarmState.Snoozed;
                snoozeUntilTick = GameMain.gameTick + (long)(SnoozeMinutes * 60 * 60);
            }
        }

        public static void Unsnooze()
        {
            if (State == AlarmState.Snoozed)
            {
                State = AlarmState.Alarming;
            }
        }

        public static float SnoozeSecondsLeft => State == AlarmState.Snoozed ? (snoozeUntilTick - GameMain.gameTick) / 60f : 0f;

        private static void PlayAlarm()
        {
            if (PlaySound)
            {
                Sound.Play(Sound.Default);
            }
        }

        // ---------------------------------------------------------------- save

        public static void Write(BinaryWriter w)
        {
            w.Write(2);
            w.Write(Enabled);
            w.Write(ThresholdPct);
            w.Write(HoldWindows);
            w.Write(PlaySound);
            w.Write(SnoozeMinutes);
            w.Write(IgnoredItems.Count);
            foreach (int id in IgnoredItems)
            {
                w.Write(id);
            }
            w.Write(PlanetThresholdPct); // version 2
        }

        public static void Read(BinaryReader r)
        {
            int version = r.ReadInt32();
            Enabled = r.ReadBoolean();
            ThresholdPct = r.ReadDouble();
            HoldWindows = r.ReadInt32();
            PlaySound = r.ReadBoolean();
            SnoozeMinutes = r.ReadSingle();
            IgnoredItems.Clear();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                IgnoredItems.Add(r.ReadInt32());
            }
            PlanetThresholdPct = version >= 2 ? r.ReadDouble() : 25;
        }
    }
}
