using System.Collections.Generic;

namespace RouteOptimizer
{
    /// <summary>Why a demand slot was dry, checked in this order for each dry sample.</summary>
    public enum DryCause
    {
        /// <summary>No supply station anywhere has shippable stock of the item.</summary>
        MakeMore,
        /// <summary>Stock + what is on the way fills the slot limit, and the limit can still be raised.</summary>
        RaiseMax,
        /// <summary>As RaiseMax, but the limit is already the station maximum: more is used per round trip than a full slot holds.</summary>
        TripTooLong,
        /// <summary>Nothing is on the way although suppliers have stock (range, warpers, energy, priority, pairing).</summary>
        NotDispatched,
        /// <summary>Shipments are on the way but this station has no idle ship left to fetch more.</summary>
        MoreShips,
        /// <summary>Shipments are on the way and more could be ordered, but deliveries still lag.</summary>
        DeliverySlow,
        /// <summary>Nothing is on the way, the station's Orbital Collector setting is off, and collectors have stock (Hydrogen, Deuterium).</summary>
        CollectorsOff,
    }

    public static class DryCauses
    {
        public const int Count = 7;

        public static string Label(DryCause c)
        {
            switch (c)
            {
                case DryCause.MakeMore: return L.T("make more", "需增产");
                case DryCause.RaiseMax: return L.T("raise the slot limit", "需提高上限");
                case DryCause.TripTooLong: return L.T("trips too long", "航程过长");
                case DryCause.NotDispatched: return L.T("nothing dispatched", "未派船");
                case DryCause.MoreShips: return L.T("no idle ships", "无空闲运输船");
                case DryCause.CollectorsOff: return L.T("orbital collectors off", "轨道采集器已关闭");
                default: return L.T("deliveries slow", "送货太慢");
            }
        }

        public static string Explain(DryCause c)
        {
            switch (c)
            {
                case DryCause.MakeMore: return L.T("No supply station has stock to ship: produce more.", "没有供应站有可发货的库存：需要增加产量。");
                case DryCause.RaiseMax: return L.T("The slot limit is full counting what is on the way, so the station can't order more. Raise the limit.", "计入在途货物后栏位上限已满，站点无法再订购。请提高上限。");
                case DryCause.TripTooLong: return L.T("The slot is at its maximum with all of it on the way: more is used during a round trip than a full slot holds. Get it from closer: routes to nearer supply, or local supply on the planet.", "栏位已是最大上限且全部在途：一次往返期间的消耗超过满栏位的容量。请从更近处获取：设置到更近供应的航线，或使用本星球的本地供应。");
                case DryCause.NotDispatched: return L.T("Nothing is on the way although suppliers have stock: check range, warpers, energy and route priority.", "供应方有库存但没有货物在途：请检查运输距离、翘曲器、能量和航线优先级。");
                case DryCause.MoreShips: return L.T("Shipments are coming but the station has no idle ship to fetch more.", "有货物在途，但站点没有空闲运输船去取更多。");
                case DryCause.CollectorsOff: return L.T("Nothing is on the way, and the ILS has Orbital Collector switched off, so it can't fetch from the gas giant collectors that have stock. If that is deliberate (to use locally made supply first), mark it below.", "没有货物在途，且该站关闭了轨道采集器选项，因此无法从有库存的气态巨星采集器取货。如果这是有意为之（优先使用本地生产的供应），请在下方标记。");
                default: return L.T("Shipments are coming and more could be ordered, but they arrive too slowly: supply stations may be busy or far away.", "有货物在途且还能订购更多，但到货太慢：供应站可能很忙或距离太远。");
            }
        }
    }

    /// <summary>One item's ILS shortage over the last window.</summary>
    public sealed class ItemShortage
    {
        public int ItemId;
        public string Name;
        public double DryPct;          // share of sampled demand-slot time spent dry
        public int DemandSlots;
        public int SlotsDry10;         // slots dry at least 10% of the time
        public DryCause MainCause;
        public double[] CausePct = new double[DryCauses.Count];
        public double ProducedPerMin = double.NaN, ConsumedPerMin = double.NaN;
        public double SupplyFillPct = double.NaN;
        public int SupplyStations, SupplyShippable;
    }

    public sealed class SourceShare
    {
        public int PlanetId;
        public double Ly, SharePct;
    }

    public sealed class SupplyOption
    {
        public int PlanetId;
        public double Ly, FillPct;
        public int Stations, Collectors;   // Stations includes orbital collectors
        public bool RouteSet;     // a planet or star route for this item already exists
        public bool Closer;       // closer than the current average supplier distance
    }

    public sealed class StationSlot
    {
        public int Gid, PlanetId, StationId, Slot, ItemId;
    }

    public sealed class LocalAdvice
    {
        public int Suppliers, Miners;
        public long Stock;
        public readonly List<StationSlot> NotLocalDemand = new List<StationSlot>();
        public int WithoutDrones;
        /// <summary>Starved ILS already set to local Demand: local supply is not keeping up for them.</summary>
        public int AlreadyLocal;
    }

    /// <summary>One starved planet and item: where it comes from and what to do.</summary>
    public sealed class PlanetAdvice
    {
        public int PlanetId, ItemId;
        public int StarvedSlots;
        public double DryPct;
        public DryCause MainCause;
        public double AvgLy = double.NaN;
        public readonly List<SourceShare> Sources = new List<SourceShare>();
        public readonly List<SupplyOption> Options = new List<SupplyOption>();
        public int NotPrioritize;
        public LocalAdvice Local; // null when the planet has no local supply of the item
        /// <summary>The starved ILS (station numbers as the game's station window shows them, #planet-id).</summary>
        public readonly List<StationSlot> StarvedStations = new List<StationSlot>();
        /// <summary>Starved ILS with Orbital Collector off (Hydrogen and Deuterium only).</summary>
        public readonly List<StationSlot> CollectorsOff = new List<StationSlot>();
    }

    public sealed class SupplierPlanet
    {
        public int PlanetId, Stations, Collectors;
        public double FillPct, AllShipsOutPct, ShareOfStarvedPct;
        public bool Saturated;
    }

    /// <summary>Are the supplier planets' ILS the limit for this item?</summary>
    public sealed class SupplierAdvice
    {
        public int ItemId;
        public readonly List<SupplierPlanet> Planets = new List<SupplierPlanet>();
        public bool MostlyTripTooLong;
    }

    /// <summary>One supplier planet for one item: what it can make, makes, uses itself and ships out.</summary>
    public enum SupplyLimit
    {
        Unknown,
        /// <summary>It can make more than its ILS can carry: more ILS would let it ship more.</summary>
        Ils,
        /// <summary>Its ILS can already carry everything it can make: more ILS won't help.</summary>
        Throughput,
    }

    public sealed class SupplyRow
    {
        public int PlanetId, ItemId, SupplyIls;
        /// <summary>Orbital collectors supplying it (gas giants), not counted in SupplyIls: no vessels of their own.</summary>
        public int Collectors;
        public double FillPct, AllShipsOutPct;
        /// <summary>Share of time with idle ships but too little energy for a ~10 LY warp trip.</summary>
        public double ChargingPct;
        public double CapacityPerMin = double.NaN;   // the game's max production (after a recount), NaN until counted
        public double ProducedPerMin = double.NaN, UsedPerMin = double.NaN, ShippedPerMin = double.NaN;
        public double PerIlsPerMin = double.NaN;     // shipped per supply ILS
        /// <summary>Can make - uses: what the planet could send away.</summary>
        public double ExportPerMin = double.NaN;
        /// <summary>
        /// Estimated most its supply ILS can move at the current distances: its own vessels not busy with other items,
        /// full loads, the trip-time model; plus what consumers' vessels fetch now. NaN until measured.
        /// </summary>
        public double CarryPerMin = double.NaN;
        public double CarryPerIlsPerMin = double.NaN;
        public double AvgLy = double.NaN;
        public SupplyLimit Limit;
        /// <summary>Shipped now as a share of the lower of export and carry (0..1+).</summary>
        public double LoadShare = double.NaN;
        public int SuggestedExtraIls;
        public string Verdict = "";
    }

    /// <summary>
    /// A planet that gets an item from farther away than it needs to (whether or not it is short):
    /// a nearer supplier with stock and spare ships exists and has no route yet.
    /// </summary>
    public sealed class RouteSuggestion
    {
        public int ConsumerPlanet, ItemId;
        public double CurrentLy;                                   // average distance of what is shipped now
        public readonly List<SourceShare> Sources = new List<SourceShare>();
        public int Candidate;                                      // the nearer supplier planet
        public double CandidateLy, CandidateFillPct, CandidateBusyPct;
        public int CandidateStations, CandidateCollectors;
        public bool CandidateSameStar, CurrentMostlyOtherStars;
        /// <summary>Enabled planet routes from the consumer for this item to suppliers farther than the candidate.</summary>
        public readonly List<int> FartherRoutes = new List<int>();
        public double ShipsInFlight;                               // average ships on the way for this planet and item
        public double ShipsFreed;                                  // estimated, if all of it came from the candidate
        public double WarpersPerHour;                              // estimated warpers saved (candidate in the same system)
        public int HeldWindows;                                    // consecutive windows this suggestion has held
        public bool Ready;                                         // held long enough to show
    }

    /// <summary>An enabled route whose supplier side no longer supplies the item, or has stayed empty.</summary>
    public sealed class StaleRoute
    {
        public int AstroA, AstroB, ItemId;
        public string Reason;
        public bool Ours;
        public int HeldWindows;
        public bool Ready;
    }

    /// <summary>Everything measured over one window (one game minute by default).</summary>
    public sealed class IlsReport
    {
        public long Tick;
        public int Samples;
        /// <summary>New ILS demand slots still in their grace time (not counted in shortages yet).</summary>
        public int NewSlotsWaiting;
        /// <summary>Per (planet, item): ILS left out because they are marked "collectors off on purpose".</summary>
        public readonly Dictionary<(int planet, int item), int> HiddenCollectorsOff = new Dictionary<(int, int), int>();
        public readonly List<ItemShortage> Shortages = new List<ItemShortage>(); // only items with dry >= 1%, worst first
        public readonly List<PlanetAdvice> Planets = new List<PlanetAdvice>();   // worst first
        public readonly Dictionary<int, SupplierAdvice> Suppliers = new Dictionary<int, SupplierAdvice>();
        /// <summary>Per item: every planet with remote supply of it (most shipped first).</summary>
        public readonly Dictionary<int, List<SupplyRow>> Supply = new Dictionary<int, List<SupplyRow>>();
        /// <summary>Route review: shorter routes available (ready and still being watched), most ships freed first.</summary>
        public readonly List<RouteSuggestion> RouteSuggestions = new List<RouteSuggestion>();
        public readonly List<StaleRoute> StaleRoutes = new List<StaleRoute>();
    }
}
