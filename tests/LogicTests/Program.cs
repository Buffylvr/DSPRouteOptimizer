using System;
using System.IO;
using System.Linq;
using RouteOptimizer;

// Offline checks of Route Optimizer's alarm rules, save format and trip-time model. No game code runs here.
internal static class Program
{
    private static int failures;

    private static int Main()
    {
        IlsAlarmHoldAndSnoozeRules();
        SaveRoundTrip();
        LegacyDashboardAlarmsData();
        TripTimes();
        NumberParsing();
        Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        return failures == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name + " " + detail);
        if (!ok)
        {
            failures++;
        }
    }

    private static void FillSettings()
    {
        IlsAlarm.ResetSettings();
        IlsAlarm.Enabled = false; IlsAlarm.ThresholdPct = 7.5; IlsAlarm.HoldWindows = 3; IlsAlarm.PlaySound = false; IlsAlarm.SnoozeMinutes = 20;
        IlsAlarm.PlanetThresholdPct = 33;
        IlsAlarm.IgnoredItems.Add(1131);
        IlsActions.ClearSaved();
        IlsActions.LocalChanges.Add(new IlsActions.LocalChange { PlanetId = 101, StationId = 5, Gid = 77, Slot = 2, ItemId = 1006, PreviousLocal = ELogisticStorage.Supply });
        IlsActions.DisabledRoutes.Add((101, 2304, 1006));
        IlsActions.Dismissed.Add(IlsActions.DismissKey(101, 1006, 2304));
    }

    private static void CheckSettings(string what)
    {
        var c = IlsActions.LocalChanges.FirstOrDefault();
        Check(what + ": alarm settings", !IlsAlarm.Enabled && IlsAlarm.ThresholdPct == 7.5 && IlsAlarm.HoldWindows == 3
            && !IlsAlarm.PlaySound && IlsAlarm.SnoozeMinutes == 20 && IlsAlarm.PlanetThresholdPct == 33 && IlsAlarm.IgnoredItems.Contains(1131));
        Check(what + ": local-receive changes", IlsActions.LocalChanges.Count == 1 && c.PlanetId == 101 && c.StationId == 5
            && c.Gid == 77 && c.Slot == 2 && c.ItemId == 1006 && c.PreviousLocal == ELogisticStorage.Supply);
        Check(what + ": switched-off routes and dismissed suggestions",
            IlsActions.DisabledRoutes.Count == 1 && IlsActions.DisabledRoutes[0] == (101, 2304, 1006)
            && IlsActions.Dismissed.Count == 1 && IlsActions.Dismissed.Contains(IlsActions.DismissKey(101, 1006, 2304)));
    }

    private static void SaveRoundTrip()
    {
        FillSettings();
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            SaveData.Write(w);
        }
        IlsAlarm.ResetSettings();
        IlsActions.ClearSaved();
        ms.Position = 0;
        using (var r = new BinaryReader(ms))
        {
            SaveData.Read(r);
            Check("save: reads to the end", r.BaseStream.Position == r.BaseStream.Length);
        }
        CheckSettings("save");
        Check("dismiss keys differ by supplier and item",
            IlsActions.DismissKey(101, 1006, 2304) != IlsActions.DismissKey(101, 1006, 2305) && IlsActions.DismissKey(101, 1006, 2304) != IlsActions.DismissKey(101, 1007, 2304));
        IlsActions.ClearSaved();
        IlsAlarm.ResetSettings();
    }

    /// <summary>The block Dashboard Alarms 1.1.0 test builds saved after their alarms is taken over as is.</summary>
    private static void LegacyDashboardAlarmsData()
    {
        FillSettings();
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
        {
            // what those builds wrote: IlsAlarm then IlsActions, no container header
            IlsAlarm.Write(w);
            IlsActions.Write(w);
        }
        IlsAlarm.ResetSettings();
        IlsActions.ClearSaved();
        ms.Position = 0;
        using (var r = new BinaryReader(ms))
        {
            SaveData.ReadLegacy(r);
            Check("legacy: reads to the end", r.BaseStream.Position == r.BaseStream.Length);
        }
        CheckSettings("legacy");
        Check("legacy: routes tagged by Dashboard Alarms count as ours",
            IlsActions.IsOurComment("Added by Dashboard Alarms") && IlsActions.IsOurComment(IlsActions.RouteComment) && !IlsActions.IsOurComment("my route"));
        IlsActions.ClearSaved();
        IlsAlarm.ResetSettings();
    }

    private static void TripTimes()
    {
        double refAt = IlsCensus.RoundTripSeconds(10, IlsCensus.RefSailSpeed, IlsCensus.RefWarpSpeed);
        Check("trip: reference speeds give the measured fit (26.5 s + 1.1 s/LY)", Math.Abs(refAt - (26.5 + 11)) < 1e-6, refAt.ToString("0.00"));
        // level 97 (measured 2026-12-02): 10-15 LY band went 38.2 s -> 36.2 s; the model at 12 LY should match within 0.5 s
        double at97 = IlsCensus.RoundTripSeconds(12, 29_100, 5_820_000), at84 = IlsCensus.RoundTripSeconds(12, 25_500, 5_100_000);
        Check("trip: level 97 saves about 2 s at 12 LY, as measured", Math.Abs((at84 - at97) - 2.0) < 0.5, (at84 - at97).ToString("0.00"));
        double f = (25_500 + 15 * 300) / 25_500.0;
        double faster = IlsCensus.RoundTripSeconds(10, 25_500 * f, 5_100_000 * f);
        Check("trip: faster vessels make the trip shorter", faster < refAt, faster.ToString("0.00"));
        Check("trip: the fixed 22 s doesn't shrink with speed", IlsCensus.RoundTripSeconds(0, 1e9, 1e12) > 21.9);
        Check("trip: bad speeds fall back to the reference", Math.Abs(IlsCensus.RoundTripSeconds(10, 0, double.NaN) - refAt) < 1e-6);
    }

    /// <summary>The shortage alarm only fires after HoldWindows windows over the threshold, and ignores ignored items.</summary>
    private static void IlsAlarmHoldAndSnoozeRules()
    {
        IlsAlarm.ResetSettings();
        IlsAlarm.ResetRuntime();
        IlsAlarm.PlaySound = false;
        IlsReport Report(double dry, int item = 1006)
        {
            var rep = new IlsReport();
            rep.Shortages.Add(new ItemShortage { ItemId = item, Name = "Coal", DryPct = dry, SlotsDry10 = 3, DemandSlots = 300 });
            return rep;
        }
        IlsAlarm.Evaluate(Report(3));
        Check("ils alarm: under threshold stays normal", IlsAlarm.State == AlarmState.Normal);
        IlsAlarm.Evaluate(Report(8));
        Check("ils alarm: first window over is not yet an alarm", IlsAlarm.State == AlarmState.Normal);
        IlsAlarm.Evaluate(Report(8));
        Check("ils alarm: second window over alarms", IlsAlarm.State == AlarmState.Alarming && IlsAlarm.Raised.Count == 1);
        IlsAlarm.Evaluate(Report(2));
        Check("ils alarm: clears when the shortage is gone", IlsAlarm.State == AlarmState.Normal && IlsAlarm.Raised.Count == 0);
        IlsAlarm.IgnoredItems.Add(1006);
        IlsAlarm.Evaluate(Report(50)); IlsAlarm.Evaluate(Report(50));
        Check("ils alarm: ignored items never alarm", IlsAlarm.State == AlarmState.Normal);
        IlsAlarm.IgnoredItems.Clear();
        IlsAlarm.ResetRuntime();
        IlsReport PlanetReport(double planetDry)
        {
            IlsReport rep = Report(2); // cluster-wide under the 5% threshold
            rep.Planets.Add(new PlanetAdvice { PlanetId = 101, ItemId = 1006, StarvedSlots = 4, DryPct = planetDry });
            return rep;
        }
        IlsAlarm.Evaluate(PlanetReport(20)); IlsAlarm.Evaluate(PlanetReport(20));
        Check("ils alarm: a planet under the planet threshold doesn't alarm", IlsAlarm.State == AlarmState.Normal);
        IlsAlarm.Evaluate(PlanetReport(35)); IlsAlarm.Evaluate(PlanetReport(35));
        Check("ils alarm: one planet over the planet threshold alarms though the cluster is under",
            IlsAlarm.State == AlarmState.Alarming && IlsAlarm.WorstPlanet.TryGetValue(1006, out var wp) && wp.PlanetId == 101);
        IlsAlarm.ResetSettings();
        IlsAlarm.ResetRuntime();
    }

    private static void NumberParsing()
    {
        Check("parse: 7.5", Util.TryParse("7.5", out double v) && v == 7.5);
        Check("parse: junk rejected", !Util.TryParse("abc", out _));
    }
}
