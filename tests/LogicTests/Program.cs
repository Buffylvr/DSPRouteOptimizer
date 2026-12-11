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
        SupplyLimits();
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
        IlsActions.NoRoomPlanets.Add(4242);
        IlsActions.CollectorsOffIls.Add((5402, 12, 1121));
        IlsActions.CollectorsOffPlanets.Add((104, 1120));
        IlsActions.NoIlsItems.Add(5201);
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
        Check(what + ": no-room planets and collectors-off marks",
            IlsActions.NoRoomPlanets.SetEquals(new[] { 4242 })
            && IlsActions.CollectorsOffIls.Count == 1 && IlsActions.CollectorsOffIls.Contains((5402, 12, 1121))
            && IlsActions.CollectorsOffPlanets.Count == 1 && IlsActions.CollectorsOffPlanets.Contains((104, 1120)));
        Check(what + ": collectors-off mark matches one ILS, or every ILS on a marked planet, for that item only",
            IlsActions.CollectorsOffOnPurpose(5402, 12, 1121) && !IlsActions.CollectorsOffOnPurpose(5402, 13, 1121)
            && !IlsActions.CollectorsOffOnPurpose(5402, 12, 1120)
            && IlsActions.CollectorsOffOnPurpose(104, 1, 1120) && IlsActions.CollectorsOffOnPurpose(104, 99, 1120) && !IlsActions.CollectorsOffOnPurpose(104, 1, 1121));
        Check(what + ": items marked 'no more ILS'", IlsActions.NoIlsItems.SetEquals(new[] { 5201 }));
        Check(what + ": only Hydrogen and Deuterium can be marked",
            IlsActions.CollectorsOffItems.SetEquals(new[] { 1120, 1121 }));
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

    /// <summary>Supply planets: which limit a planet hits first, and the +ILS count.</summary>
    private static void SupplyLimits()
    {
        // can export 90k, ILS can carry 56k (14k per ILS over 4 ILS), ships 40k: ILS-limited, near its limit
        var a = new SupplyRow { SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 40_000 };
        IlsCensus.Suggest(a, false);
        Check("supply: can make more than its ILS carry -> ILS-limited", a.Limit == SupplyLimit.Ils, a.Limit.ToString());
        Check("supply: 40k of 56k = 71% -> OK now, no +ILS yet (demand is the limit)", Math.Abs(a.LoadShare - 40.0 / 56) < 1e-9 && a.Verdict.StartsWith("OK now") && a.SuggestedExtraIls == 0, a.Verdict);
        var a2 = new SupplyRow { SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 30_000 };
        IlsCensus.Suggest(a2, true);
        Check("supply: a short item alone doesn't make a planet 'near its limit'", a2.SuggestedExtraIls == 0 && a2.Verdict.StartsWith("OK now"), a2.Verdict);
        // ILS can carry 120k, it can export 45k: throughput maximized
        var b = new SupplyRow { SupplyIls = 8, ExportPerMin = 45_000, CarryPerMin = 120_000, CarryPerIlsPerMin = 15_000, ShippedPerMin = 40_000 };
        IlsCensus.Suggest(b, true);
        Check("supply: ILS carry everything it can export -> throughput maximized, no +ILS", b.Limit == SupplyLimit.Throughput && b.SuggestedExtraIls == 0 && b.Verdict.StartsWith("Throughput maximized. More ILS won't help."), b.Verdict);
        // near the limit: 50k of 56k
        var c = new SupplyRow { SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 50_000 };
        IlsCensus.Suggest(c, false);
        Check("supply: 89% of carry -> near its ILS limit", c.Verdict.StartsWith("Near its ILS limit"), c.Verdict);
        Check("supply: +ILS = gap / carry per ILS, rounded up (34k / 14k = 3)", c.SuggestedExtraIls == 3, c.SuggestedExtraIls.ToString());
        // the same near-limit planet, but the item isn't short and the other suppliers have plenty of room
        var c2 = new SupplyRow { SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 50_000 };
        IlsCensus.Suggest(c2, false);
        var idle = new SupplyRow { SupplyIls = 40, ExportPerMin = 900_000, CarryPerMin = 600_000, CarryPerIlsPerMin = 15_000, ShippedPerMin = 60_000 };
        IlsCensus.Suggest(idle, false);
        IlsCensus.ApplyItemNeed(new System.Collections.Generic.List<SupplyRow> { c2, idle }, false);
        Check("supply: not short and suppliers together at 17% -> no +ILS anywhere", c2.SuggestedExtraIls == 0 && idle.SuggestedExtraIls == 0 && c2.Verdict.Contains("won't help now"), c2.Verdict);
        var c3 = new SupplyRow { SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 50_000 };
        IlsCensus.Suggest(c3, true);
        IlsCensus.ApplyItemNeed(new System.Collections.Generic.List<SupplyRow> { c3, new SupplyRow { CarryPerMin = 600_000, ShippedPerMin = 60_000 } }, true);
        Check("supply: short somewhere -> near-limit planet keeps its +ILS", c3.SuggestedExtraIls == 3, c3.SuggestedExtraIls.ToString());
        var d = new SupplyRow { SupplyIls = 4, ExportPerMin = double.NaN, CarryPerMin = 56_000 };
        IlsCensus.Suggest(d, true);
        Check("supply: unknown export -> measuring, no suggestion", d.Limit == SupplyLimit.Unknown && d.SuggestedExtraIls == 0);
        // the same near-limit planet, marked as having no room for more ILS: no suggestion, and unmarking brings it back
        var e = new SupplyRow { PlanetId = 4242, SupplyIls = 4, ExportPerMin = 90_000, CarryPerMin = 56_000, CarryPerIlsPerMin = 14_000, ShippedPerMin = 50_000 };
        IlsActions.NoRoomPlanets.Add(4242);
        IlsCensus.Suggest(e, true);
        Check("supply: planet marked 'no room' -> no +ILS", e.SuggestedExtraIls == 0 && e.Verdict.StartsWith("Marked: no room"), e.Verdict);
        IlsActions.NoRoomPlanets.Remove(4242);
        e.ItemId = 5201;
        IlsActions.NoIlsItems.Add(5201);
        IlsCensus.Suggest(e, true);
        Check("supply: item marked 'no more ILS' -> no +ILS", e.SuggestedExtraIls == 0 && e.Verdict.StartsWith("Marked: no more ILS"), e.Verdict);
        IlsActions.NoIlsItems.Remove(5201);
        IlsCensus.Suggest(e, true);
        Check("supply: unmarked again -> +3 ILS back", e.SuggestedExtraIls == 3, e.SuggestedExtraIls.ToString());
        // a gas giant with only orbital collectors: no vessels of its own, never +ILS
        var g = new SupplyRow { SupplyIls = 0, Collectors = 40, ExportPerMin = 90_000, ShippedPerMin = 80_000 };
        IlsCensus.Suggest(g, true);
        Check("supply: orbital collectors only -> no +ILS", g.SuggestedExtraIls == 0 && g.Verdict.StartsWith("Orbital collectors"), g.Verdict);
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
            IlsAlarm.State == AlarmState.Alarming && IlsAlarm.StarvedPlanets.TryGetValue(1006, out var wp) && wp[0].PlanetId == 101);
        IlsAlarm.ResetSettings();
        IlsAlarm.ResetRuntime();
    }

    private static void NumberParsing()
    {
        Check("parse: 7.5", Util.TryParse("7.5", out double v) && v == 7.5);
        Check("parse: junk rejected", !Util.TryParse("abc", out _));
    }
}
