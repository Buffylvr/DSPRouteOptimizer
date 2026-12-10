using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RouteOptimizer
{
    /// <summary>
    /// Changes the ILS advisor can make for the player, always through the game's own functions so the result is
    /// exactly what the route screen and station window would make:
    ///  - planet-to-planet routes for an item (GalacticTransport.AddAstro2AstroRoute), tagged with a comment so
    ///    "Remove routes added by Route Optimizer" only ever removes ours;
    ///  - setting a starved ILS slot to local Demand (PlanetTransport.SetStationStorage), keeping item, limit and
    ///    remote setting. Only the starved stations are touched, never the supply/hub stations.
    /// Requests are queued from the UI and run from Plugin.Update on the main thread, outside drawing.
    /// </summary>
    public static class IlsActions
    {
        public const string RouteComment = "Added by Route Optimizer";
        /// <summary>Routes made by the ILS advisor while it was part of Dashboard Alarms (1.1.0 test builds) count as ours too.</summary>
        public const string LegacyRouteComment = "Added by Dashboard Alarms";

        public static bool IsOurComment(string c) => c == RouteComment || c == LegacyRouteComment;

        private static readonly Queue<Action> pending = new Queue<Action>();

        /// <summary>Local-demand changes made by the mod (saved), so they can be undone.</summary>
        public static readonly List<LocalChange> LocalChanges = new List<LocalChange>();

        public sealed class LocalChange
        {
            public int PlanetId, StationId, Gid, Slot, ItemId;
            public ELogisticStorage PreviousLocal;
        }

        /// <summary>Routes the mod disabled (Replace, or a stale route), saved so they can be switched back on.</summary>
        public static readonly List<(int a, int b, int item)> DisabledRoutes = new List<(int, int, int)>();

        /// <summary>Route review suggestions the player dismissed: (consumer planet, item, supplier planet), saved.</summary>
        public static readonly HashSet<long> Dismissed = new HashSet<long>();

        /// <summary>Route review: never suggest anything for these consumer planets, star systems (star id) or items. Saved.</summary>
        public static readonly HashSet<int> NeverPlanets = new HashSet<int>();
        public static readonly HashSet<int> NeverStars = new HashSet<int>();
        public static readonly HashSet<int> NeverItems = new HashSet<int>();

        /// <summary>The player asked for no route review suggestions for this planet, its star system or this item.</summary>
        public static bool NeverSuggest(int planet, int item) =>
            NeverItems.Contains(item) || NeverPlanets.Contains(planet) || NeverStars.Contains(planet / 100);

        public static int NeverCount => NeverPlanets.Count + NeverStars.Count + NeverItems.Count;

        /// <summary>Planets the player marked as having no room to land more ILS: never suggested more supply ILS. Saved.</summary>
        public static readonly HashSet<int> NoRoomPlanets = new HashSet<int>();
        /// <summary>Items the player wants no more supply ILS suggested for, on any planet.</summary>
        public static readonly HashSet<int> NoIlsItems = new HashSet<int>();

        /// <summary>Items an ILS may deliberately not fetch from orbital collectors: also made locally (Hydrogen, Deuterium).</summary>
        public static readonly HashSet<int> CollectorsOffItems = new HashSet<int> { 1120, 1121 };
        /// <summary>ILS (planet, station number on the planet, item) marked "Orbital Collector off on purpose".</summary>
        public static readonly HashSet<(int planet, int station, int item)> CollectorsOffIls = new HashSet<(int, int, int)>();
        /// <summary>(planet, item): every ILS there with Orbital Collector off is off on purpose.</summary>
        public static readonly HashSet<(int planet, int item)> CollectorsOffPlanets = new HashSet<(int, int)>();

        /// <summary>
        /// The ILS's Orbital Collector setting is off on purpose for this item. Only asked while the setting is off,
        /// so a mark stops counting the moment collectors are switched back on.
        /// </summary>
        public static bool CollectorsOffOnPurpose(int planet, int station, int item) =>
            CollectorsOffPlanets.Contains((planet, item)) || CollectorsOffIls.Contains((planet, station, item));

        public static long DismissKey(int consumer, int item, int supplier) => ((long)consumer << 40) | ((long)supplier << 16) | (uint)(item & 0xFFFF);

        /// <summary>A save without our data (new game, or one saved before this version): nothing to undo or dismiss.</summary>
        public static void ClearSaved()
        {
            LocalChanges.Clear();
            DisabledRoutes.Clear();
            Dismissed.Clear();
            NoRoomPlanets.Clear();
            NoIlsItems.Clear();
            CollectorsOffIls.Clear();
            CollectorsOffPlanets.Clear();
            NeverPlanets.Clear();
            NeverStars.Clear();
            NeverItems.Clear();
        }

        public static void Queue(Action a) => pending.Enqueue(a);

        /// <summary>
        /// Route review "Replace": a route to the nearer supplier, and the consumer's enabled routes for this item to
        /// farther suppliers switched off (not deleted), so the game stops sharing trips with them. Returns routes disabled.
        /// </summary>
        public static int ReplaceRoutes(int consumer, int nearer, int item, IEnumerable<int> farther)
        {
            AddRoutes(consumer, new[] { nearer }, item);
            return DisableRoutes(farther.Select(f => (consumer, f, item)));
        }

        public static int DisableRoutes(IEnumerable<(int a, int b, int item)> routes)
        {
            GalacticTransport gt = GameMain.data?.galacticTransport;
            if (gt == null)
            {
                return 0;
            }
            int n = 0;
            foreach (var r in routes)
            {
                if (!gt.IsAstro2AstroRouteEnable(r.a, r.b, r.item))
                {
                    continue;
                }
                gt.SetAstro2AstroRouteEnable(r.a, r.b, r.item, false);
                DisabledRoutes.Add(r);
                n++;
                Plugin.Log?.LogInfo($"Disabled {IlsCensus.ItemName(r.item)} route {IlsCensus.PlanetName(r.a)} <-> {IlsCensus.PlanetName(r.b)}");
            }
            if (n > 0)
            {
                Tip(L.T($"Route Optimizer: {n} route{(n == 1 ? "" : "s")} switched off (not deleted)", $"Route Optimizer：已关闭 {n} 条航线（未删除）"));
            }
            return n;
        }

        /// <summary>Switches back on every route the mod switched off (if it still exists).</summary>
        public static int ReenableRoutes()
        {
            GalacticTransport gt = GameMain.data?.galacticTransport;
            int n = 0;
            foreach (var r in DisabledRoutes)
            {
                if (gt != null && gt.IsAstro2AstroRouteExist(r.a, r.b, r.item) && !gt.IsAstro2AstroRouteEnable(r.a, r.b, r.item))
                {
                    gt.SetAstro2AstroRouteEnable(r.a, r.b, r.item, true);
                    n++;
                }
            }
            DisabledRoutes.Clear();
            if (n > 0)
            {
                Tip(L.T($"Route Optimizer: {n} route{(n == 1 ? "" : "s")} switched back on", $"Route Optimizer：已重新开启 {n} 条航线"));
            }
            return n;
        }

        public static void RunPending()
        {
            while (pending.Count > 0)
            {
                Action a = pending.Dequeue();
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogError("ILS action failed: " + e);
                    Tip(L.T("Route Optimizer: the change failed, see the BepInEx log", "Route Optimizer：更改失败，请查看 BepInEx 日志"));
                }
            }
        }

        public static bool RouteExists(GalacticTransport gt, int planetA, int planetB, int item)
        {
            return gt.IsAstro2AstroRouteEnable(planetA, planetB, item)
                   || gt.IsAstro2AstroRouteEnable(planetA / 100 * 100, planetB / 100 * 100, item);
        }

        /// <summary>Creates item routes between the consumer planet and each supplier planet. Returns how many were new.</summary>
        public static int AddRoutes(int consumerPlanet, IEnumerable<int> supplierPlanets, int item)
        {
            GalacticTransport gt = GameMain.data?.galacticTransport;
            if (gt == null)
            {
                return 0;
            }
            int added = 0;
            foreach (int p in supplierPlanets)
            {
                if (p == consumerPlanet || gt.IsAstro2AstroRouteExist(consumerPlanet, p, item))
                {
                    if (!gt.IsAstro2AstroRouteEnable(consumerPlanet, p, item) && gt.IsAstro2AstroRouteExist(consumerPlanet, p, item))
                    {
                        gt.SetAstro2AstroRouteEnable(consumerPlanet, p, item, true); // the player's own disabled route: just enable it
                        added++;
                    }
                    continue;
                }
                gt.AddAstro2AstroRoute(consumerPlanet, p, item);
                gt.SetAstro2AstroRouteComment(consumerPlanet, p, item, RouteComment);
                added++;
                Plugin.Log?.LogInfo($"Added {IlsCensus.ItemName(item)} route {IlsCensus.PlanetName(consumerPlanet)} <-> {IlsCensus.PlanetName(p)}");
            }
            if (added > 0)
            {
                IlsAlarm.FixApplied(item);
                Tip(L.T($"Route Optimizer: {added} {IlsCensus.ItemName(item)} route{(added == 1 ? "" : "s")} set up for {IlsCensus.PlanetName(consumerPlanet)}", $"Route Optimizer：已为 {IlsCensus.PlanetName(consumerPlanet)} 设置 {added} 条 {IlsCensus.ItemName(item)} 航线"));
            }
            return added;
        }

        /// <summary>The routes this mod created (by their comment).</summary>
        public static List<(int a, int b, int item)> OurRoutes()
        {
            var result = new List<(int, int, int)>();
            GalacticTransport gt = GameMain.data?.galacticTransport;
            if (gt?.astro2astroRoutes == null)
            {
                return result;
            }
            foreach (var kv in gt.astro2astroRoutes)
            {
                if (kv.Value != null && IsOurComment(kv.Value.comment))
                {
                    long key = kv.Key;
                    result.Add(((int)(key & 0x3FFFFF), (int)((key >> 22) & 0x3FFFFF), (int)(key >> 44)));
                }
            }
            return result;
        }

        public static int RemoveOurRoutes()
        {
            GalacticTransport gt = GameMain.data?.galacticTransport;
            var ours = OurRoutes();
            foreach (var r in ours)
            {
                gt.RemoveAstro2AstroRoute(r.a, r.b, r.item);
            }
            if (ours.Count > 0)
            {
                Tip(L.T($"Route Optimizer: removed {ours.Count} route{(ours.Count == 1 ? "" : "s")} it had added", $"Route Optimizer：已移除其添加的 {ours.Count} 条航线"));
            }
            return ours.Count;
        }

        /// <summary>Sets each starved slot to local Demand (item, limit and remote setting unchanged).</summary>
        public static int SetLocalDemand(IEnumerable<StationSlot> slots)
        {
            int changed = 0;
            foreach (StationSlot s in slots)
            {
                PlanetTransport transport = GameMain.galaxy?.PlanetById(s.PlanetId)?.factory?.transport;
                StationComponent sc = transport?.GetStationComponent(s.StationId);
                if (sc == null || sc.gid != s.Gid || sc.storage == null || s.Slot >= sc.storage.Length)
                {
                    continue;
                }
                StationStore st = sc.storage[s.Slot];
                if (st.itemId != s.ItemId || st.localLogic == ELogisticStorage.Demand)
                {
                    continue;
                }
                LocalChanges.Add(new LocalChange { PlanetId = s.PlanetId, StationId = s.StationId, Gid = s.Gid, Slot = s.Slot, ItemId = s.ItemId, PreviousLocal = st.localLogic });
                // player = null: the item does not change, so nothing is returned to the inventory.
                transport.SetStationStorage(s.StationId, s.Slot, st.itemId, st.max, ELogisticStorage.Demand, st.remoteLogic, null);
                changed++;
            }
            foreach (int item in slots.Select(s => s.ItemId).Distinct())
            {
                if (changed > 0) IlsAlarm.FixApplied(item);
            }
            if (changed > 0)
            {
                Tip(L.T($"Route Optimizer: {changed} ILS set to receive locally", $"Route Optimizer：{changed} 个站已设为本地接收"));
            }
            return changed;
        }

        /// <summary>Puts back every local setting the mod changed (if the slot still holds the same item and is still local Demand).</summary>
        public static int UndoLocalDemand()
        {
            int undone = 0;
            foreach (LocalChange c in LocalChanges)
            {
                PlanetTransport transport = GameMain.galaxy?.PlanetById(c.PlanetId)?.factory?.transport;
                StationComponent sc = transport?.GetStationComponent(c.StationId);
                if (sc == null || sc.gid != c.Gid || sc.storage == null || c.Slot >= sc.storage.Length)
                {
                    continue;
                }
                StationStore st = sc.storage[c.Slot];
                if (st.itemId != c.ItemId || st.localLogic != ELogisticStorage.Demand)
                {
                    continue;
                }
                transport.SetStationStorage(c.StationId, c.Slot, st.itemId, st.max, c.PreviousLocal, st.remoteLogic, null);
                undone++;
            }
            LocalChanges.Clear();
            if (undone > 0)
            {
                Tip(L.T($"Route Optimizer: {undone} ILS set back to their previous local setting", $"Route Optimizer：{undone} 个站已恢复为之前的本地设置"));
            }
            return undone;
        }

        private static void Tip(string text)
        {
            // With our window open the game's tip would appear under it (at the mouse, which is on our button) and
            // never be seen; the window shows the result itself (IlsWindow.ShowResult).
            if (IlsWindow.Open) return;
            try { UIRealtimeTip.Popup(text, false); } catch { }
        }

        // ---------------------------------------------------------------- save

        public static void Write(BinaryWriter w)
        {
            w.Write(6);
            w.Write(LocalChanges.Count);
            foreach (LocalChange c in LocalChanges)
            {
                w.Write(c.PlanetId);
                w.Write(c.StationId);
                w.Write(c.Gid);
                w.Write(c.Slot);
                w.Write(c.ItemId);
                w.Write((int)c.PreviousLocal);
            }
            // version 2
            w.Write(DisabledRoutes.Count);
            foreach (var r in DisabledRoutes)
            {
                w.Write(r.a);
                w.Write(r.b);
                w.Write(r.item);
            }
            w.Write(Dismissed.Count);
            foreach (long k in Dismissed)
            {
                w.Write(k);
            }
            // version 3
            w.Write(NoRoomPlanets.Count);
            foreach (int p in NoRoomPlanets)
            {
                w.Write(p);
            }
            // version 4
            w.Write(CollectorsOffIls.Count);
            foreach (var c in CollectorsOffIls)
            {
                w.Write(c.planet);
                w.Write(c.station);
                w.Write(c.item);
            }
            w.Write(CollectorsOffPlanets.Count);
            foreach (var c in CollectorsOffPlanets)
            {
                w.Write(c.planet);
                w.Write(c.item);
            }
            // version 5
            w.Write(NoIlsItems.Count);
            foreach (int i in NoIlsItems)
            {
                w.Write(i);
            }
            // version 6
            foreach (HashSet<int> set in new[] { NeverPlanets, NeverStars, NeverItems })
            {
                w.Write(set.Count);
                foreach (int i in set)
                {
                    w.Write(i);
                }
            }
        }

        public static void Read(BinaryReader r)
        {
            LocalChanges.Clear();
            DisabledRoutes.Clear();
            Dismissed.Clear();
            NoRoomPlanets.Clear();
            NoIlsItems.Clear();
            CollectorsOffIls.Clear();
            CollectorsOffPlanets.Clear();
            NeverPlanets.Clear();
            NeverStars.Clear();
            NeverItems.Clear();
            int version = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                LocalChanges.Add(new LocalChange
                {
                    PlanetId = r.ReadInt32(),
                    StationId = r.ReadInt32(),
                    Gid = r.ReadInt32(),
                    Slot = r.ReadInt32(),
                    ItemId = r.ReadInt32(),
                    PreviousLocal = (ELogisticStorage)r.ReadInt32(),
                });
            }
            if (version >= 2)
            {
                int d = r.ReadInt32();
                for (int i = 0; i < d; i++)
                {
                    DisabledRoutes.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                }
                int k = r.ReadInt32();
                for (int i = 0; i < k; i++)
                {
                    Dismissed.Add(r.ReadInt64());
                }
            }
            if (version >= 3)
            {
                int p = r.ReadInt32();
                for (int i = 0; i < p; i++)
                {
                    NoRoomPlanets.Add(r.ReadInt32());
                }
            }
            if (version >= 4)
            {
                int c = r.ReadInt32();
                for (int i = 0; i < c; i++)
                {
                    CollectorsOffIls.Add((r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                }
                c = r.ReadInt32();
                for (int i = 0; i < c; i++)
                {
                    CollectorsOffPlanets.Add((r.ReadInt32(), r.ReadInt32()));
                }
            }
            if (version >= 5)
            {
                int c = r.ReadInt32();
                for (int i = 0; i < c; i++)
                {
                    NoIlsItems.Add(r.ReadInt32());
                }
            }
            if (version >= 6)
            {
                foreach (HashSet<int> set in new[] { NeverPlanets, NeverStars, NeverItems })
                {
                    int c = r.ReadInt32();
                    for (int i = 0; i < c; i++)
                    {
                        set.Add(r.ReadInt32());
                    }
                }
            }
        }
    }
}
