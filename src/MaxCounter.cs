using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace RouteOptimizer
{
    /// <summary>
    /// Supplier capacity (max production) for the Route Optimizer capacity view, without the game's
    /// ProductionExtraInfoCalculator. Same code as Dashboard Alarms 1.4.1's MaxCounter (keep the two in step).
    ///
    ///
    /// 1.4.1 (2026-12-10): asking the game for max production made it recount every planet of the alarm's area, one
    /// planet per tick, every StockRefreshSeconds. That recount also walks every belt for storage counts; on a
    /// 2M-white save each big planet cost 10-25 ms in its tick, a few seconds of lost UPS every ~40 s.
    ///
    /// This counter adds up only the watched items' reference production speeds, with the same formulas the game
    /// uses in CalculateFactory (assemblers, matrix labs, miners, fractionators, gamma receivers, orbital
    /// collectors; best unlocked proliferator; only powered machines), and spreads the work over frames with a fixed
    /// time budget. Alarms read the last finished pass.
    /// </summary>
    internal static class MaxCounter
    {
        public static double BudgetMs = 0.1;

        private const int StageCount = 6;
        private const int CheckEvery = 256;
        private const int MaxItemId = 12000;

        private static readonly int[] slotOf = new int[MaxItemId];
        private static readonly List<int> items = new List<int>();

        private static bool running;
        private static readonly List<int> factories = new List<int>();
        private static int fPos, stage, cursor;
        private static readonly Dictionary<int, double[]> counting = new Dictionary<int, double[]>();
        private static long budgetTicks, startStamp;
        private static int sinceCheck;

        // per pass: proliferator and mining factors (as the game works them out per factory)
        private static float incMul, accMul, stackOut;
        private static double miningScale;

        private static Dictionary<int, double[]> done = new Dictionary<int, double[]>();
        private static int[] doneSlotOf = new int[MaxItemId];

        public static bool Running => running;
        public static int Generation { get; private set; }

        public static void Reset()
        {
            running = false;
            counting.Clear();
            done = new Dictionary<int, double[]>();
            doneSlotOf = new int[MaxItemId];
            Generation = 0;
        }

        public static void Begin(GameData data, IEnumerable<int> wantItems, IEnumerable<int> wantFactories)
        {
            if (running)
            {
                return;
            }
            for (int i = 0; i < items.Count; i++)
            {
                slotOf[items[i]] = 0;
            }
            items.Clear();
            foreach (int id in wantItems)
            {
                if (id > 0 && id < MaxItemId && slotOf[id] == 0)
                {
                    items.Add(id);
                    slotOf[id] = items.Count;
                }
            }
            factories.Clear();
            var seen = new HashSet<int>();
            foreach (int f in wantFactories)
            {
                if (f >= 0 && seen.Add(f))
                {
                    factories.Add(f);
                }
            }
            if (items.Count == 0)
            {
                return;
            }
            ComputeFactors(data);
            counting.Clear();
            fPos = 0;
            stage = 0;
            cursor = 1;
            running = true;
        }

        /// <summary>Same as the top of ProductionExtraInfoCalculator.CalculateFactory.</summary>
        private static void ComputeFactors(GameData data)
        {
            GameHistoryData history = data.history;
            int[] incIds = LDB.items.Select(2313)?.prefabDesc.incItemId;
            int best = 0;
            if (incIds != null)
            {
                for (int i = 0; i < incIds.Length; i++)
                {
                    if (history.ItemUnlocked(incIds[i]))
                    {
                        ItemProto p = LDB.items.Select(incIds[i]);
                        if (p != null && p.Ability > best)
                        {
                            best = p.Ability;
                        }
                    }
                }
            }
            incMul = 1f + (float)Cargo.incTableMilli[best];
            accMul = 1f + (float)Cargo.accTableMilli[best];
            int stack = history.TechUnlocked(1607) ? 4 : 1;
            if (history.inserterStackOutput > stack)
            {
                stack = history.inserterStackOutput;
            }
            stackOut = stack;
            miningScale = history.miningSpeedScale;
        }

        public static bool Step(GameData data)
        {
            if (!running || data == null)
            {
                return false;
            }
            budgetTicks = (long)(BudgetMs * Stopwatch.Frequency / 1000.0);
            startStamp = Stopwatch.GetTimestamp();
            sinceCheck = 0;
            while (fPos < factories.Count)
            {
                int fi = factories[fPos];
                PlanetFactory f = fi < data.factoryCount ? data.factories[fi] : null;
                if (f == null)
                {
                    NextFactory();
                    continue;
                }
                if (!counting.TryGetValue(fi, out double[] acc))
                {
                    counting[fi] = acc = new double[items.Count];
                }
                bool finished;
                try
                {
                    finished = CountStage(data, f, acc);
                }
                catch
                {
                    finished = true; // pools changed under us (build/dismantle): skip the rest of this stage
                }
                if (finished)
                {
                    stage++;
                    cursor = 1;
                    if (stage >= StageCount)
                    {
                        NextFactory();
                    }
                }
                if (OutOfTime(true))
                {
                    return false;
                }
            }
            done = new Dictionary<int, double[]>(counting);
            doneSlotOf = (int[])slotOf.Clone();
            counting.Clear();
            running = false;
            Generation++;
            return true;
        }

        private static void NextFactory()
        {
            fPos++;
            stage = 0;
            cursor = 1;
        }

        private static bool OutOfTime(bool force = false)
        {
            if (!force && ++sinceCheck < CheckEvery)
            {
                return false;
            }
            sinceCheck = 0;
            return Stopwatch.GetTimestamp() - startStamp >= budgetTicks;
        }

        private static void Add(double[] acc, int itemId, double speed)
        {
            if (itemId > 0 && itemId < MaxItemId)
            {
                int s = slotOf[itemId];
                if (s > 0)
                {
                    acc[s - 1] += speed;
                }
            }
        }

        private static bool Watched(int itemId) => itemId > 0 && itemId < MaxItemId && slotOf[itemId] > 0;

        private static bool CountStage(GameData data, PlanetFactory f, double[] acc)
        {
            FactorySystem fs = f.factorySystem;
            PowerConsumerComponent[] consumers = f.powerSystem.consumerPool;
            switch (stage)
            {
                case 0: // assemblers
                {
                    AssemblerComponent[] pool = fs.assemblerPool;
                    for (; cursor < fs.assemblerCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref AssemblerComponent a = ref pool[cursor];
                        if (a.id != cursor || a.recipeId <= 0 || a.recipeExecuteData == null) continue;
                        if (consumers[a.pcId].networkId <= 0) continue;
                        RecipeExecuteData rd = a.recipeExecuteData;
                        int[] products = rd.products;
                        bool any = false;
                        for (int k = 0; k < products.Length; k++) any |= Watched(products[k]);
                        if (!any) continue;
                        bool productive = rd.productive && !a.forceAccMode;
                        float speed = 3600f * a.speed / rd.timeSpend;
                        if (a.incUsed) speed = productive ? speed * incMul : speed * accMul;
                        for (int k = 0; k < products.Length; k++) Add(acc, products[k], speed * rd.productCounts[k]);
                    }
                    return true;
                }
                case 1: // labs in matrix mode
                {
                    LabComponent[] pool = fs.labPool;
                    for (; cursor < fs.labCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref LabComponent l = ref pool[cursor];
                        if (l.id != cursor || !l.matrixMode || l.recipeExecuteData == null) continue;
                        if (consumers[l.pcId].networkId <= 0) continue;
                        RecipeExecuteData rd = l.recipeExecuteData;
                        int[] products = rd.products;
                        bool any = false;
                        for (int k = 0; k < products.Length; k++) any |= Watched(products[k]);
                        if (!any) continue;
                        bool productive = rd.productive && !l.forceAccMode;
                        float speed = 3600f * l.speed / rd.timeSpend;
                        if (l.incUsed) speed = productive ? speed * incMul : speed * accMul;
                        for (int k = 0; k < products.Length; k++) Add(acc, products[k], speed * rd.productCounts[k]);
                    }
                    return true;
                }
                case 2: // miners (veins, oil, water)
                {
                    MinerComponent[] pool = fs.minerPool;
                    VeinData[] veins = f.veinPool;
                    int water = f.planet.waterItemId;
                    for (; cursor < fs.minerCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref MinerComponent m = ref pool[cursor];
                        if (m.id != cursor || consumers[m.pcId].networkId <= 0) continue;
                        int item = 0;
                        double speed = 0;
                        switch (m.type)
                        {
                            case EMinerType.Vein:
                                item = m.veinCount > 0 ? veins[m.veins[m.currentVeinIndex]].productId : 0;
                                speed = 3600.0 / m.period * miningScale * m.speed * m.veinCount;
                                break;
                            case EMinerType.Oil:
                                item = veins[m.veins[0]].productId;
                                speed = 3600.0 / m.period * miningScale * m.speed * veins[m.veins[0]].amount * VeinData.oilSpeedMultiplier;
                                break;
                            case EMinerType.Water:
                                item = water;
                                speed = 3600.0 / m.period * miningScale * m.speed;
                                break;
                        }
                        if (Watched(item)) Add(acc, item, (float)speed);
                    }
                    return true;
                }
                case 3: // fractionators
                {
                    FractionatorComponent[] pool = fs.fractionatorPool;
                    for (; cursor < fs.fractionatorCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref FractionatorComponent fr = ref pool[cursor];
                        if (fr.id != cursor || consumers[fr.pcId].networkId <= 0 || !Watched(fr.productId)) continue;
                        Add(acc, fr.productId, 1800f * (fr.incUsed ? accMul : 1f) * fr.produceProb * stackOut);
                    }
                    return true;
                }
                case 4: // gamma receivers (photons)
                {
                    PowerGeneratorComponent[] pool = f.powerSystem.genPool;
                    for (; cursor < f.powerSystem.genCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref PowerGeneratorComponent g = ref pool[cursor];
                        if (g.id != cursor || g.networkId <= 0) continue;
                        if (g.fuelHeat > 0 && g.fuelId > 0 && g.productId <= 0) continue; // fuel burner: consumes only
                        if (g.gamma && g.productId > 0 && Watched(g.productId))
                        {
                            Add(acc, g.productId, 3600f * (float)g.capacityCurrentTick / (float)g.productHeat);
                        }
                    }
                    return true;
                }
                case 5: // orbital collectors
                {
                    PlanetTransport t = f.transport;
                    StationComponent[] pool = t.stationPool;
                    double gasHeat = f.planet.gasTotalHeat;
                    double work = t.collectorsWorkCost;
                    float factor = gasHeat - work <= 0.0 ? 1f : (float)((miningScale * gasHeat - work) / (gasHeat - work));
                    for (; cursor < t.stationCursor; cursor++)
                    {
                        StationComponent sc = pool[cursor];
                        if (sc == null || sc.id != cursor || !sc.isCollector || sc.collectionIds == null) continue;
                        for (int k = 0; k < sc.collectionIds.Length; k++)
                        {
                            if (Watched(sc.collectionIds[k])) Add(acc, sc.collectionIds[k], 3600f * sc.collectionPerTick[k] * factor);
                        }
                    }
                    return true;
                }
            }
            return true;
        }

        /// <summary>Max production per minute of an item on one planet (factory index), from the last finished pass.</summary>
        public static bool TryReadOne(int itemId, int factoryIndex, out double max)
        {
            max = 0;
            if (itemId <= 0 || itemId >= MaxItemId || doneSlotOf[itemId] <= 0 || !done.TryGetValue(factoryIndex, out double[] acc))
            {
                return false;
            }
            max = acc[doneSlotOf[itemId] - 1];
            return true;
        }

        /// <summary>Max production per minute of an item over these planets, from the last finished pass.</summary>
        public static bool TryRead(int itemId, List<int> factoryIndices, out double max)
        {
            max = 0;
            if (itemId <= 0 || itemId >= MaxItemId)
            {
                return false;
            }
            int s = doneSlotOf[itemId];
            if (s <= 0)
            {
                return false;
            }
            double total = 0;
            foreach (int fi in factoryIndices)
            {
                if (!done.TryGetValue(fi, out double[] acc))
                {
                    return false;
                }
                total += acc[s - 1];
            }
            max = total;
            return true;
        }
    }
}
