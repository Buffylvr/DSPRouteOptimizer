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
        /// <summary>Worst starved planet per raised item (when there is one), for the notice text.</summary>
        public static readonly Dictionary<int, PlanetAdvice> WorstPlanet = new Dictionary<int, PlanetAdvice>();
        private static int windowsOver;
        private static long snoozeUntilTick;

        public static bool IsShown => State == AlarmState.Alarming || State == AlarmState.Snoozed;

        public static void ResetRuntime()
        {
            State = AlarmState.Normal;
            Raised.Clear();
            WorstPlanet.Clear();
            windowsOver = 0;
            snoozeUntilTick = 0;
        }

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
            report.Shortages.Where(s => !IgnoredItems.Contains(s.ItemId)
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
            List<ItemShortage> over = Over(report);
            Raised.Clear();
            Raised.AddRange(over);
            WorstPlanet.Clear();
            foreach (ItemShortage s in over)
            {
                PlanetAdvice worst = report.Planets.Where(p => p.ItemId == s.ItemId).OrderByDescending(p => p.DryPct).FirstOrDefault();
                if (worst != null) WorstPlanet[s.ItemId] = worst;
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
            if (State == AlarmState.Normal && windowsOver >= HoldWindows)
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
