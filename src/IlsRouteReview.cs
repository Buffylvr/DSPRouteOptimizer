using System;
using System.Collections.Generic;
using System.Linq;

namespace RouteOptimizer
{
    /// <summary>
    /// Route review: planets that get an item from farther away than they need to, whether or not they are short.
    /// New supply planets, new ILS, or a mined-out supplier can leave existing routes pointing at a far supplier while
    /// a nearer one with stock and spare ships now exists. Shorter trips mean fewer ships tied up, fewer warpers and
    /// less energy for the same deliveries.
    ///
    /// A suggestion needs, for one consumer planet and item, with real traffic (ships on the way):
    ///  - a supplier planet without a route yet that is at least MinGainLy and MinGainShare closer than the
    ///    average distance shipped from now (or in the same star system when the current supply mostly isn't);
    ///  - stock there (50%+ full or shippable) and headroom: its ships out or charging less than half the time,
    ///    so moving more load onto it won't starve the planets it already serves;
    ///  - holding for HoldWindows windows in a row (15 game minutes by default), so one odd minute doesn't count;
    ///  - not dismissed by the player, and not for a planet, star system or item the player said never to suggest for.
    /// It also lists enabled routes whose supplier side no longer supplies the item, or stayed empty.
    /// </summary>
    public static partial class IlsCensus
    {
        public static int RouteReviewHoldWindows = 15;
        private const double MinGainLy = 2.0, MinGainShare = 0.25, MinShipsInFlight = 0.5;
        private const double CandidateMaxBusy = 0.5, CandidateMinFill = 0.5;

        // consumer planet, item, candidate -> consecutive windows the suggestion has held
        private static readonly Dictionary<(int, int, int), int> routeHeld = new Dictionary<(int, int, int), int>();
        // route (a, b, item) -> consecutive windows it has looked stale
        private static readonly Dictionary<(int, int, int), int> staleHeld = new Dictionary<(int, int, int), int>();

        /// <summary>Scale estimates to the current Logistics Carrier Engine speeds (config RouteReview.UseCurrentVesselSpeed).</summary>
        public static bool UseCurrentVesselSpeed = true;

        // The fit: PerfLogger's measured ILS round trips on 2026-12-02 while Logistics Carrier Engine went from level 84
        // (vessel 25,500 m/s, warp 5,100,000 m/s) to level 97 (29,100 / 5,820,000), ~5.8 million trips. At level 84 a
        // round trip is 26.5 s + 1.1 s per LY. Of that, about 22 s did not change with engine level at any distance
        // (docking, take-off, landing, slowing down and speeding up near planets); the other 4.5 s plus all of the
        // per-LY time shrank in proportion to speed. Level 84 to 97 (+14%) made trips 2% shorter under 1 LY, 5% at
        // 10-15 LY and 6% at 15+ LY.
        public const double RefSailSpeed = 25_500, RefWarpSpeed = 5_100_000;
        private const double FixedS = 22.0, RefScaledS = 4.5, RefPerLyS = 1.1;

        /// <summary>Round-trip seconds at the current speeds (or the level-84 reference when the option is off).</summary>
        public static double RoundTripSeconds(double ly)
        {
            double sail = RefSailSpeed, warp = RefWarpSpeed;
            if (UseCurrentVesselSpeed)
            {
                try
                {
                    GameHistoryData h = GameMain.history;
                    if (h != null && h.logisticShipSailSpeedModified > 0 && h.logisticShipWarpSpeedModified > 0)
                    {
                        sail = h.logisticShipSailSpeedModified;
                        warp = h.logisticShipWarpSpeedModified;
                    }
                }
                catch
                {
                }
            }
            return RoundTripSeconds(ly, sail, warp);
        }

        /// <summary>
        /// Round-trip seconds for a route of this length at these vessel and warp speeds: a fixed 22 s, plus 4.5 s
        /// scaled by vessel speed, plus 1.1 s per LY scaled by warp speed (measured, see above). Only used to
        /// compare two distances.
        /// </summary>
        public static double RoundTripSeconds(double ly, double sailSpeed, double warpSpeed)
        {
            ly = Math.Max(0, ly);
            if (!(sailSpeed > 0) || !(warpSpeed > 0))
            {
                sailSpeed = RefSailSpeed;
                warpSpeed = RefWarpSpeed;
            }
            return FixedS + RefScaledS * RefSailSpeed / sailSpeed + RefPerLyS * ly * RefWarpSpeed / warpSpeed;
        }

        private static bool SameStar(int planetA, int planetB) => planetA / 100 == planetB / 100;

        private static void BuildRouteReview(IlsReport report, GalaxyData galaxy, GalacticTransport gt)
        {
            if (samples <= 0)
            {
                return;
            }
            // What each consumer planet's demand slots get, and from where (ship samples).
            var traffic = new Dictionary<(int planet, int item), Dictionary<int, int>>();
            foreach (SlotStat s in slots.Values)
            {
                if (s.Sources == null) continue;
                if (!traffic.TryGetValue((s.PlanetId, s.ItemId), out var src))
                {
                    src = new Dictionary<int, int>();
                    traffic[(s.PlanetId, s.ItemId)] = src;
                }
                foreach (var kv in s.Sources)
                {
                    src.TryGetValue(kv.Key, out int c);
                    src[kv.Key] = c + kv.Value;
                }
            }
            var items = new HashSet<int>(traffic.Keys.Select(k => k.item));
            var supplyPlanets = ReadSupplyPlanets(gt, items);
            var routesByPlanet = EnabledPlanetRoutes(gt);
            var seen = new HashSet<(int, int, int)>();

            foreach (var kv in traffic)
            {
                int consumer = kv.Key.planet, item = kv.Key.item;
                int total = kv.Value.Values.Sum();
                double inFlight = (double)total / samples;
                if (inFlight < MinShipsInFlight || IlsActions.NeverSuggest(consumer, item) || !supplyPlanets.TryGetValue(item, out var planets))
                {
                    continue;
                }
                double avgLy = kv.Value.Sum(s => s.Value * Ly(galaxy, consumer, s.Key)) / total;
                double otherStarShare = (double)kv.Value.Where(s => !SameStar(consumer, s.Key)).Sum(s => s.Value) / total;

                // the nearest supplier with stock and headroom that has no route yet
                SupplyPlanet best = null;
                double bestLy = double.MaxValue;
                foreach (SupplyPlanet p in planets.Values)
                {
                    if (p.PlanetId == consumer || IlsActions.Dismissed.Contains(IlsActions.DismissKey(consumer, item, p.PlanetId)))
                    {
                        continue;
                    }
                    double ly = Ly(galaxy, consumer, p.PlanetId);
                    if (double.IsNaN(ly) || ly >= bestLy)
                    {
                        continue;
                    }
                    bool muchCloser = ly <= avgLy - MinGainLy && ly <= avgLy * (1 - MinGainShare);
                    bool intoSystem = SameStar(consumer, p.PlanetId) && otherStarShare >= 0.5;
                    if (!muchCloser && !intoSystem)
                    {
                        continue;
                    }
                    bool stocked = p.Shippable > 0 || (p.Max > 0 && (double)p.Count / p.Max >= CandidateMinFill);
                    if (!stocked || !HasHeadroom(p.PlanetId, item) || IlsActions.RouteExists(gt, consumer, p.PlanetId, item))
                    {
                        continue;
                    }
                    best = p;
                    bestLy = ly;
                }
                if (best == null)
                {
                    continue;
                }

                var key = (consumer, item, 0); // held per planet and item, even if the best candidate changes
                seen.Add(key);
                routeHeld.TryGetValue(key, out int held);
                held++;
                routeHeld[key] = held;

                double oldTrip = RoundTripSeconds(avgLy), newTrip = RoundTripSeconds(bestLy);
                double tripsPerHour = inFlight / oldTrip * 3600;
                suppliers.TryGetValue(((long)best.PlanetId << 20) | (uint)item, out SupplierStat bs);
                var sug = new RouteSuggestion
                {
                    ConsumerPlanet = consumer,
                    ItemId = item,
                    CurrentLy = avgLy,
                    Candidate = best.PlanetId,
                    CandidateLy = bestLy,
                    CandidateStations = best.Stations,
                    CandidateCollectors = best.Collectors,
                    CandidateFillPct = best.Max == 0 ? 0 : 100.0 * best.Count / best.Max,
                    CandidateBusyPct = bs == null || bs.ShipStationSamples == 0 ? 0 : 100.0 * (bs.AllShipsOut + bs.Charging) / bs.ShipStationSamples,
                    CandidateSameStar = SameStar(consumer, best.PlanetId),
                    CurrentMostlyOtherStars = otherStarShare >= 0.5,
                    ShipsInFlight = inFlight,
                    ShipsFreed = inFlight * (1 - newTrip / oldTrip),
                    WarpersPerHour = SameStar(consumer, best.PlanetId) ? tripsPerHour * otherStarShare : 0,
                    HeldWindows = held,
                    Ready = held >= RouteReviewHoldWindows,
                };
                foreach (var s in kv.Value.OrderByDescending(s => s.Value).Take(4))
                {
                    sug.Sources.Add(new SourceShare { PlanetId = s.Key, Ly = Ly(galaxy, consumer, s.Key), SharePct = 100.0 * s.Value / total });
                }
                if (routesByPlanet.TryGetValue((consumer, item), out var routed))
                {
                    sug.FartherRoutes.AddRange(routed.Where(p => Ly(galaxy, consumer, p) > bestLy + 0.01));
                }
                report.RouteSuggestions.Add(sug);
            }
            // a suggestion that didn't hold this window starts over
            foreach (var k in routeHeld.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                routeHeld.Remove(k);
            }
            report.RouteSuggestions.Sort((a, b) => b.ShipsFreed.CompareTo(a.ShipsFreed));

            BuildStaleRoutes(report, gt);
        }

        /// <summary>Its ships are out or waiting to charge less than half the time (over this window).</summary>
        private static bool HasHeadroom(int planet, int item)
        {
            if (!suppliers.TryGetValue(((long)planet << 20) | (uint)item, out SupplierStat s) || s.StationSamples == 0)
            {
                return false;
            }
            return s.ShipStationSamples == 0 || (double)(s.AllShipsOut + s.Charging) / s.ShipStationSamples < CandidateMaxBusy;
        }

        /// <summary>Enabled planet-to-planet routes, per (planet, item) -> other planets.</summary>
        private static Dictionary<(int, int), List<int>> EnabledPlanetRoutes(GalacticTransport gt)
        {
            var result = new Dictionary<(int, int), List<int>>();
            if (gt.astro2astroRoutes == null)
            {
                return result;
            }
            foreach (var kv in gt.astro2astroRoutes)
            {
                if (kv.Value == null || !kv.Value.enable) continue;
                int a = (int)(kv.Key & 0x3FFFFF), b = (int)((kv.Key >> 22) & 0x3FFFFF), item = (int)(kv.Key >> 44);
                if (a % 100 == 0 || b % 100 == 0) continue; // star routes
                Add(result, (a, item), b);
                Add(result, (b, item), a);
            }
            return result;

            void Add(Dictionary<(int, int), List<int>> d, (int, int) k, int v)
            {
                if (!d.TryGetValue(k, out var list))
                {
                    list = new List<int>();
                    d[k] = list;
                }
                list.Add(v);
            }
        }

        /// <summary>Enabled planet routes where neither side supplies the item any more, or the supply side stayed empty.</summary>
        private static void BuildStaleRoutes(IlsReport report, GalacticTransport gt)
        {
            if (gt.astro2astroRoutes == null)
            {
                return;
            }
            // remote supply / demand of each item per planet (stellar stations)
            var supplies = new HashSet<(int, int)>();
            var demands = new HashSet<(int, int)>();
            StationComponent[] pool = gt.stationPool;
            for (int gid = 1; gid < gt.stationCursor && gid < pool.Length; gid++)
            {
                StationComponent sc = pool[gid];
                if (sc == null || sc.gid != gid || !sc.isStellar || sc.storage == null) continue; // orbital collectors supply too
                foreach (StationStore st in sc.storage)
                {
                    if (st.itemId <= 0) continue;
                    if (st.remoteLogic == ELogisticStorage.Supply) supplies.Add((sc.planetId, st.itemId));
                    else if (st.remoteLogic == ELogisticStorage.Demand) demands.Add((sc.planetId, st.itemId));
                }
            }
            var stillStale = new HashSet<(int, int, int)>();
            foreach (var kv in gt.astro2astroRoutes)
            {
                if (kv.Value == null || !kv.Value.enable) continue;
                int a = (int)(kv.Key & 0x3FFFFF), b = (int)((kv.Key >> 22) & 0x3FFFFF), item = (int)(kv.Key >> 44);
                if (a % 100 == 0 || b % 100 == 0 || item <= 0) continue;
                if (IlsActions.NeverSuggest(a, item) || IlsActions.NeverSuggest(b, item)) continue;
                bool supA = supplies.Contains((a, item)), supB = supplies.Contains((b, item));
                bool demA = demands.Contains((a, item)), demB = demands.Contains((b, item));
                string reason = null;
                if (!supA && !supB)
                {
                    reason = L.T("neither planet supplies it any more", "两个星球都不再供应该物品");
                }
                else if (!demA && !demB)
                {
                    reason = L.T("neither planet asks for it any more", "两个星球都不再需求该物品");
                }
                else
                {
                    // the supplying side(s) stayed empty for the whole window
                    bool Empty(int p) => suppliers.TryGetValue(((long)p << 20) | (uint)item, out SupplierStat s) && s.StationSamples > 0 && s.FillSum / s.StationSamples < 0.02;
                    bool aEmpty = !supA || Empty(a), bEmpty = !supB || Empty(b);
                    if (aEmpty && bEmpty)
                    {
                        reason = L.T("its supply stayed empty all window (mined out?)", "其供应整个周期都是空的（已采空？）");
                    }
                }
                if (reason != null)
                {
                    var key = (a, b, item);
                    stillStale.Add(key);
                    staleHeld.TryGetValue(key, out int held);
                    staleHeld[key] = ++held;
                    report.StaleRoutes.Add(new StaleRoute
                    {
                        AstroA = a, AstroB = b, ItemId = item, Reason = reason, Ours = IlsActions.IsOurComment(kv.Value.comment),
                        HeldWindows = held, Ready = held >= RouteReviewHoldWindows,
                    });
                }
            }
            foreach (var k in staleHeld.Keys.Where(k => !stillStale.Contains(k)).ToList())
            {
                staleHeld.Remove(k);
            }
        }
    }
}
