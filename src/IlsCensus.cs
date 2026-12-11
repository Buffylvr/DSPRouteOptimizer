using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RouteOptimizer
{
    /// <summary>
    /// Measures what interstellar logistics is short on, and why, without writing any files.
    ///
    /// Every 60 game ticks it reads every ILS demand and supply slot and every working ship. Each window
    /// (60 game seconds by default) it turns that into an <see cref="IlsReport"/>: per item the share of time demand
    /// slots were dry and the main cause, per starved planet where the item comes from and the nearest stocked
    /// alternatives, supplier-side shipping capacity, and same-planet supply. Only the latest report is kept.
    ///
    /// Reads vanilla data only (stations, ships, astros, routes, production stats).
    /// </summary>
    public static partial class IlsCensus
    {
        public static bool Enabled = true;
        public static int WindowTicks = 3600;
        public const int SampleTicks = 60;
        private const double StarvedShare = 0.10;   // a slot dry 10%+ of the window is "starved"
        private const int MaxOptions = 5;
        private const double MinOptionFill = 0.5;
        private const double SaturatedBusy = 0.5, SaturatedFill = 0.8;

        /// <summary>The last finished window, or null before the first one.</summary>
        public static IlsReport Latest { get; private set; }

        /// <summary>Raised on the main thread when a new report is ready.</summary>
        public static event Action<IlsReport> ReportReady;

        private sealed class SlotStat
        {
            public int ItemId, Gid, StationId, Slot, PlanetId;
            public int Samples, Dry;
            public readonly int[] Cause = new int[DryCauses.Count];
            public ERemoteRoutePriority Priority;
            public Dictionary<int, int> Sources;
            public bool CollectorsOff; // Orbital Collector is off on this ILS (last sample; Hydrogen/Deuterium only)
        }

        private sealed class SupplierStat
        {
            public int PlanetId, ItemId, Stations, Collectors; // Stations includes orbital collectors
            public long StationSamples, ShipStationSamples, AllShipsOut, Charging;
            public double FillSum;
            // vessel samples: all vessels at these ILS, their vessels out on any trip, and trips of this item by
            // their own vessels (Own) or by the consumers' vessels fetching it (Fetched), with the trip distance
            public long ShipsSum, WorkSum, OwnTrips, FetchedTrips, DistTrips;
            public double DistLySum;
        }

        private sealed class SupplyAgg
        {
            public int Shippable, CollectorShippable;
        }

        private static readonly Dictionary<long, SlotStat> slots = new Dictionary<long, SlotStat>();
        private static readonly Dictionary<long, SupplierStat> suppliers = new Dictionary<long, SupplierStat>();
        private static readonly HashSet<long> seenThisSample = new HashSet<long>();
        /// <summary>Game minutes a new ILS demand slot (newly built, or switched to an item or to demand) is left out of
        /// shortages, so ILS still filling up for the first time, e.g. on a planet just pasted from a blueprint, don't alarm.</summary>
        public static float NewSlotGraceMinutes = 10f;
        // per demand slot and item: the tick it was first seen asking for the item (long.MinValue = there at load) and last seen
        private static readonly Dictionary<(long, int), (long first, long last)> slotAge = new Dictionary<(long, int), (long, long)>();
        private static bool firstSample = true;
        private static int youngSlots;
        // per (planet, item): ILS left out in the last sample because they are marked "collectors off on purpose"
        private static Dictionary<(int, int), int> hiddenCollectorsOff = new Dictionary<(int, int), int>();
        private static readonly Dictionary<int, int> slotCap = new Dictionary<int, int>();
        private static Dictionary<int, SupplyAgg> supply = new Dictionary<int, SupplyAgg>();
        private static readonly Dictionary<int, long> lastProduced = new Dictionary<int, long>();
        private static readonly Dictionary<int, long> lastConsumed = new Dictionary<int, long>();
        private static long lastSampleTick = -1, windowStartTick = -1, lastReportTick = -1;
        // lifetime produced / consumed / shipped out per (planet, item) at the last report
        private static readonly Dictionary<long, (long prod, long cons, long outv)> lastPlanetTotals = new Dictionary<long, (long, long, long)>();
        private const int MaxSuggestedIls = 20;
        /// <summary>Share of its ILS carry a planet must already use before more ILS are suggested.</summary>
        public const double NearLimitPct = 75;
        // Trip energy = 6 MJ + 30 J/m x distance + min(speed, 3000) x 200 kJ + 100 MJ to warp; about 1.4 GJ for 10 LY.
        private const long ChargingBelowJ = 1_400_000_000;
        private static int samples;
        private static bool failed;

        /// <summary>Forget everything (new game or load).</summary>
        public static void Reset()
        {
            slots.Clear();
            suppliers.Clear();
            slotCap.Clear();
            supply = new Dictionary<int, SupplyAgg>();
            lastProduced.Clear();
            lastConsumed.Clear();
            lastPlanetTotals.Clear();
            routeHeld.Clear();
            staleHeld.Clear();
            slotAge.Clear();
            firstSample = true;
            youngSlots = 0;
            hiddenCollectorsOff = new Dictionary<(int, int), int>();
            lastSampleTick = windowStartTick = lastReportTick = -1;
            samples = 0;
            failed = false;
            Latest = null;
            pass = 0;
            reportTask = null;
            reportRetries = 0;
            MaxCounter.Reset();
        }

        /// <summary>Called every frame from Plugin.Update.</summary>
        public static void Tick()
        {
            if (!Enabled || failed)
            {
                return;
            }
            GameData data = GameMain.data;
            if (data?.galacticTransport?.stationPool == null || GameMain.galaxy == null || !GameMain.isRunning || GameMain.isPaused)
            {
                return;
            }
            long tick = GameMain.gameTick;
            if (tick < lastSampleTick)
            {
                Reset(); // time went backwards: another save was loaded
            }
            try
            {
                MaxCounter.Step(data);
                // 1.3.1: the window report is built on a worker thread (it took ~14 ms on the main save, a stutter
                // every report). Sampling waits until it is done, so the census data it reads doesn't change under it.
                if (reportTask != null)
                {
                    if (!reportTask.IsCompleted)
                    {
                        return;
                    }
                    System.Threading.Tasks.Task<IlsReport> t = reportTask;
                    reportTask = null;
                    if (t.IsFaulted || t.Result == null)
                    {
                        // the game changed something it read (built/removed a station): try again next sample
                        reportRetries++;
                        if (reportRetries > 3) throw t.Exception?.GetBaseException() ?? new Exception("report failed");
                        return;
                    }
                    reportRetries = 0;
                    Latest = t.Result;
                    NewWindow(reportTick);
                    ReportReady?.Invoke(t.Result);
                    return;
                }
                if (pass == 0)
                {
                    if (lastSampleTick >= 0 && tick - lastSampleTick < SampleTicks)
                    {
                        return;
                    }
                    if (windowStartTick < 0)
                    {
                        windowStartTick = tick;
                        ReadProductionTotals(lastProduced, lastConsumed);
                        lastReportTick = tick;
                    }
                    BeginSample();
                }
                // 1.3.1 (2026-12-10): one sample used to scan every ILS in a single frame (~9 ms on the main save, a
                // stutter every second). Now it resumes across frames, at most FrameBudgetMs of work per frame.
                if (!StepSample(data))
                {
                    return;
                }
                // the next sample is due SampleTicks after this one finished, so a sample spread over many frames never
                // runs back to back with the next one (1.3.1 fix: it ran every frame at ~0.6 ms)
                lastSampleTick = tick;
                if (tick - windowStartTick >= WindowTicks)
                {
                    reportTick = tick;
                    reportTask = System.Threading.Tasks.Task.Run(() => BuildReport(data, reportTick));
                }
            }
            catch (Exception e)
            {
                failed = true;
                Plugin.Log?.LogError("ILS monitor stopped after an error: " + e);
            }
        }

        private static void NewWindow(long tick)
        {
            // forget slots gone for a whole window (removed, or no longer asking for that item)
            foreach (var k in slotAge.Where(kv => kv.Value.last < windowStartTick).Select(kv => kv.Key).ToList())
            {
                slotAge.Remove(k);
            }
            slots.Clear();
            suppliers.Clear();
            slotCap.Clear();
            samples = 0;
            windowStartTick = tick;
        }

        // ---------------------------------------------------------------- sampling

        // ---- resumable sample (1.3.1) ----
        public static double FrameBudgetMs = 0.25;
        private static System.Threading.Tasks.Task<IlsReport> reportTask;
        private static long reportTick;
        private static int reportRetries;
        private static int pass;           // 0 idle, 1 supply, 2 demand, 3 shipments
        private static int cursor;
        private static Dictionary<int, SupplyAgg> newSupply;
        private static int youngSlotsNow;
        private static Dictionary<(int, int), int> hiddenNow;
        private static int shipCarries;

        private static void BeginSample()
        {
            shipCarries = GameMain.history.logisticShipCarries;
            newSupply = new Dictionary<int, SupplyAgg>();
            seenThisSample.Clear();
            youngSlotsNow = 0;
            hiddenNow = new Dictionary<(int, int), int>();
            pass = 1;
            cursor = 1;
        }

        /// <summary>Runs the current sample for up to FrameBudgetMs; true when the whole sample has finished.</summary>
        private static bool StepSample(GameData data)
        {
            GalacticTransport gt = data.galacticTransport;
            StationComponent[] pool = gt.stationPool;
            long budget = (long)(FrameBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int done = 0;
            while (pass != 0)
            {
                int end = Math.Min(gt.stationCursor, pool.Length);
                if (cursor >= end)
                {
                    if (pass == 1)
                    {
                        supply = newSupply;
                        pass = 2;
                    }
                    else if (pass == 2)
                    {
                        youngSlots = youngSlotsNow;
                        hiddenCollectorsOff = hiddenNow;
                        firstSample = false;
                        pass = 3;
                    }
                    else
                    {
                        samples++;
                        pass = 0;
                        return true;
                    }
                    cursor = 1;
                    continue;
                }
                int gid = cursor++;
                StationComponent sc = pool[gid];
                if (pass == 1) SupplyStation(gid, sc);
                else if (pass == 2) DemandStation(gid, sc);
                else ShipmentStation(gid, sc, pool);
                if ((++done & 31) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() - t0 > budget)
                {
                    return false;
                }
            }
            return false;
        }

        // Pass 1: supply.
        private static void SupplyStation(int gid, StationComponent sc)
        {
            // orbital collectors only supply; the demanding planets' vessels fetch from them
            if (sc == null || sc.gid != gid || sc.storage == null)
            {
                return;
            }
            int minLoad = (shipCarries - 1) * sc.deliveryShips / 100;
            for (int s = 0; s < sc.storage.Length; s++)
            {
                StationStore st = sc.storage[s];
                if (st.itemId <= 0 || st.max <= 0 || st.remoteLogic != ELogisticStorage.Supply)
                {
                    continue;
                }
                if (!newSupply.TryGetValue(st.itemId, out SupplyAgg a))
                {
                    a = new SupplyAgg();
                    newSupply[st.itemId] = a;
                }
                if (Shippable(st, minLoad))
                {
                    a.Shippable++;
                    if (sc.isCollector) a.CollectorShippable++;
                }
                if (sc.isStellar)
                {
                    long key = ((long)sc.planetId << 20) | (uint)st.itemId;
                    if (!suppliers.TryGetValue(key, out SupplierStat sup))
                    {
                        sup = new SupplierStat { PlanetId = sc.planetId, ItemId = st.itemId };
                        suppliers[key] = sup;
                    }
                    if (seenThisSample.Add(key))
                    {
                        sup.Stations = 0;
                        sup.Collectors = 0;
                    }
                    sup.Stations++;
                    sup.StationSamples++;
                    sup.FillSum += (double)st.count / st.max;
                    if (sc.isCollector)
                    {
                        sup.Collectors++;
                        continue;
                    }
                    sup.ShipStationSamples++;
                    sup.ShipsSum += sc.idleShipCount + sc.workShipCount;
                    sup.WorkSum += sc.workShipCount;
                    if (sc.idleShipCount == 0)
                    {
                        sup.AllShipsOut++;
                    }
                    else if (sc.energy < ChargingBelowJ)
                    {
                        // idle ships, but not enough energy for a typical warp trip: waiting to charge
                        sup.Charging++;
                    }
                }
            }
        }

        // Pass 2: demand.
        private static void DemandStation(int gid, StationComponent sc)
        {
            if (sc == null || sc.gid != gid || sc.isCollector || sc.storage == null)
            {
                return;
            }
            for (int s = 0; s < sc.storage.Length; s++)
            {
                StationStore st = sc.storage[s];
                if (st.itemId <= 0 || st.max <= 0 || st.remoteLogic != ELogisticStorage.Demand)
                {
                    continue;
                }
                long key = ((long)gid << 4) | (uint)s;
                long now = GameMain.gameTick;
                if (!slotAge.TryGetValue((key, st.itemId), out var age))
                {
                    // slots already there when the game loads count at once; later ones wait out the grace time
                    age = (firstSample ? long.MinValue : now, now);
                }
                slotAge[(key, st.itemId)] = (age.first, now);
                if (age.first != long.MinValue && now - age.first < (long)(NewSlotGraceMinutes * 3600))
                {
                    youngSlotsNow++;
                    continue;
                }
                bool collectorsOff = sc.isStellar && !sc.includeOrbitCollector && IlsActions.CollectorsOffItems.Contains(st.itemId);
                if (collectorsOff && IlsActions.CollectorsOffOnPurpose(sc.planetId, sc.id, st.itemId))
                {
                    // the player marked it: it gets this item from planet ILS on purpose, so it is not a shortage
                    hiddenNow.TryGetValue((sc.planetId, st.itemId), out int h);
                    hiddenNow[(sc.planetId, st.itemId)] = h + 1;
                    continue;
                }
                if (!slots.TryGetValue(key, out SlotStat slot) || slot.ItemId != st.itemId)
                {
                    slot = new SlotStat { ItemId = st.itemId, Gid = gid, StationId = sc.id, Slot = s, PlanetId = sc.planetId };
                    slots[key] = slot;
                }
                slot.Samples++;
                slot.Priority = sc.routePriority;
                slot.CollectorsOff = collectorsOff;
                if (st.count >= Math.Max(1, st.max / 50))
                {
                    continue;
                }
                slot.Dry++;
                int incoming = Math.Max(0, st.remoteOrder);
                DryCause cause;
                if (!supply.TryGetValue(st.itemId, out SupplyAgg sup) || sup.Shippable == 0)
                {
                    cause = DryCause.MakeMore;
                }
                else if (st.max - st.count - incoming < shipCarries)
                {
                    cause = st.max >= MaxSlotFor(sc) ? DryCause.TripTooLong : DryCause.RaiseMax;
                }
                else if (incoming == 0)
                {
                    cause = collectorsOff && sup.CollectorShippable > 0 ? DryCause.CollectorsOff : DryCause.NotDispatched;
                }
                else if (sc.idleShipCount == 0)
                {
                    cause = DryCause.MoreShips;
                }
                else
                {
                    cause = DryCause.DeliverySlow;
                }
                slot.Cause[(int)cause]++;
            }
        }

        // Pass 3: where shipments come from. A working ship carries one item between its own station and
        // otherGId; whichever end demands the item is the consumer.
        private static void ShipmentStation(int gid, StationComponent sc, StationComponent[] pool)
        {
            if (sc == null || sc.gid != gid || !sc.isStellar || sc.workShipDatas == null)
            {
                return;
            }
            int n = Math.Min(sc.workShipCount, sc.workShipDatas.Length);
            for (int k = 0; k < n; k++)
            {
                int item = sc.workShipDatas[k].itemId;
                int other = sc.workShipDatas[k].otherGId;
                if (item <= 0 || other <= 0 || other >= pool.Length || pool[other] == null)
                {
                    continue;
                }
                StationComponent consumer = sc, supplier = pool[other];
                int s = DemandSlot(sc, item);
                if (s < 0)
                {
                    consumer = pool[other];
                    supplier = sc;
                    s = DemandSlot(consumer, item);
                }
                if (s < 0 || !slots.TryGetValue(((long)consumer.gid << 4) | (uint)s, out SlotStat slot))
                {
                    continue;
                }
                if (slot.Sources == null)
                {
                    slot.Sources = new Dictionary<int, int>();
                }
                slot.Sources.TryGetValue(supplier.planetId, out int c);
                slot.Sources[supplier.planetId] = c + 1;
                if (suppliers.TryGetValue(((long)supplier.planetId << 20) | (uint)item, out SupplierStat ss))
                {
                    if (supplier == sc) ss.OwnTrips++; else ss.FetchedTrips++;
                    double ly = supplier.planetId != consumer.planetId ? Ly(GameMain.galaxy, supplier.planetId, consumer.planetId) : double.NaN;
                    if (!double.IsNaN(ly))
                    {
                        ss.DistLySum += ly;
                        ss.DistTrips++;
                    }
                }
            }
        }

        /// <summary>The same test DetermineDispatch uses: stock above the minimum load, after reserved loads.</summary>
        private static bool Shippable(StationStore st, int minLoad)
        {
            int threshold = st.max <= minLoad ? Math.Max(0, st.max - 1) : minLoad;
            return st.count > threshold && st.count + Math.Min(0, st.remoteOrder) > threshold;
        }

        private static int DemandSlot(StationComponent sc, int itemId)
        {
            StationStore[] st = sc.storage;
            if (st == null)
            {
                return -1;
            }
            for (int s = 0; s < st.Length; s++)
            {
                if (st[s].itemId == itemId && st[s].remoteLogic == ELogisticStorage.Demand)
                {
                    return s;
                }
            }
            return -1;
        }

        /// <summary>The highest limit a slot of this station can be set to (as the station window allows).</summary>
        internal static int MaxSlotFor(StationComponent sc)
        {
            if (slotCap.TryGetValue(sc.gid, out int cap))
            {
                return cap;
            }
            cap = int.MaxValue; // unknown: never claim the slot is at its cap
            try
            {
                PlanetFactory f = GameMain.galaxy.PlanetById(sc.planetId)?.factory;
                if (f != null && sc.entityId > 0 && sc.entityId < f.entityPool.Length)
                {
                    PrefabDesc pd = LDB.items.Select(f.entityPool[sc.entityId].protoId)?.prefabDesc;
                    if (pd != null && pd.stationMaxItemCount > 0)
                    {
                        cap = pd.stationMaxItemCount + (sc.isStellar ? GameMain.history.remoteStationExtraStorage : GameMain.history.localStationExtraStorage);
                    }
                }
            }
            catch
            {
            }
            slotCap[sc.gid] = cap;
            return cap;
        }

        // ---------------------------------------------------------------- report

        private static IlsReport BuildReport(GameData data, long tick)
        {
            var report = new IlsReport { Tick = tick, Samples = samples, NewSlotsWaiting = youngSlots };
            foreach (var kv in hiddenCollectorsOff) report.HiddenCollectorsOff[kv.Key] = kv.Value;
            GalaxyData galaxy = GameMain.galaxy;
            GalacticTransport gt = data.galacticTransport;

            var produced = new Dictionary<int, long>();
            var consumed = new Dictionary<int, long>();
            ReadProductionTotals(produced, consumed);
            double minutes = tick > lastReportTick ? (tick - lastReportTick) / 3600.0 : 0;

            // Supply totals per item (current).
            var supplyTotals = new Dictionary<int, (long count, long max, int stations, int shippable)>();
            int shipCarries = GameMain.history.logisticShipCarries;
            StationComponent[] pool = gt.stationPool;
            for (int gid = 1; gid < gt.stationCursor && gid < pool.Length; gid++)
            {
                StationComponent sc = pool[gid];
                if (sc == null || sc.gid != gid || sc.storage == null)
                {
                    continue;
                }
                int minLoad = (shipCarries - 1) * sc.deliveryShips / 100;
                foreach (StationStore st in sc.storage)
                {
                    if (st.itemId <= 0 || st.max <= 0 || st.remoteLogic != ELogisticStorage.Supply)
                    {
                        continue;
                    }
                    supplyTotals.TryGetValue(st.itemId, out var t);
                    supplyTotals[st.itemId] = (t.count + st.count, t.max + st.max, t.stations + 1, t.shippable + (Shippable(st, minLoad) ? 1 : 0));
                }
            }

            // Items.
            foreach (var g in slots.Values.Where(s => s.Samples > 0).GroupBy(s => s.ItemId))
            {
                long n = g.Sum(s => (long)s.Samples);
                long dry = g.Sum(s => (long)s.Dry);
                double dryPct = n == 0 ? 0 : 100.0 * dry / n;
                // short: dry 1%+ overall, or any single ILS starved (dry 10%+) even when the rest keep the average low
                if (dryPct < 1.0 && !g.Any(s => s.Dry >= s.Samples * StarvedShare))
                {
                    continue;
                }
                var it = new ItemShortage
                {
                    ItemId = g.Key,
                    Name = ItemName(g.Key),
                    DryPct = dryPct,
                    DemandSlots = g.Count(),
                    SlotsDry10 = g.Count(s => s.Dry >= s.Samples * StarvedShare),
                };
                long[] causes = new long[DryCauses.Count];
                foreach (SlotStat s in g)
                {
                    for (int c = 0; c < DryCauses.Count; c++)
                    {
                        causes[c] += s.Cause[c];
                    }
                }
                it.MainCause = (DryCause)Array.IndexOf(causes, causes.Max());
                for (int c = 0; c < DryCauses.Count; c++)
                {
                    it.CausePct[c] = dry == 0 ? 0 : 100.0 * causes[c] / dry;
                }
                if (minutes > 0)
                {
                    it.ProducedPerMin = Rate(produced, lastProduced, g.Key, minutes);
                    it.ConsumedPerMin = Rate(consumed, lastConsumed, g.Key, minutes);
                }
                if (supplyTotals.TryGetValue(g.Key, out var t) && t.max > 0)
                {
                    it.SupplyFillPct = 100.0 * t.count / t.max;
                    it.SupplyStations = t.stations;
                    it.SupplyShippable = t.shippable;
                }
                report.Shortages.Add(it);
            }
            report.Shortages.Sort((a, b) => b.DryPct.CompareTo(a.DryPct));

            // Starved planets.
            var starved = slots.Values.Where(s => s.Samples > 0 && s.Dry >= s.Samples * StarvedShare).ToList();
            var supplyPlanets = ReadSupplyPlanets(gt, new HashSet<int>(starved.Select(s => s.ItemId)));
            foreach (var g in starved.GroupBy(s => (s.PlanetId, s.ItemId)))
            {
                report.Planets.Add(BuildPlanetAdvice(g.Key.PlanetId, g.Key.ItemId, g.ToList(), galaxy, gt, supplyPlanets));
            }
            report.Planets.Sort((a, b) => (b.StarvedSlots * b.DryPct).CompareTo(a.StarvedSlots * a.DryPct));

            // Suppliers.
            foreach (var g in starved.GroupBy(s => s.ItemId))
            {
                report.Suppliers[g.Key] = BuildSupplierAdvice(g.Key, g.ToList());
            }
            BuildSupplyRows(report, data, minutes);
            BuildRouteReview(report, galaxy, gt);

            lastProduced.Clear();
            foreach (var kv in produced) lastProduced[kv.Key] = kv.Value;
            lastConsumed.Clear();
            foreach (var kv in consumed) lastConsumed[kv.Key] = kv.Value;
            lastReportTick = tick;
            return report;
        }

        private sealed class SupplyPlanet
        {
            public int PlanetId, Stations, Collectors, Shippable; // Stations includes orbital collectors
            public long Count, Max;
        }

        private static Dictionary<int, Dictionary<int, SupplyPlanet>> ReadSupplyPlanets(GalacticTransport gt, HashSet<int> items)
        {
            var result = new Dictionary<int, Dictionary<int, SupplyPlanet>>();
            StationComponent[] pool = gt.stationPool;
            int shipCarries = GameMain.history.logisticShipCarries;
            for (int gid = 1; gid < gt.stationCursor && gid < pool.Length; gid++)
            {
                StationComponent sc = pool[gid];
                if (sc == null || sc.gid != gid || !sc.isStellar || sc.storage == null)
                {
                    continue;
                }
                int minLoad = (shipCarries - 1) * sc.deliveryShips / 100;
                foreach (StationStore st in sc.storage)
                {
                    if (st.itemId <= 0 || st.max <= 0 || st.remoteLogic != ELogisticStorage.Supply || !items.Contains(st.itemId))
                    {
                        continue;
                    }
                    if (!result.TryGetValue(st.itemId, out var planets))
                    {
                        planets = new Dictionary<int, SupplyPlanet>();
                        result[st.itemId] = planets;
                    }
                    if (!planets.TryGetValue(sc.planetId, out SupplyPlanet p))
                    {
                        p = new SupplyPlanet { PlanetId = sc.planetId };
                        planets[sc.planetId] = p;
                    }
                    p.Stations++;
                    if (sc.isCollector) p.Collectors++;
                    p.Count += st.count;
                    p.Max += st.max;
                    if (Shippable(st, minLoad))
                    {
                        p.Shippable++;
                    }
                }
            }
            return result;
        }

        private static PlanetAdvice BuildPlanetAdvice(int planetId, int item, List<SlotStat> group, GalaxyData galaxy, GalacticTransport gt,
            Dictionary<int, Dictionary<int, SupplyPlanet>> supplyPlanets)
        {
            var adv = new PlanetAdvice
            {
                PlanetId = planetId,
                ItemId = item,
                StarvedSlots = group.Count,
                DryPct = 100.0 * group.Average(s => (double)s.Dry / s.Samples),
                NotPrioritize = group.Count(s => s.Priority == ERemoteRoutePriority.Ignore),
            };
            long[] causes = new long[DryCauses.Count];
            var sources = new Dictionary<int, int>();
            foreach (SlotStat s in group.OrderBy(s => s.StationId))
            {
                var ss = new StationSlot { Gid = s.Gid, PlanetId = s.PlanetId, StationId = s.StationId, Slot = s.Slot, ItemId = s.ItemId };
                adv.StarvedStations.Add(ss);
                if (s.CollectorsOff) adv.CollectorsOff.Add(ss);
            }
            foreach (SlotStat s in group)
            {
                for (int c = 0; c < DryCauses.Count; c++) causes[c] += s.Cause[c];
                if (s.Sources == null) continue;
                foreach (var kv in s.Sources)
                {
                    sources.TryGetValue(kv.Key, out int c);
                    sources[kv.Key] = c + kv.Value;
                }
            }
            adv.MainCause = (DryCause)Array.IndexOf(causes, causes.Max());
            int total = sources.Values.Sum();
            if (total > 0)
            {
                adv.AvgLy = sources.Sum(kv => kv.Value * Ly(galaxy, planetId, kv.Key)) / total;
                foreach (var kv in sources.OrderByDescending(kv => kv.Value).Take(5))
                {
                    adv.Sources.Add(new SourceShare { PlanetId = kv.Key, Ly = Ly(galaxy, planetId, kv.Key), SharePct = 100.0 * kv.Value / total });
                }
            }

            // The nearest planets with stock of the item, closest first.
            if (supplyPlanets.TryGetValue(item, out var planets))
            {
                var options = new List<SupplyOption>();
                foreach (SupplyPlanet p in planets.Values)
                {
                    if (p.PlanetId == planetId)
                    {
                        continue;
                    }
                    bool stocked = p.Shippable > 0 || (p.Max > 0 && (double)p.Count / p.Max >= MinOptionFill);
                    if (!stocked)
                    {
                        continue;
                    }
                    double ly = Ly(galaxy, planetId, p.PlanetId);
                    options.Add(new SupplyOption
                    {
                        PlanetId = p.PlanetId,
                        Ly = ly,
                        Stations = p.Stations,
                        Collectors = p.Collectors,
                        FillPct = p.Max == 0 ? 0 : 100.0 * p.Count / p.Max,
                        RouteSet = IlsActions.RouteExists(gt, planetId, p.PlanetId, item),
                        Closer = double.IsNaN(adv.AvgLy) || ly < adv.AvgLy,
                    });
                }
                adv.Options.AddRange(options.OrderBy(o => o.Ly).Take(MaxOptions));
            }

            adv.Local = BuildLocalAdvice(planetId, item, group, galaxy);
            return adv;
        }

        /// <summary>Local supply of the item on the starved planet itself (advanced miners or local-supply stations).</summary>
        private static LocalAdvice BuildLocalAdvice(int planetId, int item, List<SlotStat> group, GalaxyData galaxy)
        {
            PlanetTransport transport = galaxy.PlanetById(planetId)?.factory?.transport;
            if (transport?.stationPool == null)
            {
                return null;
            }
            var local = new LocalAdvice();
            for (int i = 1; i < transport.stationCursor && i < transport.stationPool.Length; i++)
            {
                StationComponent sc = transport.stationPool[i];
                if (sc == null || sc.id != i || sc.storage == null)
                {
                    continue;
                }
                foreach (StationStore st in sc.storage)
                {
                    if (st.itemId == item && st.localLogic == ELogisticStorage.Supply)
                    {
                        local.Suppliers++;
                        if (sc.isVeinCollector) local.Miners++;
                        local.Stock += st.count;
                    }
                }
            }
            if (local.Suppliers == 0)
            {
                return null;
            }
            foreach (SlotStat s in group)
            {
                StationComponent sc = s.StationId > 0 && s.StationId < transport.stationPool.Length ? transport.stationPool[s.StationId] : null;
                if (sc?.storage == null || sc.gid != s.Gid || s.Slot >= sc.storage.Length || sc.storage[s.Slot].itemId != item)
                {
                    continue;
                }
                if (sc.storage[s.Slot].localLogic == ELogisticStorage.Demand)
                {
                    local.AlreadyLocal++;
                }
                else
                {
                    local.NotLocalDemand.Add(new StationSlot { Gid = s.Gid, PlanetId = planetId, StationId = s.StationId, Slot = s.Slot, ItemId = item });
                    if (sc.idleDroneCount + sc.workDroneCount == 0)
                    {
                        local.WithoutDrones++;
                    }
                }
            }
            return local;
        }

        private static SupplierAdvice BuildSupplierAdvice(int item, List<SlotStat> starved)
        {
            var adv = new SupplierAdvice { ItemId = item };
            var delivered = new Dictionary<int, int>();
            foreach (SlotStat s in starved)
            {
                if (s.Sources == null) continue;
                foreach (var kv in s.Sources)
                {
                    delivered.TryGetValue(kv.Key, out int c);
                    delivered[kv.Key] = c + kv.Value;
                }
            }
            int deliveredTotal = delivered.Values.Sum();
            foreach (SupplierStat sup in suppliers.Values.Where(x => x.ItemId == item && x.StationSamples > 0))
            {
                double busy = sup.ShipStationSamples == 0 ? 0 : (double)sup.AllShipsOut / sup.ShipStationSamples;
                double fill = sup.FillSum / sup.StationSamples;
                delivered.TryGetValue(sup.PlanetId, out int d);
                adv.Planets.Add(new SupplierPlanet
                {
                    PlanetId = sup.PlanetId,
                    Stations = sup.Stations,
                    Collectors = sup.Collectors,
                    FillPct = 100 * fill,
                    AllShipsOutPct = 100 * busy,
                    ShareOfStarvedPct = deliveredTotal == 0 ? 0 : 100.0 * d / deliveredTotal,
                    Saturated = busy >= SaturatedBusy && fill >= SaturatedFill,
                });
            }
            adv.Planets.Sort((a, b) => b.AllShipsOutPct.CompareTo(a.AllShipsOutPct));
            adv.MostlyTripTooLong = starved.Count(s => Array.IndexOf(s.Cause, s.Cause.Max()) == (int)DryCause.TripTooLong) * 2 > starved.Count;
            return adv;
        }

        /// <summary>
        /// Per supplier planet and item: capacity (game's max production), actual production, local use and
        /// interstellar exports over the window, and how many more supply ILS would let it ship its spare output.
        /// </summary>
        private static void BuildSupplyRows(IlsReport report, GameData data, double minutes)
        {
            FactoryProductionStat[] prodPool = data.statistics?.production?.factoryStatPool;
            AstroTrafficStat[] trafficPool = data.statistics?.traffic?.factoryTrafficPool;
            var seen = new HashSet<long>();
            var shortItems = new HashSet<int>(report.Shortages.Select(x => x.ItemId));
            var made = new List<(SupplyRow row, SupplierStat sup)>();
            foreach (SupplierStat sup in suppliers.Values)
            {
                if (sup.StationSamples == 0)
                {
                    continue;
                }
                long key = ((long)sup.PlanetId << 20) | (uint)sup.ItemId;
                seen.Add(key);
                PlanetFactory factory = GameMain.galaxy.PlanetById(sup.PlanetId)?.factory;
                long prod = 0, cons = 0, outv = 0;
                float cap = float.NaN;
                if (factory != null)
                {
                    FactoryProductionStat ps = prodPool != null && factory.index < prodPool.Length ? prodPool[factory.index] : null;
                    int pi = ps?.productIndices != null && sup.ItemId < ps.productIndices.Length ? ps.productIndices[sup.ItemId] : 0;
                    if (pi > 0 && ps.productPool[pi]?.total != null)
                    {
                        prod = ps.productPool[pi].total[6];
                        cons = ps.productPool[pi].total[13];
                        cap = ps.productPool[pi].refProductSpeed; // only fresh if the game's dashboard counted it
                    }
                    if (MaxCounter.TryReadOne(sup.ItemId, factory.index, out double ownCap))
                    {
                        cap = (float)ownCap;
                    }
                    AstroTrafficStat ts = trafficPool != null && factory.index < trafficPool.Length ? trafficPool[factory.index] : null;
                    int ti = ts?.itemIndices != null && sup.ItemId < ts.itemIndices.Length ? ts.itemIndices[sup.ItemId] : 0;
                    if (ti > 0 && ts.trafficPool[ti]?.total != null)
                    {
                        outv = ts.trafficPool[ti].total[13]; // lifetime shipped out to other planets
                    }
                }
                var row = new SupplyRow
                {
                    PlanetId = sup.PlanetId,
                    ItemId = sup.ItemId,
                    SupplyIls = sup.Stations - sup.Collectors,
                    Collectors = sup.Collectors,
                    FillPct = 100 * sup.FillSum / sup.StationSamples,
                    AllShipsOutPct = sup.ShipStationSamples == 0 ? double.NaN : 100.0 * sup.AllShipsOut / sup.ShipStationSamples,
                    ChargingPct = sup.ShipStationSamples == 0 ? double.NaN : 100.0 * sup.Charging / sup.ShipStationSamples,
                    CapacityPerMin = cap > 0 ? cap : double.NaN,
                };
                if (minutes > 0 && lastPlanetTotals.TryGetValue(key, out var before))
                {
                    row.ProducedPerMin = (prod - before.prod) / minutes;
                    row.UsedPerMin = (cons - before.cons) / minutes;
                    row.ShippedPerMin = (outv - before.outv) / minutes;
                    if (row.SupplyIls > 0) row.PerIlsPerMin = row.ShippedPerMin / row.SupplyIls;
                }
                lastPlanetTotals[key] = (prod, cons, outv);
                made.Add((row, sup));
                if (!report.Supply.TryGetValue(sup.ItemId, out var rows))
                {
                    rows = new List<SupplyRow>();
                    report.Supply[sup.ItemId] = rows;
                }
                rows.Add(row);
            }
            // Average shipping distance per item, for suppliers that shipped nothing measurable this window.
            var itemLy = made.Where(m => m.sup.DistTrips > 0).GroupBy(m => m.sup.ItemId)
                .ToDictionary(g => g.Key, g => g.Sum(m => m.sup.DistLySum) / g.Sum(m => m.sup.DistTrips));
            int carries = GameMain.history?.logisticShipCarries ?? 0;
            foreach (var (row, sup) in made)
            {
                row.AvgLy = sup.DistTrips > 0 ? sup.DistLySum / sup.DistTrips : itemLy.TryGetValue(sup.ItemId, out double l) ? l : double.NaN;
                EstimateCarry(row, sup, carries);
                Suggest(row, shortItems.Contains(sup.ItemId));
            }
            foreach (var g in made.GroupBy(m => m.sup.ItemId))
            {
                ApplyItemNeed(g.Select(m => m.row).ToList(), shortItems.Contains(g.Key));
            }
            foreach (long k in lastPlanetTotals.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                lastPlanetTotals.Remove(k);
            }
            foreach (var rows in report.Supply.Values)
            {
                rows.Sort((a, b) => b.SuggestedExtraIls != a.SuggestedExtraIls ? b.SuggestedExtraIls.CompareTo(a.SuggestedExtraIls)
                    : (double.IsNaN(b.ShippedPerMin) ? 0 : b.ShippedPerMin).CompareTo(double.IsNaN(a.ShippedPerMin) ? 0 : a.ShippedPerMin));
            }
        }

        /// <summary>
        /// What its supply ILS can move at most, per minute: its own vessels that aren't busy with other items, each
        /// carrying a full load per round trip (the measured trip-time model at the current vessel speed and this
        /// planet's average shipping distance), plus what the consumers' own vessels fetch from it now (adding supply
        /// ILS doesn't add consumer vessels, so that part is taken as measured).
        /// </summary>
        private static void EstimateCarry(SupplyRow r, SupplierStat sup, int carries)
        {
            double make = !double.IsNaN(r.CapacityPerMin) ? r.CapacityPerMin : r.ProducedPerMin;
            double used = double.IsNaN(r.UsedPerMin) ? 0 : r.UsedPerMin;
            r.ExportPerMin = double.IsNaN(make) ? double.NaN : Math.Max(0, make - used);
            if (samples <= 0 || carries <= 0 || double.IsNaN(r.AvgLy) || r.SupplyIls <= 0)
            {
                return;
            }
            double ships = Math.Max(0, (double)(sup.ShipsSum - sup.WorkSum + sup.OwnTrips) / samples);
            double own = ships * carries * 60.0 / RoundTripSeconds(r.AvgLy);
            long trips = sup.OwnTrips + sup.FetchedTrips;
            double fetched = trips > 0 && !double.IsNaN(r.ShippedPerMin) ? Math.Max(0, r.ShippedPerMin) * sup.FetchedTrips / trips : 0;
            r.CarryPerMin = own + fetched;
            r.CarryPerIlsPerMin = own / r.SupplyIls;
        }

        /// <summary>
        /// Which limit the planet hits first. If it can export more than its ILS can carry, more ILS would let it ship
        /// more, and the suggestion is the gap divided by what one of its ILS can carry (shown whether or not anybody
        /// is short now: it is the room to grow). If its ILS can carry everything it can export, more ILS won't help.
        /// </summary>
        public static void Suggest(SupplyRow r, bool itemShort)
        {
            r.SuggestedExtraIls = 0;
            SuggestCore(r, itemShort);
            if (r.Limit == SupplyLimit.Ils && IlsActions.NoRoomPlanets.Contains(r.PlanetId))
            {
                // the player marked it: no room to land more ILS there
                r.SuggestedExtraIls = 0;
                r.Verdict = L.T($"Marked: no room for more ILS on this planet. Its ILS can carry about {Num(r.CarryPerMin)}/min of the {Num(r.ExportPerMin)}/min it could export.",
                    $"已标记：此星球没有空间再放置星际物流站。其站点约可运出 {Num(r.CarryPerMin)}/分钟，可运出产能为 {Num(r.ExportPerMin)}/分钟。");
            }
            if (r.SuggestedExtraIls > 0 && IlsActions.NoIlsItems.Contains(r.ItemId))
            {
                // the player marked the item: no more ILS wanted for it, on any planet
                r.SuggestedExtraIls = 0;
                r.Verdict = L.T($"Marked: no more ILS wanted for this item. Its ILS can carry about {Num(r.CarryPerMin)}/min of the {Num(r.ExportPerMin)}/min it could export.",
                    $"已标记：此物品不再需要更多站点。其站点约可运出 {Num(r.CarryPerMin)}/分钟，可运出产能为 {Num(r.ExportPerMin)}/分钟。");
            }
        }

        /// <summary>
        /// ILS were just marked "collectors off on purpose": take them out now, not at the next report. Drops their
        /// samples from the running window, removes them from the latest report's starved planets, drops items left
        /// with no starved planet from the shortages, and takes those off the notice.
        /// </summary>
        public static void ApplyCollectorsOffMarks()
        {
            foreach (long k in slots.Where(kv => kv.Value.CollectorsOff && IlsActions.CollectorsOffOnPurpose(kv.Value.PlanetId, kv.Value.StationId, kv.Value.ItemId))
                         .Select(kv => kv.Key).ToList())
            {
                slots.Remove(k);
            }
            IlsReport report = Latest;
            if (report == null)
            {
                return;
            }
            var touched = new HashSet<int>();
            foreach (PlanetAdvice p in report.Planets.ToList())
            {
                var marked = p.CollectorsOff.Where(s => IlsActions.CollectorsOffOnPurpose(s.PlanetId, s.StationId, s.ItemId)).ToList();
                if (marked.Count == 0)
                {
                    continue;
                }
                touched.Add(p.ItemId);
                foreach (StationSlot s in marked)
                {
                    p.CollectorsOff.Remove(s);
                    p.StarvedStations.Remove(s);
                }
                p.StarvedSlots -= marked.Count;
                report.HiddenCollectorsOff.TryGetValue((p.PlanetId, p.ItemId), out int h);
                report.HiddenCollectorsOff[(p.PlanetId, p.ItemId)] = h + marked.Count;
                if (p.StarvedSlots <= 0)
                {
                    report.Planets.Remove(p);
                }
            }
            foreach (int item in touched)
            {
                if (!report.Planets.Any(p => p.ItemId == item))
                {
                    // nothing else starved for it: it was only the marked ILS
                    report.Shortages.RemoveAll(s => s.ItemId == item);
                    IlsAlarm.DropFromNotice(item);
                }
            }
        }

        /// <summary>Re-run the supply verdicts of a report (after the player marks or unmarks a planet or an item).</summary>
        public static void Reapply(IlsReport report)
        {
            if (report == null) return;
            var shortItems = new HashSet<int>(report.Shortages.Select(x => x.ItemId));
            foreach (var kv in report.Supply)
            {
                foreach (SupplyRow r in kv.Value) Suggest(r, shortItems.Contains(kv.Key));
                ApplyItemNeed(kv.Value, shortItems.Contains(kv.Key));
            }
        }

        private static void SuggestCore(SupplyRow r, bool itemShort)
        {
            if (r.SupplyIls == 0 && r.Collectors > 0)
            {
                // nothing of its own to add vessels to: the demanding planets fetch it
                r.Limit = SupplyLimit.Unknown;
                r.Verdict = L.T("Orbital collectors: no vessels of their own, the planets that ask for it fetch it with their vessels. More ILS here won't help; more collectors make more.",
                    "轨道采集器：没有自己的运输船，由需求星球派运输船来取货。在此增加站点无济于事；增加采集器可提高产量。");
                return;
            }
            string charging = r.ChargingPct >= 25
                ? L.T($" Idle vessels wait to charge {r.ChargingPct:0}% of the time: check the planet's power and these ILS' max charging power.", $" 空闲运输船 {r.ChargingPct:0}% 的时间在等待充电：请检查该星球的电力和这些站的最大充电功率。")
                : "";
            if (double.IsNaN(r.ExportPerMin) || double.IsNaN(r.CarryPerMin))
            {
                r.Limit = SupplyLimit.Unknown;
                r.Verdict = L.T("measuring (needs a game minute of shipping)", "测量中（需要一游戏分钟的运输数据）") + charging;
                return;
            }
            double ceiling = Math.Min(r.ExportPerMin, r.CarryPerMin);
            r.LoadShare = ceiling > 0 && !double.IsNaN(r.ShippedPerMin) ? r.ShippedPerMin / ceiling : double.NaN;
            if (r.CarryPerMin >= r.ExportPerMin)
            {
                r.Limit = SupplyLimit.Throughput;
                r.Verdict = L.T("Throughput maximized. More ILS won't help.", "运力已足够运出全部产能。增加站点无济于事。") + charging;
                return;
            }
            r.Limit = SupplyLimit.Ils;
            if (double.IsNaN(r.CarryPerIlsPerMin) || r.CarryPerIlsPerMin <= 0)
            {
                r.SuggestedExtraIls = 1;
                r.Verdict = L.T("It can make more than its ILS can carry: more ILS would help.", "产能超过站点运力：增加站点会有帮助。") + charging;
                return;
            }
            double gap = r.ExportPerMin - r.CarryPerMin;
            int extra = Math.Max(1, Math.Min(MaxSuggestedIls, (int)Math.Ceiling(gap / r.CarryPerIlsPerMin)));
            string capped = extra == MaxSuggestedIls ? L.T($" (capped at {MaxSuggestedIls})", $"（上限 {MaxSuggestedIls}）") : "";
            double pct = double.IsNaN(r.LoadShare) ? 0 : 100 * r.LoadShare;
            if (pct >= NearLimitPct)
            {
                // its ILS already move most of what they can: more demand would go unserved without more ILS
                r.SuggestedExtraIls = extra;
                r.Verdict = L.T($"Near its ILS limit ({pct:0}% used). +{extra} ILS{capped} would let it ship all {Num(r.ExportPerMin)}/min.", $"接近站点运力上限（已用 {pct:0}%）。+{extra} 个站{capped} 即可运出全部 {Num(r.ExportPerMin)}/分钟。") + charging;
                return;
            }
            // room to grow: demand, not its ILS, limits it now, so no +ILS yet
            r.Verdict = L.T($"OK now ({pct:0}% of what its ILS can carry). It can make more than its ILS can carry: if demand grows past that, about {extra} more ILS{capped} would let it ship all {Num(r.ExportPerMin)}/min.", $"目前正常（已用站点运力的 {pct:0}%）。产能超过站点运力：若需求增长超过运力，约再增加 {extra} 个站{capped} 即可运出全部 {Num(r.ExportPerMin)}/分钟。")
                + charging;
        }

        /// <summary>
        /// More ILS for an item only help if it is short somewhere, or if its suppliers together already ship
        /// 75%+ of what their ILS can carry. Otherwise the others have room: drop the per-planet suggestions.
        /// </summary>
        public static void ApplyItemNeed(List<SupplyRow> rows, bool itemShort)
        {
            if (itemShort || !rows.Any(r => r.SuggestedExtraIls > 0))
            {
                return;
            }
            var known = rows.Where(r => !double.IsNaN(r.CarryPerMin) && !double.IsNaN(r.ShippedPerMin)).ToList();
            double carry = known.Sum(r => r.CarryPerMin), shipped = known.Sum(r => r.ShippedPerMin);
            double pct = carry > 0 ? 100 * shipped / carry : 0;
            if (pct >= NearLimitPct)
            {
                return;
            }
            foreach (SupplyRow r in rows.Where(r => r.SuggestedExtraIls > 0))
            {
                double own = double.IsNaN(r.LoadShare) ? 0 : 100 * r.LoadShare;
                r.SuggestedExtraIls = 0;
                r.Verdict = L.T($"Near its ILS limit ({own:0}% used), but nothing is short and all suppliers together ship only {pct:0}% of what their ILS can carry: more ILS here won't help now.",
                    $"接近站点运力上限（已用 {own:0}%），但没有短缺，且所有供应星球合计只用了站点运力的 {pct:0}%：目前在此增加站点无济于事。");
            }
        }

        /// <summary>"12 ILS", "40 orbital collectors" or "2 ILS + 40 orbital collectors".</summary>
        public static string StationsText(int stations, int collectors)
        {
            int ils = stations - collectors;
            string a = ils > 0 ? L.T($"{ils} ILS", $"{ils} 个站") : null;
            string b = collectors > 0 ? L.T($"{collectors} orbital collector{(collectors == 1 ? "" : "s")}", $"{collectors} 个轨道采集器") : null;
            return a != null && b != null ? a + " + " + b : a ?? b ?? L.T("0 ILS", "0 个站");
        }

        private static string Num(double v) => double.IsNaN(v) ? "-" : v >= 1e6 ? (v / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M" : v >= 1e4 ? (v / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "k" : v.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>Count max production of one item on these planets (1.3.1: our own spread-out counter, not the
        /// game's recount, which stalled ~10-25 ms per big planet). Ready for the next report.</summary>
        public static void RequestCapacity(int itemId, IEnumerable<int> planetIds)
        {
            GameData data = GameMain.data;
            if (data == null || MaxCounter.Running)
            {
                return;
            }
            var idx = new List<int>();
            foreach (int id in planetIds)
            {
                PlanetFactory f = GameMain.galaxy?.PlanetById(id)?.factory;
                if (f != null) idx.Add(f.index);
            }
            MaxCounter.Begin(data, new[] { itemId }, idx);
        }

        // ---------------------------------------------------------------- helpers

        // Lifetime totals across all planets: total[6] = produced, total[13] = consumed.
        private static void ReadProductionTotals(Dictionary<int, long> produced, Dictionary<int, long> consumed)
        {
            FactoryProductionStat[] pool = GameMain.data.statistics?.production?.factoryStatPool;
            if (pool == null)
            {
                return;
            }
            int count = GameMain.data.factoryCount;
            for (int i = 0; i < count && i < pool.Length; i++)
            {
                FactoryProductionStat stat = pool[i];
                if (stat?.productPool == null)
                {
                    continue;
                }
                for (int p = 1; p < stat.productCursor && p < stat.productPool.Length; p++)
                {
                    ProductStat ps = stat.productPool[p];
                    if (ps?.total == null || ps.total.Length < 14)
                    {
                        continue;
                    }
                    produced.TryGetValue(ps.itemId, out long pv);
                    produced[ps.itemId] = pv + ps.total[6];
                    consumed.TryGetValue(ps.itemId, out long cv);
                    consumed[ps.itemId] = cv + ps.total[13];
                }
            }
        }

        private static double Rate(Dictionary<int, long> now, Dictionary<int, long> before, int id, double minutes)
        {
            now.TryGetValue(id, out long n);
            return before.TryGetValue(id, out long b) ? (n - b) / minutes : double.NaN;
        }

        public static double Ly(GalaxyData galaxy, int a, int b)
        {
            AstroData[] astros = galaxy.astrosData;
            if (a <= 0 || b <= 0 || a >= astros.Length || b >= astros.Length)
            {
                return double.NaN;
            }
            return (astros[a].uPos - astros[b].uPos).magnitude / GalaxyData.LY;
        }

        public static string PlanetName(int id) =>
            GameMain.galaxy?.PlanetById(id)?.displayName ?? ("planet " + id);

        public static string ItemName(int id)
        {
            try { return LDB.items.Select(id)?.name ?? ("item " + id); }
            catch { return "item " + id; }
        }
    }
}
