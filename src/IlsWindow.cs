using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace RouteOptimizer
{
    /// <summary>
    /// The Route Optimizer window and the ILS shortage notice, drawn with the shared game-style skin.
    /// </summary>
    public static class IlsWindow
    {
        private const int WindowId = 0x0DA5_A1A2;
        private static Rect windowRect = new Rect(0, 0, 1080, 700);
        private static Rect noticeRect;
        // where the user dragged the notice: its centre x and top y as fractions of the screen; NaN = automatic
        // (top centre, below Dashboard Alarms' banner). Saved in the config file, so it is kept from game to game.
        internal static float NoticeFx = float.NaN, NoticeFy = float.NaN;
        private static bool noticeDragging, noticeMoved;
        private static Vector2 noticeGrab;
        private static bool open;
        private static bool placed;
        private static Vector2 itemScroll, detailScroll;
        private static int selectedItem, selectedSupplyItem;
        private static int tab; // 0 shortages, 1 supply, 2 dashboard alarms
        private static Vector2 alarmScroll;
        private static long capacityRequestedFor = -1;
        private static int capacityRequestedItem;
        private static Vector2 supplyItemScroll, supplyScroll;
        private static string thresholdText, planetThresholdText;

        // which supply options are ticked, per (consumer planet, item, supplier planet)
        private static readonly Dictionary<(int, int, int), bool> ticked = new Dictionary<(int, int, int), bool>();
        // an action waiting for confirmation
        private static string confirmText;
        private static Action confirmAction;
        private static string confirmButton;
        private static object confirmOwner;

        private static GUIStyle wrap, small, warnSmall, title, done, listButton, listButtonSel, badge;
        private static bool showIgnored;
        private static int justIgnored; // the item whose "Don't alarm" was just ticked: stays listed until another item is picked

        // feedback for the last change, shown at the top of the window for a while
        private static string lastResult;
        private static float lastResultUntil;

        /// <summary>Called from the queued action (main thread) once a change has been made.</summary>
        internal static void ShowResult(string text)
        {
            lastResult = text;
            lastResultUntil = Time.realtimeSinceStartup + 15f;
        }

        public static bool Open => open;

        public static void Toggle()
        {
            open = !open;
            if (!open)
            {
                OnClosed();
            }
            if (open && !placed)
            {
                windowRect.x = Mathf.Max(20, (Screen.width / Scale - windowRect.width) / 2);
                windowRect.y = 110;
                placed = true;
            }
        }

        public static void Reset()
        {
            open = false;
            reviewSug = null;
            reviewStale = null;
            routesChanged = false;
            cooldownUntil = 0;
            neverOpen = null;
            ticked.Clear();
            ClearConfirm();
            selectedItem = 0;
            thresholdText = null;
            planetThresholdText = null;
        }

        private static float Scale => Mathf.Max(0.5f, Plugin.UiScale);

        public static void AddActiveRects(List<Rect> rects)
        {
            if (open)
            {
                rects.Add(windowRect);
            }
            if (IlsAlarm.NoticeShown && noticeRect.width > 0)
            {
                rects.Add(noticeRect);
            }
        }

        public static bool Typing => open && GUIUtility.keyboardControl != 0;

        /// <summary>True when the mouse is over the window or the notice (keeps clicks from reaching the game).</summary>
        public static bool MouseOverUs
        {
            get
            {
                Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / Scale;
                return (open && windowRect.Contains(m)) || (IlsAlarm.NoticeShown && noticeRect.width > 0 && noticeRect.Contains(m));
            }
        }

        private static void EnsureStyles()
        {
            if (wrap != null)
            {
                return;
            }
            wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            small = new GUIStyle(wrap) { fontSize = Mathf.Max(10, GUI.skin.label.fontSize - 1) };
            small.normal.textColor = GameSkin.TextDim;
            warnSmall = new GUIStyle(small);
            warnSmall.normal.textColor = new Color(1f, 0.78f, 0.3f, 1f);
            title = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = true };
            title.normal.textColor = GameSkin.Accent;
            done = new GUIStyle(wrap) { fontStyle = FontStyle.Bold };
            done.normal.textColor = new Color(0.45f, 0.95f, 0.55f, 1f);
            listButton = new GUIStyle(GUI.skin.button) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            listButtonSel = new GUIStyle(GameSkin.SelectedButton) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            badge = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight, fontSize = GUI.skin.label.fontSize + 3, padding = new RectOffset(0, 8, 0, 0) };
            badge.normal.textColor = new Color(0.45f, 0.95f, 0.55f, 1f);
        }

        /// <summary>A friendly green "!" at the right end of the control just drawn: something useful to look at there.</summary>
        private static void Badge(string tip)
        {
            Rect r = GUILayoutUtility.GetLastRect();
            GUI.Label(r, new GUIContent("!", tip), badge);
        }

        /// <summary>Shortages in list order: ignored items last, and only when "Show ignored items" is ticked (or the one just ignored, until another item is picked or the box is used).</summary>
        private static List<ItemShortage> VisibleShortages(IlsReport report)
        {
            return report.Shortages.Where(s => showIgnored || s.ItemId == justIgnored || !IlsAlarm.IgnoredItems.Contains(s.ItemId))
                .OrderBy(s => IlsAlarm.IgnoredItems.Contains(s.ItemId) ? 1 : 0).ToList();
        }

        /// <summary>Called from Plugin.OnGUI: the shared skin and UI scale, then the notice and the window.</summary>
        public static void DrawRoot()
        {
            if (GameMain.data == null || !GameMain.isRunning || UIRoot.instance == null || !UIRoot.instance.uiGame.active)
            {
                return;
            }
            GUISkin oldSkin = GUI.skin;
            GUI.skin = GameSkin.Skin;
            Matrix4x4 old = GUI.matrix;
            float s = Scale;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
            try
            {
                // below Dashboard Alarms' banner when it is installed and showing
                float bannerBottom = DashboardAlarmsLink.BannerBottomPixels / s;
                Draw(bannerBottom > 0 ? bannerBottom + 6 : 70);
            }
            finally
            {
                GUI.matrix = old;
                GUI.skin = oldSkin;
            }
        }

        /// <summary>GUI-space rects on screen (for the input blocker).</summary>
        public static List<Rect> ActiveRects()
        {
            var rects = new List<Rect>();
            if (GameMain.data != null && GameMain.isRunning && UIRoot.instance != null && UIRoot.instance.uiGame.active)
            {
                AddActiveRects(rects);
            }
            return rects;
        }

        private static void Draw(float noticeTop)
        {
            EnsureStyles();
            DrawNotice(noticeTop);
            if (open)
            {
                // wide enough for the supply table; never wider or taller than the screen, and kept on it
                float sw = Screen.width / Scale, sh = Screen.height / Scale;
                windowRect.width = Mathf.Min(1080, sw - 20);
                windowRect.x = Mathf.Clamp(windowRect.x, 0, Mathf.Max(0, sw - windowRect.width));
                // a fixed size (GUI.Window, not GUILayout.Window): it never resizes, so nothing flickers, and the
                // mouse-over check always sees the real window; the tab area stretches to fill it
                windowRect.height = WindowHeight;
                windowRect.y = Mathf.Clamp(windowRect.y, 0, Mathf.Max(0, sh - windowRect.height));
                windowRect = GUI.Window(WindowId, windowRect, DrawWindow, L.T("Route Optimizer", "航线优化器（Route Optimizer）"));
            }
        }

        // ---------------------------------------------------------------- notice

        private static void DrawNotice(float top)
        {
            if (!IlsAlarm.NoticeShown || IlsAlarm.Raised.Count == 0)
            {
                noticeRect = Rect.zero;
                noticeDragging = false;
                return;
            }
            float sw = Screen.width / Scale, sh = Screen.height / Scale;
            float w = Mathf.Min(760, sw - 40);
            string text = IlsAlarm.State == AlarmState.Snoozed
                ? L.T($"(snoozed, {Mathf.CeilToInt(IlsAlarm.SnoozeSecondsLeft / 60f)} min left)  ILS shortage: {Summary()}", $"（已暂停，剩余 {Mathf.CeilToInt(IlsAlarm.SnoozeSecondsLeft / 60f)} 分钟）  星际物流短缺：{Summary()}")
                : L.T($"ILS shortage: {Summary()}", $"星际物流短缺：{Summary()}");
            GUIStyle button = GUI.skin.button;
            string snooze = IlsAlarm.State == AlarmState.Snoozed ? L.T("Unsnooze", "取消暂停") : L.T($"Snooze {IlsAlarm.SnoozeMinutes:0.#} min", $"暂停 {IlsAlarm.SnoozeMinutes:0.#} 分钟");
            string openAdvisor = L.T("Open Route Optimizer", "打开航线优化器");
            GUIStyle line = IlsAlarm.State == AlarmState.Snoozed ? GameSkin.BannerSnoozed : GameSkin.BannerLine;
            // the text gets what the buttons and every element's margins leave: measured with exactly the width it is
            // drawn at, so a second (or third) line always fits in the box
            float buttonsW = ButtonW(openAdvisor) + ButtonW(snooze) + 2 * button.margin.horizontal;
            float textW = Mathf.Max(120, w - 16 - buttonsW - line.margin.horizontal - 4);
            float textH = WrappedHeight(line, text, textW) + line.margin.vertical + 2;
            float h = Mathf.Max(textH, button.CalcHeight(new GUIContent("x"), 80) + button.margin.vertical) + 16;
            bool placedByUser = !float.IsNaN(NoticeFx) && !float.IsNaN(NoticeFy);
            float nx = placedByUser ? NoticeFx * sw - w / 2 : (sw - w) / 2;
            float ny = placedByUser ? NoticeFy * sh : top;
            noticeRect = new Rect(Mathf.Clamp(nx, 0, Mathf.Max(0, sw - w)), Mathf.Clamp(ny, 0, Mathf.Max(0, sh - h)), w, h);

            // the shared alert panel: the same look as Dashboard Alarms' banner
            GameSkin.DrawBannerPanel(noticeRect, IlsAlarm.State == AlarmState.Alarming);
            GUILayout.BeginArea(new Rect(noticeRect.x + 8, noticeRect.y + 8, w - 16, h));
            GUILayout.BeginHorizontal();
            // explicit height: without it GUILayout sizes the label by CalcHeight, which under-measures wrapped text
            GUILayout.Label(text, line, GUILayout.Width(textW), GUILayout.Height(textH - line.margin.vertical - 2));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(openAdvisor, GUILayout.Width(ButtonW(openAdvisor))))
            {
                if (!open) Toggle();
                // the alert is about a shortage: always land on the Shortages tab, whatever tab was open last
                tab = 0;
                ClearConfirm();
                selectedItem = IlsAlarm.Raised[0].ItemId;
            }
            if (GUILayout.Button(snooze, GUILayout.Width(ButtonW(snooze))))
            {
                if (IlsAlarm.State == AlarmState.Snoozed) IlsAlarm.Unsnooze(); else IlsAlarm.Snooze();
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            DragNotice(sw, sh);
        }

        private static readonly System.Collections.Generic.Dictionary<GUIStyle, GUIStyle> singleLine =
            new System.Collections.Generic.Dictionary<GUIStyle, GUIStyle>();

        /// <summary>
        /// (Same as Dashboard Alarms' AlarmWindow.WrappedHeight.) Height a word-wrapped label needs at this width. GUIStyle.CalcHeight under-measures wrapped text
        /// with the game's font, so the lines are counted here by wrapping word by word with single-line
        /// measurements (which are accurate), with a little slack per line.
        /// </summary>
        private static float WrappedHeight(GUIStyle style, string text, float width)
        {
            if (!singleLine.TryGetValue(style, out GUIStyle one))
            {
                one = new GUIStyle(style) { wordWrap = false };
                singleLine[style] = one;
            }
            float pad = style.padding.horizontal;
            // wrap 6% early: the game font renders a little wider than single-line measurements, so a word that
            // "just fits" by the count wraps on screen and the last line was cut off (user screenshot 2026-12-07)
            float avail = Mathf.Max(20f, (width - pad) * 0.94f);
            float lineH = one.CalcSize(new GUIContent("Ag")).y - style.padding.vertical;
            float spaceW = one.CalcSize(new GUIContent("a a")).x - one.CalcSize(new GUIContent("aa")).x;
            int lines = 1;
            float x = 0;
            foreach (string word in (text ?? "").Split(' '))
            {
                if (word.Length == 0)
                {
                    continue;
                }
                float w = one.CalcSize(new GUIContent(word)).x - pad;
                if (x > 0 && x + spaceW + w > avail)
                {
                    lines++;
                    x = w;
                }
                else
                {
                    x += (x > 0 ? spaceW : 0) + w;
                }
            }
            float counted = lines * lineH * 1.15f + style.padding.vertical + 2;
            return Mathf.Max(style.CalcHeight(new GUIContent(text), width), counted);
        }

        /// <summary>
        /// Drag the notice anywhere on screen by its body (the buttons still click); the spot is saved to the config.
        /// Double-click it to put it back in its automatic place.
        /// </summary>
        private static void DragNotice(float sw, float sh)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && noticeRect.Contains(e.mousePosition))
            {
                if (e.clickCount == 2)
                {
                    noticeDragging = false;
                    Plugin.SaveNoticePosition(float.NaN, float.NaN);
                }
                else
                {
                    noticeDragging = true;
                    noticeMoved = false;
                    noticeGrab = e.mousePosition - noticeRect.position;
                }
                e.Use();
            }
            else if (noticeDragging && e.type == EventType.MouseDrag)
            {
                Vector2 pos = e.mousePosition - noticeGrab;
                pos.x = Mathf.Clamp(pos.x, 0, Mathf.Max(0, sw - noticeRect.width));
                pos.y = Mathf.Clamp(pos.y, 0, Mathf.Max(0, sh - noticeRect.height));
                NoticeFx = (pos.x + noticeRect.width / 2) / sw;
                NoticeFy = pos.y / sh;
                noticeMoved = true;
                e.Use();
            }
            else if (noticeDragging && e.rawType == EventType.MouseUp)
            {
                noticeDragging = false;
                if (noticeMoved)
                {
                    Plugin.SaveNoticePosition(NoticeFx, NoticeFy);
                }
                e.Use();
            }
        }

        /// <summary>"Coal: Propus I dry 44%, Muliphein II dry 31%": the planets whose ILS of the item are starved (dry 10%+), worst first.</summary>
        private static string Summary()
        {
            const int MaxPlanets = 4;
            string Dry(string name, double pct) => string.Format(CultureInfo.InvariantCulture, L.T("{0} dry {1:0}%", "{0} 断供 {1:0}%"), name, pct);
            var parts = IlsAlarm.Raised.Take(3).Select(s =>
            {
                if (!IlsAlarm.StarvedPlanets.TryGetValue(s.ItemId, out List<PlanetAdvice> planets) || planets.Count == 0)
                {
                    return Dry(s.Name, s.DryPct);
                }
                string list = string.Join(", ", planets.Take(MaxPlanets).Select(p => Dry(IlsCensus.PlanetName(p.PlanetId), p.DryPct)));
                if (planets.Count > MaxPlanets)
                {
                    list += ", " + L.T($"{planets.Count - MaxPlanets} more", $"另有 {planets.Count - MaxPlanets} 项");
                }
                return string.Format(CultureInfo.InvariantCulture, L.T("{0}: {1}", "{0}：{1}"), s.Name, list);
            }).ToList();
            if (IlsAlarm.Raised.Count > 3)
            {
                parts.Add(L.T($"{IlsAlarm.Raised.Count - 3} more", $"另有 {IlsAlarm.Raised.Count - 3} 项"));
            }
            return string.Join("; ", parts);
        }

        /// <summary>Height of the tab area: the same on every tab, and never taller than the screen allows.</summary>
        private static float WindowHeight => Mathf.Clamp(Screen.height / Scale - 20, 420, 800);

        /// <summary>About the height of the tab area (the window minus its header and footer).</summary>
        private static float BodyHeight => WindowHeight - 220;

        private static float ButtonW(string text) => GUI.skin.button.CalcSize(new GUIContent(text)).x + 12;

        // ---------------------------------------------------------------- window

        private static void DrawWindow(int id)
        {
            IlsReport report = IlsCensus.Latest;
            DrawSettings(report);
            if (lastResult != null && Time.realtimeSinceStartup < lastResultUntil)
            {
                GUILayout.Label("✓ " + lastResult, done);
            }
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            string shortTab = L.T("Shortages", "短缺"), supplyTab = L.T("Supply planets", "供应星球");
            if (GUILayout.Button(shortTab, tab == 0 ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.Width(ButtonW(shortTab) + 20))) { tab = 0; ClearConfirm(); }
            int extraIls = report == null ? 0 : report.Supply.Values.Sum(SuggestedTotal);
            if (GUILayout.Button(supplyTab, tab == 1 ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.Width(ButtonW(supplyTab) + (extraIls > 0 ? 34 : 20)))) { tab = 1; ClearConfirm(); }
            if (extraIls > 0) Badge(L.T("Some supply planets would ship more with more ILS", "有供应星球增加物流站后可运出更多"));
            int readyRoutes = Reevaluating ? 0
                : reviewSug != null ? reviewSug.Count + reviewStale.Count
                : report == null ? 0 : report.RouteSuggestions.Count(s => s.Ready) + report.StaleRoutes.Count(s => s.Ready);
            string routeTab = readyRoutes > 0 ? L.T($"Route review ({readyRoutes})", $"航线检查（{readyRoutes}）") : L.T("Route review", "航线检查");
            if (GUILayout.Button(routeTab, tab == 3 ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.Width(ButtonW(routeTab) + 20))) { tab = 3; ClearConfirm(); }
            if (DashboardAlarmsLink.Present)
            {
                string alarmsTab = L.T($"Dashboard alarms ({DashboardAlarmsLink.AlarmCount})", $"仪表盘警报（{DashboardAlarmsLink.AlarmCount}）");
                if (GUILayout.Button(alarmsTab, tab == 2 ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.Width(ButtonW(alarmsTab) + 20))) { tab = 2; ClearConfirm(); }
            }
            else if (tab == 2)
            {
                tab = 0;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(4);

            // every tab gets the same body height, and its lists stretch to fill it
            GUILayout.BeginVertical(GUILayout.ExpandHeight(true));
            if (tab == 2)
            {
                GUILayout.Label(L.T("Alarms from the Dashboard Alarms mod, set up from Dashboard charts (chart menu > \"Add alarm...\"). Tick to turn one on or off; Edit opens its settings. The same list is on Ctrl+Shift+A.", "来自 Dashboard Alarms 模组的警报，从仪表盘图表设置（图表菜单 > “添加警报……”）。勾选可开启或关闭；“编辑”打开其设置。同一列表也可用 Ctrl+Shift+A 打开。"), small);
                alarmScroll = DashboardAlarmsLink.DrawAlarmRows(alarmScroll, BodyHeight - 40);
            }
            else if (report == null)
            {
                GUILayout.Label(L.T("Measuring... the first results come after one game minute of running (not paused).", "测量中……游戏运行（未暂停）一分钟后给出首个结果。"), wrap);
            }
            else if (tab == 3)
            {
                DrawRouteReview(report);
            }
            else if (tab == 1)
            {
                GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
                DrawSupplyItemList(report);
                GUILayout.Space(8);
                DrawSupplyTable(report);
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
                DrawItemList(report);
                GUILayout.Space(8);
                DrawDetails(report);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();

            GUILayout.Space(6);
            DrawFooter();
            L.DrawNote();
            GUI.DragWindow();
        }

        private static void DrawSettings(IlsReport report)
        {
            GUILayout.BeginHorizontal();
            bool en = GameSkin.Toggle(IlsAlarm.Enabled, L.T("Alarm when an item's ILS are dry more than", "当物品的星际物流站断供超过"), GUILayout.ExpandWidth(false));
            if (en != IlsAlarm.Enabled)
            {
                IlsAlarm.Enabled = en;
                IlsAlarm.ResetRuntime();
            }
            if (thresholdText == null)
            {
                thresholdText = IlsAlarm.ThresholdPct.ToString("0.#", CultureInfo.InvariantCulture);
            }
            string t = GUILayout.TextField(thresholdText, GUILayout.Width(44));
            if (t != thresholdText)
            {
                thresholdText = t;
                if (Util.TryParse(t, out double v) && v > 0 && v <= 100)
                {
                    IlsAlarm.ThresholdPct = v;
                }
            }
            GUILayout.Label(L.T("% of the time, or one planet's more than", "% 的时间，或单个星球超过"), GUILayout.ExpandWidth(false));
            if (planetThresholdText == null)
            {
                planetThresholdText = IlsAlarm.PlanetThresholdPct.ToString("0.#", CultureInfo.InvariantCulture);
            }
            string pt = GUILayout.TextField(planetThresholdText, GUILayout.Width(44));
            if (pt != planetThresholdText)
            {
                planetThresholdText = pt;
                if (Util.TryParse(pt, out double pv) && pv > 0 && pv <= 100)
                {
                    IlsAlarm.PlanetThresholdPct = pv;
                }
            }
            GUILayout.Label(L.T("%", "% 时报警"), GUILayout.ExpandWidth(false));
            GUILayout.Space(12);
            bool snd = GameSkin.Toggle(IlsAlarm.PlaySound, L.T("Sound", "声音"), GUILayout.ExpandWidth(false));
            if (snd != IlsAlarm.PlaySound)
            {
                IlsAlarm.PlaySound = snd;
            }
            if (IlsAlarm.State == AlarmState.Snoozed)
            {
                // the notice is hidden while snoozed: this is where to wake it
                GUILayout.Space(12);
                GUILayout.Label(L.T($"Alarm snoozed, {Mathf.CeilToInt(IlsAlarm.SnoozeSecondsLeft / 60f)} min left", $"警报已暂停，剩余 {Mathf.CeilToInt(IlsAlarm.SnoozeSecondsLeft / 60f)} 分钟"), warnSmall, GUILayout.ExpandWidth(false));
                if (GUILayout.Button(L.T("Unsnooze", "取消暂停"), GUILayout.Width(ButtonW(L.T("Unsnooze", "取消暂停")))))
                {
                    IlsAlarm.Unsnooze();
                }
            }
            GUILayout.FlexibleSpace();
            if (report != null)
            {
                float age = (GameMain.gameTick - report.Tick) / 60f;
                GUILayout.Label(L.T($"updated {age:0} s ago", $"{age:0} 秒前更新"), small, GUILayout.ExpandWidth(false));
            }
            GUILayout.EndHorizontal();
        }

        private static void DrawItemList(IlsReport report)
        {
            GUILayout.BeginVertical(GUILayout.Width(250), GUILayout.ExpandHeight(true));
            GUILayout.Label(L.T("Short items (last game minute)", "短缺物品（最近一游戏分钟）"), GameSkin.Header);
            List<ItemShortage> shown = VisibleShortages(report);
            int ignoredCount = report.Shortages.Count(s => IlsAlarm.IgnoredItems.Contains(s.ItemId));
            // no horizontal scroll bar: the buttons wrap to the list width
            itemScroll = GUILayout.BeginScrollView(itemScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            if (shown.Count == 0)
            {
                GUILayout.Label(report.Shortages.Count == 0
                    ? L.T("No item's ILS were dry 1% of the time, and no single ILS 10%. Nothing is short.", "没有物品的星际物流站断供达到 1% 的时间，也没有单个站达到 10%。没有短缺。")
                    : L.T("Only ignored items are short.", "只有已忽略的物品短缺。"), wrap);
            }
            if (report.NewSlotsWaiting > 0)
            {
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture, L.T("{0} new ILS slot(s) still filling up, counted after {1:0.#} game minutes.", "{0} 个新的星际物流站栏位仍在补货，{1:0.#} 游戏分钟后计入。"), report.NewSlotsWaiting, IlsCensus.NewSlotGraceMinutes), small);
            }
            foreach (ItemShortage s in shown)
            {
                bool sel = s.ItemId == selectedItem;
                bool ignored = IlsAlarm.IgnoredItems.Contains(s.ItemId);
                string label = string.Format(CultureInfo.InvariantCulture, L.T("{0}{5}\n  dry {1:0.#}% · {2}/{3} ILS\n  {4}", "{0}{5}\n  断供 {1:0.#}% · {2}/{3} 站\n  {4}"),
                    s.Name, s.DryPct, s.SlotsDry10, s.DemandSlots, DryCauses.Label(s.MainCause), ignored ? L.T(" (ignored)", "（已忽略）") : "");
                if (GUILayout.Button(label, sel ? listButtonSel : listButton))
                {
                    selectedItem = s.ItemId;
                    if (s.ItemId != justIgnored) justIgnored = 0;
                    ClearConfirm();
                }
            }
            GUILayout.EndScrollView();
            if (ignoredCount > 0)
            {
                bool was = showIgnored;
                showIgnored = GameSkin.Toggle(showIgnored, L.T($"Show ignored items ({ignoredCount})", $"显示已忽略的物品（{ignoredCount}）"), GUILayout.ExpandWidth(false));
                if (showIgnored != was) justIgnored = 0;
            }
            DrawCollectorsOffMarks(report);
            GUILayout.EndVertical();
        }

        private static void DrawDetails(IlsReport report)
        {
            GUILayout.BeginVertical(GUILayout.ExpandHeight(true));
            List<ItemShortage> shown = VisibleShortages(report);
            ItemShortage item = shown.FirstOrDefault(s => s.ItemId == selectedItem);
            if (item == null && shown.Count > 0)
            {
                item = shown[0];
                selectedItem = item.ItemId;
            }
            detailScroll = GUILayout.BeginScrollView(detailScroll, GUILayout.ExpandHeight(true));
            if (item == null)
            {
                GUILayout.Label(L.T("Select an item on the left.", "请在左侧选择物品。"), wrap);
            }
            else
            {
                DrawItem(report, item);
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private static void DrawItem(IlsReport report, ItemShortage item)
        {
            GUILayout.Label(item.Name, GameSkin.Header);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                L.T("Dry {0:0.#}% of the time; {1} of {2} demand ILS dry 10%+. Produced {3}/min, used {4}/min. Supply ILS {5:0}% full ({6}/{7} can ship now).", "{0:0.#}% 的时间断供；{2} 个需求站中有 {1} 个断供 10% 以上。产量 {3}/分钟，消耗 {4}/分钟。供应站 {5:0}% 满（{6}/{7} 个现在可发货）。"),
                item.DryPct, item.SlotsDry10, item.DemandSlots, Num(item.ProducedPerMin), Num(item.ConsumedPerMin),
                item.SupplyFillPct, item.SupplyShippable, item.SupplyStations), wrap);
            GUILayout.Label(L.T("Mostly: ", "主要原因：") + DryCauses.Explain(item.MainCause), wrap);
            float quiet = IlsAlarm.QuietSecondsLeft(item.ItemId);
            if (quiet > 0)
            {
                GUILayout.Label(L.T($"Fix applied: no alarm for this item for {Mathf.CeilToInt(quiet / 60f)} more game minute(s) while its ILS catch up. If it is still short after that, it alarms again at once.",
                    $"已应用修复：在星际物流站补货期间，此物品 {Mathf.CeilToInt(quiet / 60f)} 游戏分钟内不再警报。之后若仍短缺，将立即再次警报。"), done);
            }
            bool ignored = IlsAlarm.IgnoredItems.Contains(item.ItemId);
            bool ig = GameSkin.Toggle(ignored, L.T("Don't alarm for this item", "不对此物品报警"), GUILayout.ExpandWidth(false));
            if (ig != ignored)
            {
                if (ig) IlsAlarm.IgnoredItems.Add(item.ItemId); else IlsAlarm.IgnoredItems.Remove(item.ItemId);
                if (ig) IlsAlarm.DropFromNotice(item.ItemId); // off the notice at once, not at the next report
                justIgnored = ig ? item.ItemId : 0;
            }

            if (report.Suppliers.TryGetValue(item.ItemId, out SupplierAdvice sup))
            {
                GUILayout.Space(6);
                GUILayout.Label(L.T("Supply side", "供应方"), title);
                bool noIlsItem = IlsActions.NoIlsItems.Contains(item.ItemId);
                var saturated = sup.Planets.Where(p => p.Saturated && !noIlsItem && !IlsActions.NoRoomPlanets.Contains(p.PlanetId)).ToList();
                var noRoom = sup.Planets.Where(p => p.Saturated && !noIlsItem && IlsActions.NoRoomPlanets.Contains(p.PlanetId)).ToList();
                int idle = sup.Planets.Count(p => p.AllShipsOutPct < 50);
                if (saturated.Count > 0)
                {
                    GUILayout.Label(L.T("Short of shipping capacity (ships all out half the time or more while stock stays 80%+ full): ", "运力不足（至少一半时间运输船全部外出，而库存保持 80% 以上）：")
                        + string.Join(L.T(", ", "，"), saturated.Take(8).Select(p => string.Format(CultureInfo.InvariantCulture, L.T("{0} ({1}, {2:0}% full, ships all out {3:0}%)", "{0}（{1}，{2:0}% 满，运输船全部外出 {3:0}%）"),
                            IlsCensus.PlanetName(p.PlanetId), IlsCensus.StationsText(p.Stations, p.Collectors), p.FillPct, p.AllShipsOutPct)))
                        + L.T($". More {item.Name} supply ILS there would ship more. {idle}/{sup.Planets.Count} supplier planets still have idle ships.", $"。在那里增加 {item.Name} 供应站可以运出更多。{idle}/{sup.Planets.Count} 个供应星球仍有空闲运输船。"), wrap);
                }
                else if (noIlsItem && sup.Planets.Any(p => p.Saturated))
                {
                    GUILayout.Label(L.T($"Some suppliers are short of shipping capacity, but {item.Name} is marked \"Don't suggest more ILS\" in Supply planets.", $"部分供应星球运力不足，但 {item.Name} 已在“供应星球”中标记为“不再建议增加站点”。"), wrap);
                }
                else if (noRoom.Count > 0)
                {
                    GUILayout.Label(L.T("Short of shipping capacity at ", "运力不足：") + string.Join(L.T(", ", "，"), noRoom.Take(8).Select(p => IlsCensus.PlanetName(p.PlanetId)))
                        + L.T(", but marked as having no room for more ILS: a nearer supplier, or more supply elsewhere, would help.", "，但已标记为没有空间再放置星际物流站：更近的供应方或其他地方增加供应会有帮助。"), wrap);
                }
                else
                {
                    GUILayout.Label(L.T($"No supplier planet is short of ships ({idle}/{sup.Planets.Count} have idle ships most of the time): the number of supply ILS is not the limit.", $"没有供应星球缺少运输船（{idle}/{sup.Planets.Count} 个大部分时间有空闲运输船）：供应站数量不是瓶颈。"), wrap);
                }
                if (GUILayout.Button(L.T($"Show {item.Name} supply planets", $"查看 {item.Name} 供应星球"), GUILayout.ExpandWidth(false)))
                {
                    tab = 1;
                    selectedSupplyItem = item.ItemId;
                }
                if (sup.MostlyTripTooLong)
                {
                    GUILayout.Label(L.T($"Most starved {item.Name} ILS already have their full limit on the way, so getting it from closer (routes, local supply) helps more than extra supply ILS.", $"大多数断供的 {item.Name} 站已有满额货物在途，因此从更近处获取（航线、本地供应）比增加供应站更有效。"), small);
                }
            }

            var planets = report.Planets.Where(p => p.ItemId == item.ItemId).ToList();
            GUILayout.Space(6);
            GUILayout.Label(L.T($"Starved planets ({planets.Count})", $"断供星球（{planets.Count}）"), title);
            if (planets.Count == 0)
            {
                GUILayout.Label(L.T("No single ILS was dry 10% of the time or more.", "没有任何星际物流站断供达到 10% 的时间。"), wrap);
            }
            foreach (PlanetAdvice p in planets)
            {
                DrawPlanet(p, item);
                GUILayout.Space(8);
            }
        }

        private static void DrawPlanet(PlanetAdvice p, ItemShortage item)
        {
            string planet = IlsCensus.PlanetName(p.PlanetId);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, L.T("{0}: {1} ILS dry {2:0}% of the time ({3})", "{0}：{1} 个站 {2:0}% 的时间断供（{3}）"), planet, p.StarvedSlots, p.DryPct, DryCauses.Label(p.MainCause)), GameSkin.Header);
            if (p.Sources.Count > 0)
            {
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture, L.T("Now comes from {0} (average {1:0.0} LY).", "目前来自 {0}（平均 {1:0.0} 光年）。"),
                    string.Join(L.T(", ", "，"), p.Sources.Select(s => string.Format(CultureInfo.InvariantCulture, L.T("{0} {1:0.0} LY {2:0}%", "{0} {1:0.0} 光年 {2:0}%"), IlsCensus.PlanetName(s.PlanetId), s.Ly, s.SharePct))), p.AvgLy), small);
            }
            else
            {
                GUILayout.Label(L.T("No shipments on the way were seen.", "未发现在途货物。"), small);
            }
            GUILayout.Label(L.T("Starved ILS (number as in the station window): ", "断供的站（编号同站点窗口）：") + StationList(p.StarvedStations), small);
            DrawCollectorsOff(p, item, planet);

            // Same-planet supply first: no interstellar trip at all.
            if (p.Local != null && p.Local.NotLocalDemand.Count > 0)
            {
                LocalAdvice l = p.Local;
                GUILayout.Label(L.T($"This planet has its own {item.Name}: {l.Suppliers} local supplier{(l.Suppliers == 1 ? "" : "s")} ({l.Miners} advanced miner{(l.Miners == 1 ? "" : "s")}), {l.Stock:N0} in stock. "
                    + $"{l.NotLocalDemand.Count} of the starved ILS don't receive it locally.",
                    $"本星球自有 {item.Name}：{l.Suppliers} 个本地供应者（{l.Miners} 台大型采矿机），库存 {l.Stock:N0}。断供的站中有 {l.NotLocalDemand.Count} 个未设置本地接收。"), wrap);
                if (l.WithoutDrones > 0)
                {
                    GUILayout.Label(L.T($"{l.WithoutDrones} of them have no drones; they need drones to fetch locally.", $"其中 {l.WithoutDrones} 个没有物流运输机；本地取货需要运输机。"), small);
                }
                string btn = L.T($"Set these {l.NotLocalDemand.Count} ILS to local receive", $"将这 {l.NotLocalDemand.Count} 个站设为本地接收");
                if (ConfirmButton(btn, $"local:{p.PlanetId}:{p.ItemId}",
                        L.T($"Set the {item.Name} slot of {l.NotLocalDemand.Count} starved ILS on {planet} to local Demand? Their remote Demand, item and limit stay the same. "
                        + $"Only these starved ILS change, not the supply ILS. They will share the planet's local {item.Name} with the stations already taking it, "
                        + $"so less may be left to export. You can undo this below.",
                        $"将 {planet} 上 {l.NotLocalDemand.Count} 个断供站的 {item.Name} 栏位设为本地需求？其星际需求、物品和上限保持不变。只修改这些断供站，不修改供应站。"
                        + $"它们将与已在接收的站共享本星球的 {item.Name}，可供出口的量可能减少。可在下方撤销。"),
                        L.T("Set to local receive", "设为本地接收"),
                        () =>
                        {
                            var slots = l.NotLocalDemand.ToList();
                            IlsActions.Queue(() =>
                            {
                                int n = IlsActions.SetLocalDemand(slots);
                                // show it at once; the next report (within a game minute) re-measures everything
                                l.NotLocalDemand.Clear();
                                l.AlreadyLocal += n;
                                ShowResult(L.T($"{n} ILS on {planet} set to receive {item.Name} locally.", $"{planet} 上 {n} 个站已设为本地接收 {item.Name}。"));
                            });
                        }))
                {
                }
            }

            if (p.Local != null && p.Local.AlreadyLocal > 0)
            {
                LocalAdvice l = p.Local;
                GUILayout.Label(L.T($"{l.AlreadyLocal} of the starved ILS already receive {item.Name} locally from {l.Suppliers} local supplier{(l.Suppliers == 1 ? "" : "s")} "
                    + $"({l.Miners} advanced miner{(l.Miners == 1 ? "" : "s")}, {l.Stock:N0} in stock), and still run dry: local supply isn't keeping up for them. "
                    + $"Routes to nearby planets add to it.",
                    $"断供的站中有 {l.AlreadyLocal} 个已从 {l.Suppliers} 个本地供应者（{l.Miners} 台大型采矿机，库存 {l.Stock:N0}）本地接收 {item.Name}，但仍断供：本地供应跟不上。到附近星球的航线可以补充。"), small);
            }

            if (p.Options.Count == 0)
            {
                GUILayout.Label(L.T($"No other planet has {item.Name} in stock to route from.", $"没有其他星球有 {item.Name} 库存可设航线。"), small);
                return;
            }
            GUILayout.Label(L.T($"Nearest {item.Name} supply, closest first (tick the ones to route):", $"最近的 {item.Name} 供应，由近到远（勾选要设航线的）："), small);
            var chosen = new List<int>();
            foreach (SupplyOption o in p.Options)
            {
                var key = (p.PlanetId, p.ItemId, o.PlanetId);
                if (!ticked.TryGetValue(key, out bool on))
                {
                    on = o.Closer && !o.RouteSet;
                    ticked[key] = on;
                }
                string label = string.Format(CultureInfo.InvariantCulture, L.T("{0} {1:0.0} LY ({2}, {3:0}% full){4}{5}", "{0} {1:0.0} 光年（{2}，{3:0}% 满）{4}{5}"),
                    IlsCensus.PlanetName(o.PlanetId), o.Ly, IlsCensus.StationsText(o.Stations, o.Collectors), o.FillPct,
                    o.RouteSet ? L.T(" - route already set", " - 已有航线") : "", o.Closer ? "" : L.T(" - not closer than now", " - 不比现在更近"));
                if (o.RouteSet)
                {
                    GUILayout.Label("  ✓ " + label, small);
                    continue;
                }
                bool nv = GameSkin.Toggle(on, label, GUILayout.ExpandWidth(false));
                if (nv != on)
                {
                    ticked[key] = nv;
                }
                if (nv)
                {
                    chosen.Add(o.PlanetId);
                }
            }
            if (p.NotPrioritize > 0)
            {
                GUILayout.Label(L.T($"{p.NotPrioritize} of the starved ILS are not on route priority \"Prioritize\"; routes are ignored for them until it is set.", $"断供的站中有 {p.NotPrioritize} 个航线优先级不是“优先”；在设置之前航线对它们无效。"), small);
            }
            if (chosen.Count > 0)
            {
                string names = string.Join(L.T(", ", "，"), chosen.Select(IlsCensus.PlanetName));
                ConfirmButton(L.T($"Set up {chosen.Count} {item.Name} route{(chosen.Count == 1 ? "" : "s")}", $"设置 {chosen.Count} 条 {item.Name} 航线"), $"routes:{p.PlanetId}:{p.ItemId}",
                    L.T($"Create {item.Name} routes between {planet} and {names}? They appear in the game's route screen with the comment \"{IlsActions.RouteComment}\" "
                    + $"and can be removed there or with \"Remove routes added by Route Optimizer\" below.",
                    $"在 {planet} 与 {names} 之间创建 {item.Name} 航线？它们会出现在游戏的航线界面中，备注为“{IlsActions.RouteComment}”，可在那里删除，或用下方的“移除 Route Optimizer 添加的航线”删除。"),
                    L.T("Create routes", "创建航线"),
                    () =>
                    {
                        var list = chosen.ToList();
                        int consumer = p.PlanetId, it = p.ItemId;
                        IlsActions.Queue(() =>
                        {
                            int n = IlsActions.AddRoutes(consumer, list, it);
                            // mark them set right away, so the button doesn't stay up until the next report
                            foreach (SupplyOption o in p.Options)
                            {
                                if (list.Contains(o.PlanetId)) o.RouteSet = true;
                            }
                            ShowResult(n > 0
                                ? L.T($"{n} {item.Name} route{(n == 1 ? "" : "s")} set up for {planet}: {string.Join(", ", list.Select(IlsCensus.PlanetName))}. They show in the game's route screen.",
                                    $"已为 {planet} 设置 {n} 条 {item.Name} 航线：{string.Join("，", list.Select(IlsCensus.PlanetName))}。可在游戏的航线界面中查看。")
                                : L.T($"Those {item.Name} routes for {planet} already existed.", $"{planet} 的这些 {item.Name} 航线已存在。"));
                        });
                    });
            }
        }

        private const int MaxListedStations = 12;

        private static string StationNo(StationSlot s) => "#" + s.PlanetId.ToString(CultureInfo.InvariantCulture) + "-" + s.StationId.ToString(CultureInfo.InvariantCulture);

        private static string StationList(List<StationSlot> list) =>
            string.Join(L.T(", ", "，"), list.Take(MaxListedStations).Select(StationNo))
            + (list.Count > MaxListedStations ? L.T($" and {list.Count - MaxListedStations} more", $" 等另外 {list.Count - MaxListedStations} 个") : "");

        /// <summary>
        /// Starved Hydrogen/Deuterium ILS with Orbital Collector off: say whether it is one, some or all of them, and let
        /// the player mark them (one ILS, or every collectors-off ILS on the planet) as off on purpose.
        /// </summary>
        private static void DrawCollectorsOff(PlanetAdvice p, ItemShortage item, string planet)
        {
            if (p.CollectorsOff.Count == 0)
            {
                return;
            }
            int n = p.CollectorsOff.Count;
            string which = n == p.StarvedSlots
                ? (n == 1
                    ? L.T("The starved ILS has Orbital Collector switched off", "这个断供的站关闭了轨道采集器")
                    : L.T($"All {n} starved ILS have Orbital Collector switched off", $"全部 {n} 个断供的站都关闭了轨道采集器"))
                : L.T($"{n} of the {p.StarvedSlots} starved ILS {(n == 1 ? "has" : "have")} Orbital Collector switched off", $"{p.StarvedSlots} 个断供的站中有 {n} 个关闭了轨道采集器");
            GUILayout.Label(which + L.T($" ({StationList(p.CollectorsOff)}): {(n == 1 ? "it doesn't" : "they don't")} fetch {item.Name} from gas giant collectors, only from planet ILS. "
                + $"If that is an accident, switch Orbital Collector on in the station window. If it is deliberate (to use locally made {item.Name} first while another ILS takes collector supply), "
                + $"tick below: marked ILS are left out of shortages and the alarm while their Orbital Collector stays off.",
                $"（{StationList(p.CollectorsOff)}）：只从星球物流站获取 {item.Name}，不从气态巨星采集器获取。如果是误操作，请在站点窗口中打开轨道采集器。"
                + $"如果是有意为之（优先使用本地生产的 {item.Name}，由另一个站从采集器取货），请在下方勾选：已标记的站在轨道采集器保持关闭期间不计入短缺和警报。"), wrap);
            foreach (StationSlot s in p.CollectorsOff.Take(MaxListedStations).ToList())
            {
                var key = (s.PlanetId, s.StationId, s.ItemId);
                bool on = IlsActions.CollectorsOffIls.Contains(key);
                bool nv = GameSkin.Toggle(on, L.T($"ILS {StationNo(s)}: Orbital Collector off on purpose for {item.Name}", $"站 {StationNo(s)}：有意关闭 {item.Name} 的轨道采集器"), GUILayout.ExpandWidth(false));
                if (nv != on)
                {
                    if (nv) IlsActions.CollectorsOffIls.Add(key); else IlsActions.CollectorsOffIls.Remove(key);
                    if (nv) IlsActions.Queue(IlsCensus.ApplyCollectorsOffMarks); // off the window and the notice now
                }
            }
            var pk = (p.PlanetId, p.ItemId);
            bool all = IlsActions.CollectorsOffPlanets.Contains(pk);
            bool av = GameSkin.Toggle(all, L.T($"All ILS on {planet} with Orbital Collector off: off on purpose for {item.Name}", $"{planet} 上所有关闭轨道采集器的站：有意关闭 {item.Name}"), GUILayout.ExpandWidth(false));
            if (av != all)
            {
                if (av) IlsActions.CollectorsOffPlanets.Add(pk); else IlsActions.CollectorsOffPlanets.Remove(pk);
                if (av) IlsActions.Queue(IlsCensus.ApplyCollectorsOffMarks); // off the window and the notice now
            }
        }

        private static bool showCollectorsOffMarks;

        /// <summary>Under the item list: what is marked "collectors off on purpose", with a way to unmark it.</summary>
        private static void DrawCollectorsOffMarks(IlsReport report)
        {
            int marks = IlsActions.CollectorsOffIls.Count + IlsActions.CollectorsOffPlanets.Count;
            if (marks == 0)
            {
                return;
            }
            int hidden = report.HiddenCollectorsOff.Values.Sum();
            showCollectorsOffMarks = GameSkin.Toggle(showCollectorsOffMarks,
                L.T($"Collectors off on purpose ({hidden} ILS left out)", $"有意关闭轨道采集器（{hidden} 个站不计入）"), GUILayout.ExpandWidth(false));
            if (!showCollectorsOffMarks)
            {
                return;
            }
            foreach (var pk in IlsActions.CollectorsOffPlanets.OrderBy(k => k.planet).ThenBy(k => k.item).ToList())
            {
                report.HiddenCollectorsOff.TryGetValue(pk, out int h);
                GUILayout.BeginHorizontal();
                GUILayout.Label(L.T($"{IlsCensus.PlanetName(pk.planet)}, all ILS, {IlsCensus.ItemName(pk.item)} ({h} left out)", $"{IlsCensus.PlanetName(pk.planet)}，全部站，{IlsCensus.ItemName(pk.item)}（{h} 个不计入）"), small);
                if (GUILayout.Button(L.T("Unmark", "取消标记"), GUILayout.ExpandWidth(false)))
                {
                    IlsActions.CollectorsOffPlanets.Remove(pk);
                }
                GUILayout.EndHorizontal();
            }
            foreach (var k in IlsActions.CollectorsOffIls.OrderBy(k => k.planet).ThenBy(k => k.station).ToList())
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(L.T($"{IlsCensus.PlanetName(k.planet)} ILS #{k.planet}-{k.station}, {IlsCensus.ItemName(k.item)}", $"{IlsCensus.PlanetName(k.planet)} 站 #{k.planet}-{k.station}，{IlsCensus.ItemName(k.item)}"), small);
                if (GUILayout.Button(L.T("Unmark", "取消标记"), GUILayout.ExpandWidth(false)))
                {
                    IlsActions.CollectorsOffIls.Remove(k);
                }
                GUILayout.EndHorizontal();
            }
        }


        // ---------------------------------------------------------------- route review tab

        private static Vector2 routeScroll;

        private static void DrawRouteReview(IlsReport report)
        {
            GUILayout.Label(L.T(
                $"Planets that get an item from farther away than they need to, short or not. A nearer planet with stock, spare ships (out or charging under half the time) and no route yet must hold for {IlsCensus.RouteReviewHoldWindows} game minutes in a row before it shows. "
                + $"\"Add route\" adds the nearer supplier. \"Replace\" also switches off (doesn't delete) this planet's routes for the item to farther suppliers, because the game shares trips between all routed suppliers. Ship and warp estimates use round-trip times measured by distance, at your current vessel speed when the box below is ticked.",
                $"列出从比必要更远的地方获取物品的星球（无论是否短缺）。更近的星球需有库存、有空闲运输船（外出或充电不到一半时间）且尚无航线，并连续保持 {IlsCensus.RouteReviewHoldWindows} 个游戏分钟才会显示。"
                + $"“添加航线”添加更近的供应方。“替换”还会关闭（不删除）该星球此物品到更远供应方的航线，因为游戏会在所有有航线的供应方之间轮流派船。运输船与曲速估算基于按距离实测的往返时间；勾选下方选项时按你当前的运输船速度计算。"), small);
            GUILayout.BeginHorizontal();
            bool cur = GameSkin.Toggle(IlsCensus.UseCurrentVesselSpeed, L.T("Make suggestions based on my current vessel speed (Logistics Carrier Engine research)", "根据我当前的运输船速度给出建议（运输船引擎研究）"), GUILayout.ExpandWidth(false));
            if (cur != IlsCensus.UseCurrentVesselSpeed)
            {
                Plugin.SetUseCurrentVesselSpeed(cur);
            }
            GUILayout.Space(10);
            GameHistoryData h = GameMain.history;
            GUILayout.Label(cur && h != null
                ? string.Format(CultureInfo.InvariantCulture, L.T("now: vessel {0:#,0} m/s, warp {1:#,0} m/s; 10 LY round trip about {2:0} s", "当前：运输船 {0:#,0} 米/秒，曲速 {1:#,0} 米/秒；10 光年往返约 {2:0} 秒"),
                    h.logisticShipSailSpeedModified, h.logisticShipWarpSpeedModified, IlsCensus.RoundTripSeconds(10))
                : string.Format(CultureInfo.InvariantCulture, L.T("using level 84: 10 LY round trip about {0:0} s", "使用 84 级：10 光年往返约 {0:0} 秒"), IlsCensus.RoundTripSeconds(10, IlsCensus.RefSailSpeed, IlsCensus.RefWarpSpeed)), small, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (Reevaluating)
            {
                DrawReevaluating();
                return;
            }
            if (reviewSug == null || reviewData != GameMain.data)
            {
                TakeReviewSnapshot(report);
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                L.T("This list was made {0:0} game minute(s) ago and stays as it is while the window is open, so it won't change while you work through it.",
                    "此列表生成于 {0:0} 游戏分钟前，窗口打开期间保持不变，方便你逐条处理。"),
                Math.Max(0, (GameMain.gameTick - reviewTick) / 3600.0)), small);
            if (GUILayout.Button(L.T("Refresh list", "刷新列表"), GUILayout.ExpandWidth(false)))
            {
                TakeReviewSnapshot(report);
                neverOpen = null;
            }
            GUILayout.EndHorizontal();
            routeScroll = GUILayout.BeginScrollView(routeScroll, GUILayout.ExpandHeight(true));
            var ready = reviewSug.ToList();
            int watching = reviewWatching;
            GUILayout.Label(L.T($"Shorter routes ({ready.Count})", $"更短的航线（{ready.Count}）"), title);
            if (ready.Count == 0)
            {
                GUILayout.Label(L.T("None right now.", "目前没有。"), wrap);
            }
            foreach (RouteSuggestion s in ready.Take(40))
            {
                DrawSuggestion(s);
                GUILayout.Space(8);
            }
            if (watching > 0)
            {
                GUILayout.Label(L.T($"{watching} more being watched (shown once they hold {IlsCensus.RouteReviewHoldWindows} minutes in a row).",
                    $"另有 {watching} 条正在观察（连续保持 {IlsCensus.RouteReviewHoldWindows} 分钟后显示）。"), small);
            }

            var stale = reviewStale.ToList();
            GUILayout.Space(6);
            GUILayout.Label(L.T($"Routes that no longer do anything ({stale.Count})", $"已失效的航线（{stale.Count}）"), title);
            if (stale.Count == 0)
            {
                GUILayout.Label(L.T("None.", "没有。"), wrap);
            }
            foreach (StaleRoute r in stale.Take(40))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{IlsCensus.PlanetName(r.AstroA)} <-> {IlsCensus.PlanetName(r.AstroB)}, {IlsCensus.ItemName(r.ItemId)}: {r.Reason}"
                    + (r.Ours ? L.T(" (added by Route Optimizer)", "（由 Route Optimizer 添加）") : ""), wrap);
                if (GUILayout.Button(L.T("Switch off", "关闭"), GUILayout.ExpandWidth(false)))
                {
                    var route = (r.AstroA, r.AstroB, r.ItemId);
                    IlsActions.Queue(() =>
                    {
                        int n = IlsActions.DisableRoutes(new[] { route });
                        report.StaleRoutes.Remove(r);
                        reviewStale?.Remove(r);
                        routesChanged = true;
                        ShowResult(L.T($"Switched off {n} route (not deleted). Switch it back on below.", $"已关闭 {n} 条航线（未删除）。可在下方重新开启。"));
                    });
                }
                NeverButton("stale:" + r.AstroA + ":" + r.AstroB + ":" + r.ItemId);
                GUILayout.EndHorizontal();
                DrawNeverChoices("stale:" + r.AstroA + ":" + r.AstroB + ":" + r.ItemId, new[] { r.AstroA, r.AstroB }, r.ItemId);
            }
            DrawNeverList();
            GUILayout.EndScrollView();
            DrawReviewFooter();
        }

        // ---------------------------------------------------------------- route review: frozen list, re-evaluation, never-suggest

        /// <summary>Game minutes after the window is closed with routes changed before suggestions show again.</summary>
        public static float ReevaluateMinutes = 15f;

        // the list shown while the window is open: taken once, so it doesn't change while the player works through it
        private static List<RouteSuggestion> reviewSug;
        private static List<StaleRoute> reviewStale;
        private static int reviewWatching;
        private static long reviewTick;
        private static GameData reviewData;
        // routes were added, replaced or switched off since the window was opened
        private static bool routesChanged;
        // game tick until which the tab re-evaluates instead of suggesting (0: not re-evaluating)
        private static long cooldownUntil;
        // the card whose "Never suggest" choices are showing
        private static string neverOpen;
        private static bool showNever;

        private static bool Reevaluating => cooldownUntil > 0 && GameMain.gameTick < cooldownUntil;

        private static void TakeReviewSnapshot(IlsReport report)
        {
            reviewSug = report.RouteSuggestions.Where(x => x.Ready).ToList();
            reviewStale = report.StaleRoutes.Where(x => x.Ready).ToList();
            reviewWatching = report.RouteSuggestions.Count - reviewSug.Count;
            reviewTick = report.Tick;
            reviewData = GameMain.data;
        }

        /// <summary>The window closed: the next opening takes a fresh list, after a re-evaluation if routes changed.</summary>
        private static void OnClosed()
        {
            reviewSug = null;
            reviewStale = null;
            neverOpen = null;
            if (routesChanged && ReevaluateMinutes > 0)
            {
                cooldownUntil = GameMain.gameTick + (long)(ReevaluateMinutes * 3600);
            }
            routesChanged = false;
        }

        private static void DrawReevaluating()
        {
            double left = Math.Max(0, (cooldownUntil - GameMain.gameTick) / 3600.0);
            GUILayout.Space(10);
            GUILayout.Label(L.T("Re-evaluating logistics based on the routes you just changed", "正在根据你刚更改的航线重新评估物流"), title);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                L.T("Ships need time to settle into the new routes, so suggestions made now would be based on the old traffic. New suggestions in about {0:0} game minute(s).",
                    "运输船需要时间适应新航线，现在给出的建议会基于旧的运输情况。约 {0:0} 游戏分钟后给出新建议。"), Math.Ceiling(left)), wrap);
            GUILayout.Space(6);
            if (GUILayout.Button(L.T("Make suggestions now", "立即给出建议"), GUILayout.ExpandWidth(false)))
            {
                cooldownUntil = 0;
                reviewSug = null;
            }
            GUILayout.FlexibleSpace();
            DrawReviewFooter();
        }

        private static void DrawReviewFooter()
        {
            if (IlsActions.Dismissed.Count > 0 && GUILayout.Button(L.T($"Show dismissed suggestions again ({IlsActions.Dismissed.Count})", $"重新显示已忽略的建议（{IlsActions.Dismissed.Count}）"), GUILayout.ExpandWidth(false)))
            {
                IlsActions.Queue(() => IlsActions.Dismissed.Clear());
            }
        }

        private static string StarName(int starId) =>
            GameMain.galaxy?.StarById(starId)?.displayName ?? ("star " + starId);

        private static void NeverButton(string key)
        {
            if (GUILayout.Button(L.T("Never suggest...", "不再建议..."), neverOpen == key ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.ExpandWidth(false)))
            {
                neverOpen = neverOpen == key ? null : key;
            }
        }

        /// <summary>The choices under a card whose "Never suggest..." was clicked: each planet, its star system, the item.</summary>
        private static void DrawNeverChoices(string key, int[] planets, int item)
        {
            if (neverOpen != key)
            {
                return;
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(L.T("Never make route suggestions for:", "不再为以下对象建议航线："), small, GUILayout.ExpandWidth(false));
            foreach (int p in planets.Distinct())
            {
                string name = IlsCensus.PlanetName(p);
                if (GUILayout.Button(L.T($"planet {name}", $"星球 {name}"), GUILayout.ExpandWidth(false)))
                {
                    Never(IlsActions.NeverPlanets, p, L.T($"the planet {name}", $"星球 {name}"));
                }
            }
            foreach (int star in planets.Select(p => p / 100).Distinct())
            {
                string name = StarName(star);
                if (GUILayout.Button(L.T($"the {name} system", $"{name} 星系"), GUILayout.ExpandWidth(false)))
                {
                    Never(IlsActions.NeverStars, star, L.T($"the {name} system", $"{name} 星系"));
                }
            }
            string itemName = IlsCensus.ItemName(item);
            if (GUILayout.Button(L.T($"product {itemName}", $"产品 {itemName}"), GUILayout.ExpandWidth(false)))
            {
                Never(IlsActions.NeverItems, item, itemName);
            }
            if (GUILayout.Button(L.T("Cancel", "取消"), GUILayout.ExpandWidth(false)))
            {
                neverOpen = null;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static void Never(HashSet<int> set, int id, string what)
        {
            neverOpen = null;
            IlsActions.Queue(() =>
            {
                set.Add(id);
                // off the list at once, not at the next report
                reviewSug?.RemoveAll(x => IlsActions.NeverSuggest(x.ConsumerPlanet, x.ItemId));
                reviewStale?.RemoveAll(x => IlsActions.NeverSuggest(x.AstroA, x.ItemId) || IlsActions.NeverSuggest(x.AstroB, x.ItemId));
                IlsCensus.Latest?.RouteSuggestions.RemoveAll(x => IlsActions.NeverSuggest(x.ConsumerPlanet, x.ItemId));
                IlsCensus.Latest?.StaleRoutes.RemoveAll(x => IlsActions.NeverSuggest(x.AstroA, x.ItemId) || IlsActions.NeverSuggest(x.AstroB, x.ItemId));
                ShowResult(L.T($"Won't make route suggestions for {what} again (saved with the game). Undo it in the never-suggest list at the bottom.",
                    $"不再为 {what} 建议航线（随存档保存）。可在底部的“不再建议”列表中撤销。"));
            });
        }

        /// <summary>The never-suggest list, folded by default, with "Allow again" for each entry.</summary>
        private static void DrawNeverList()
        {
            int n = IlsActions.NeverCount;
            if (n == 0)
            {
                return;
            }
            GUILayout.Space(10);
            if (GUILayout.Button((showNever ? "▾ " : "▸ ") + L.T($"Never suggest for ({n})", $"不再建议（{n}）"), GUILayout.ExpandWidth(false)))
            {
                showNever = !showNever;
            }
            if (!showNever)
            {
                return;
            }
            NeverRows(IlsActions.NeverPlanets, p => L.T($"planet {IlsCensus.PlanetName(p)}", $"星球 {IlsCensus.PlanetName(p)}"));
            NeverRows(IlsActions.NeverStars, st => L.T($"the {StarName(st)} system", $"{StarName(st)} 星系"));
            NeverRows(IlsActions.NeverItems, i => L.T($"product {IlsCensus.ItemName(i)}", $"产品 {IlsCensus.ItemName(i)}"));
        }

        private static void NeverRows(HashSet<int> set, Func<int, string> label)
        {
            foreach (int id in set.ToList())
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(label(id), wrap, GUILayout.ExpandWidth(false));
                if (GUILayout.Button(L.T("Allow again", "重新允许"), GUILayout.ExpandWidth(false)))
                {
                    IlsActions.Queue(() => set.Remove(id));
                    ShowResult(L.T("Allowed again. Its suggestions come back after they hold for the usual time.", "已重新允许。其建议在照常保持一段时间后重新出现。"));
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
        }

        private static void DrawSuggestion(RouteSuggestion s)
        {
            string planet = IlsCensus.PlanetName(s.ConsumerPlanet), item = IlsCensus.ItemName(s.ItemId), cand = IlsCensus.PlanetName(s.Candidate);
            GUILayout.Label($"{planet}: {item}", GameSkin.Header);
            GUILayout.Label(L.T("Now from ", "目前来自 ") + string.Join(L.T(", ", "，"), s.Sources.Select(x => string.Format(CultureInfo.InvariantCulture, L.T("{0} {1:0.0} LY {2:0}%", "{0} {1:0.0} 光年 {2:0}%"), IlsCensus.PlanetName(x.PlanetId), x.Ly, x.SharePct)))
                + string.Format(CultureInfo.InvariantCulture, L.T(" (average {0:0.0} LY).", "（平均 {0:0.0} 光年）。"), s.CurrentLy), small);
            string sameStar = s.CandidateSameStar && s.CurrentMostlyOtherStars ? L.T(", in the same star system", "，位于同一星系") : "";
            GUILayout.Label(s.CandidateCollectors == s.CandidateStations
                ? string.Format(CultureInfo.InvariantCulture,
                    L.T("Nearer: {0}, {1:0.0} LY ({2}, {3:0}% full; your vessels fetch it){4}.", "更近：{0}，{1:0.0} 光年（{2}，{3:0}% 满；由你的运输船来取货）{4}。"),
                    cand, s.CandidateLy, IlsCensus.StationsText(s.CandidateStations, s.CandidateCollectors), s.CandidateFillPct, sameStar)
                : string.Format(CultureInfo.InvariantCulture,
                    L.T("Nearer: {0}, {1:0.0} LY ({2}, {3:0}% full, ships out or charging {4:0}% of the time){5}.", "更近：{0}，{1:0.0} 光年（{2}，{3:0}% 满，运输船外出或充电 {4:0}% 的时间）{5}。"),
                    cand, s.CandidateLy, IlsCensus.StationsText(s.CandidateStations, s.CandidateCollectors), s.CandidateFillPct, s.CandidateBusyPct, sameStar), wrap);
            double shorter = 100 * (1 - IlsCensus.RoundTripSeconds(s.CandidateLy) / IlsCensus.RoundTripSeconds(s.CurrentLy));
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                L.T("If all of it came from there: round trips about {0:0}% shorter, about {1:0.0} of the {2:0.0} ships on the way freed{3}.", "如果全部从那里获取：往返时间约缩短 {0:0}%，在途的 {2:0.0} 艘运输船中约 {1:0.0} 艘被释放{3}。"),
                shorter, s.ShipsFreed, s.ShipsInFlight,
                s.WarpersPerHour >= 1 ? string.Format(CultureInfo.InvariantCulture, L.T(", about {0:0} fewer warp trips an hour", "，每小时约少 {0:0} 次曲速航行"), s.WarpersPerHour) : ""), small);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L.T("Add route", "添加航线"), GUILayout.ExpandWidth(false)))
            {
                IlsActions.Queue(() =>
                {
                    int n = IlsActions.AddRoutes(s.ConsumerPlanet, new[] { s.Candidate }, s.ItemId);
                    IlsCensus.Latest?.RouteSuggestions.Remove(s);
                    reviewSug?.Remove(s);
                    routesChanged = true;
                    ShowResult(L.T($"{item} route {planet} <-> {cand} set up{(n == 0 ? " (it already existed)" : "")}. Give it about 10 minutes to take over.",
                        $"已设置 {item} 航线 {planet} <-> {cand}{(n == 0 ? "（已存在）" : "")}。约 10 分钟后生效。"));
                });
            }
            if (s.FartherRoutes.Count > 0)
            {
                string farther = string.Join(L.T(", ", "，"), s.FartherRoutes.Select(IlsCensus.PlanetName));
                ConfirmButton(L.T($"Replace ({s.FartherRoutes.Count} farther route{(s.FartherRoutes.Count == 1 ? "" : "s")})", $"替换（{s.FartherRoutes.Count} 条更远的航线）"), $"replace:{s.ConsumerPlanet}:{s.ItemId}",
                    L.T($"Add a {item} route {planet} <-> {cand} and switch off (not delete) {planet}'s {item} routes to {farther}? Those suppliers can still ship when nothing nearer can. Switch them back on with the button at the bottom.",
                        $"添加 {item} 航线 {planet} <-> {cand}，并关闭（不删除）{planet} 到 {farther} 的 {item} 航线？在更近的供应方无法发货时，这些供应方仍可发货。可用底部按钮重新开启。"),
                    L.T("Replace", "替换"),
                    () =>
                    {
                        var far = s.FartherRoutes.ToList();
                        IlsActions.Queue(() =>
                        {
                            int off = IlsActions.ReplaceRoutes(s.ConsumerPlanet, s.Candidate, s.ItemId, far);
                            IlsCensus.Latest?.RouteSuggestions.Remove(s);
                            reviewSug?.Remove(s);
                            routesChanged = true;
                            ShowResult(L.T($"{item} route {planet} <-> {cand} set up and {off} farther route{(off == 1 ? "" : "s")} switched off.", $"已设置 {item} 航线 {planet} <-> {cand}，并关闭 {off} 条更远的航线。"));
                        });
                    });
            }
            if (GUILayout.Button(L.T("Dismiss", "忽略"), GUILayout.ExpandWidth(false)))
            {
                IlsActions.Queue(() =>
                {
                    IlsActions.Dismissed.Add(IlsActions.DismissKey(s.ConsumerPlanet, s.ItemId, s.Candidate));
                    IlsCensus.Latest?.RouteSuggestions.Remove(s);
                    reviewSug?.Remove(s);
                    ShowResult(L.T($"Won't suggest {cand} for {planet}'s {item} again (saved with the game).", $"不再为 {planet} 的 {item} 建议 {cand}（随存档保存）。"));
                });
            }
            NeverButton("sug:" + s.ConsumerPlanet + ":" + s.ItemId);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            DrawNeverChoices("sug:" + s.ConsumerPlanet + ":" + s.ItemId, new[] { s.ConsumerPlanet }, s.ItemId);
        }

        // ---------------------------------------------------------------- supply tab

        private static int SuggestedTotal(List<SupplyRow> rows) => rows.Sum(r => r.SuggestedExtraIls);

        private static bool showNoIlsItems;

        private static void DrawSupplyItemList(IlsReport report)
        {
            GUILayout.BeginVertical(GUILayout.Width(210), GUILayout.ExpandHeight(true));
            GUILayout.Label(L.T("Items shipped by ILS", "星际物流运输的物品"), GameSkin.Header);
            supplyItemScroll = GUILayout.BeginScrollView(supplyItemScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            // items marked "don't suggest more ILS" leave the list, unless shown on purpose (to unmark them)
            int hiddenItems = report.Supply.Keys.Count(k => IlsActions.NoIlsItems.Contains(k));
            var items = report.Supply
                .Where(kv => showNoIlsItems || !IlsActions.NoIlsItems.Contains(kv.Key))
                .OrderBy(kv => IlsActions.NoIlsItems.Contains(kv.Key) ? 1 : 0)
                .ThenByDescending(kv => report.Shortages.Any(x => x.ItemId == kv.Key))
                                .ThenByDescending(kv => SuggestedTotal(kv.Value))
                .ThenByDescending(kv => kv.Value.Sum(r => double.IsNaN(r.ShippedPerMin) ? 0 : r.ShippedPerMin))
                .ToList();
            foreach (var kv in items)
            {
                int extra = SuggestedTotal(kv.Value);
                bool sel = kv.Key == selectedSupplyItem;
                string label = IlsCensus.ItemName(kv.Key) + (IlsActions.NoIlsItems.Contains(kv.Key) ? L.T(" (no more ILS)", "（不再增加站点）") : "") + L.T($"\n  {kv.Value.Count} planets", $"\n  {kv.Value.Count} 个星球") + (extra > 0 ? L.T($" · +{extra} ILS would help", $" · +{extra} 个站有帮助") : "");
                if (GUILayout.Button(label, sel ? listButtonSel : listButton))
                {
                    selectedSupplyItem = kv.Key;
                }
                if (extra > 0) Badge("");
            }
            GUILayout.EndScrollView();
            if (hiddenItems > 0)
            {
                showNoIlsItems = GameSkin.Toggle(showNoIlsItems, L.T($"Show \"no more ILS\" items ({hiddenItems})", $"显示“不再增加站点”的物品（{hiddenItems}）"), GUILayout.ExpandWidth(false));
            }
            GUILayout.EndVertical();
            if (!items.Any(kv => kv.Key == selectedSupplyItem) && items.Count > 0)
            {
                selectedSupplyItem = items[0].Key;
            }
        }

        private static void DrawSupplyTable(IlsReport report)
        {
            GUILayout.BeginVertical(GUILayout.ExpandHeight(true));
            if (!report.Supply.TryGetValue(selectedSupplyItem, out List<SupplyRow> rows))
            {
                GUILayout.Label(L.T("No item is shipped by ILS yet.", "还没有物品通过星际物流运输。"), wrap);
                GUILayout.EndVertical();
                return;
            }
            // Ask the game to count max production for these planets once per report, so the next report has it.
            if (capacityRequestedFor != report.Tick || capacityRequestedItem != selectedSupplyItem)
            {
                capacityRequestedFor = report.Tick;
                capacityRequestedItem = selectedSupplyItem;
                IlsCensus.RequestCapacity(selectedSupplyItem, rows.Select(r => r.PlanetId));
            }
            string name = IlsCensus.ItemName(selectedSupplyItem);
            GUILayout.Label(L.T($"{name}: supplier planets", $"{name}：供应星球"), GameSkin.Header);
            bool noIls = IlsActions.NoIlsItems.Contains(selectedSupplyItem);
            bool niv = GameSkin.Toggle(noIls, L.T($"Don't suggest more ILS for {name} (any planet)", $"不再建议为 {name} 增加站点（所有星球）"), GUILayout.ExpandWidth(false));
            if (niv != noIls)
            {
                if (niv) IlsActions.NoIlsItems.Add(selectedSupplyItem); else IlsActions.NoIlsItems.Remove(selectedSupplyItem);
                IlsCensus.Reapply(report); // at once, not at the next report
            }
            GUILayout.Label(L.T("Per minute, over the last game minute. \"Can export\" is the game's max production at your current research "
                + "(the Production stats figure, so it rises with Vein Utilization) minus what the planet uses itself. \"ILS can carry\" is an "
                + "estimate of the most its supply ILS can move: its vessels not busy with other items, full loads, at your current vessel "
                + "speed and its average shipping distance, plus what other planets' vessels fetch from it now. When it can export more than "
                + "its ILS can carry and its ILS are already 75%+ used, +ILS is how many more would carry it all; below 75%, demand is the limit, not its ILS. \"Ships out\" is how "
                + "often all its vessels are away; \"Charging\" how often idle vessels lack the energy for a ~10 LY warp trip.",
                "每分钟数值，基于最近一游戏分钟。“可运出”是按当前科技计算的游戏最大产能（即生产统计中的数值，随矿物利用提高）减去本星球自用。"
                + "“站点运力”是其供应站最多能运出的估算值：未被其他物品占用的运输船、满载、按当前运输船速度和平均运输距离，再加上其他星球运输船目前从这里取走的量。"
                + "当可运出量超过站点运力且站点运力已使用 75% 以上时，“+站”是运出全部所需增加的站数；低于 75% 时，限制在于需求而非站点。“船外出”是所有运输船都在外的时间占比；“充电”是空闲运输船能量不足以进行约 10 光年曲速航行的时间占比。"), small);

            float[] w = { 124, 50, 44, 58, 62, 74, 70, 84, 40 };
            string[] head = L.Zh
                ? new[] { "星球", "站数", "满度", "船外出", "充电", "可运出", "运出", "运力（估）", "+站" }
                : new[] { "Planet", "ILS", "Full", "Ships out", "Charging", "Can export", "Ships now", "Can carry (est.)", "+ILS" };
            GUILayout.BeginHorizontal();
            for (int i = 0; i < head.Length; i++) GUILayout.Label(head[i], title, GUILayout.Width(w[i]));
            GUILayout.EndHorizontal();
            supplyScroll = GUILayout.BeginScrollView(supplyScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUILayout.ExpandHeight(true));
            foreach (SupplyRow r in rows)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(IlsCensus.PlanetName(r.PlanetId), GUILayout.Width(w[0]));
                // ILS, or orbital collectors ("OC") on gas giants
                string ils = r.Collectors == 0 ? r.SupplyIls.ToString(CultureInfo.InvariantCulture)
                    : r.SupplyIls == 0 ? r.Collectors + L.T(" OC", " 采") : r.SupplyIls + "+" + r.Collectors + L.T(" OC", " 采");
                GUILayout.Label(ils, GUILayout.Width(w[1]));
                GUILayout.Label($"{r.FillPct:0}%", GUILayout.Width(w[2]));
                GUILayout.Label(double.IsNaN(r.AllShipsOutPct) ? "-" : $"{r.AllShipsOutPct:0}%", GUILayout.Width(w[3]));
                GUILayout.Label(double.IsNaN(r.ChargingPct) ? "-" : $"{r.ChargingPct:0}%", GUILayout.Width(w[4]));
                GUILayout.Label(double.IsNaN(r.CapacityPerMin) && double.IsNaN(r.ExportPerMin) ? L.T("counting", "统计中") : Num(r.ExportPerMin), GUILayout.Width(w[5]));
                GUILayout.Label(Num(r.ShippedPerMin), GUILayout.Width(w[6]));
                GUILayout.Label(double.IsNaN(r.CarryPerMin) ? "?" : Num(r.CarryPerMin), GUILayout.Width(w[7]));
                GUILayout.Label(r.SuggestedExtraIls > 0 ? "+" + r.SuggestedExtraIls : "", r.SuggestedExtraIls > 0 ? done : GUI.skin.label, GUILayout.Width(w[8]));
                GUILayout.EndHorizontal();
                bool near = r.SuggestedExtraIls > 0;
                GUILayout.Label("    " + r.Verdict, near ? warnSmall : small);
                bool marked = IlsActions.NoRoomPlanets.Contains(r.PlanetId);
                if (r.Limit == SupplyLimit.Ils || marked)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(16);
                    bool nv = GameSkin.Toggle(marked, L.T("No room for more ILS on this planet (stop suggesting them, for every item)", "此星球没有空间再放置星际物流站（不再建议，适用于所有物品）"), GUILayout.ExpandWidth(false));
                    GUILayout.EndHorizontal();
                    if (nv != marked)
                    {
                        if (nv) IlsActions.NoRoomPlanets.Add(r.PlanetId); else IlsActions.NoRoomPlanets.Remove(r.PlanetId);
                        IlsCensus.Reapply(report);
                    }
                }
            }
            GUILayout.EndScrollView();
            int total = SuggestedTotal(rows);
            GUILayout.Label(total > 0
                ? L.T($"{rows.Count(r => r.SuggestedExtraIls > 0)} planet(s) are near their ILS limit for {name}: {total} more supply ILS would let them ship all they can make.", $"{rows.Count(r => r.SuggestedExtraIls > 0)} 个星球的 {name} 接近站点运力上限：再增加 {total} 个供应站即可运出全部产能。")
                : L.T($"No {name} supplier is near its ILS limit: more ILS won't help now.", $"没有 {name} 供应星球接近站点运力上限：目前增加站点无济于事。"), wrap);
            GUILayout.EndVertical();
        }

        private static void DrawFooter()
        {
            GUILayout.BeginHorizontal();
            int ours = IlsActions.OurRoutes().Count;
            if (ours > 0)
            {
                ConfirmButton(L.T($"Remove routes added by Route Optimizer ({ours})", $"移除 Route Optimizer 添加的航线（{ours}）"), "routes",
                    L.T($"Remove the {ours} route{(ours == 1 ? "" : "s")} Route Optimizer created? Routes you made yourself are not touched.", $"移除 Route Optimizer 创建的 {ours} 条航线？你自己创建的航线不受影响。"),
                    L.T("Remove routes", "移除航线"), () => IlsActions.Queue(() =>
                    {
                        int n = IlsActions.RemoveOurRoutes();
                        ShowResult(L.T($"Removed {n} route(s) Route Optimizer had added. The list updates within a game minute.", $"已移除 Route Optimizer 添加的 {n} 条航线。列表将在一游戏分钟内更新。"));
                    }));
            }
            int locals = IlsActions.LocalChanges.Count;
            if (locals > 0)
            {
                ConfirmButton(L.T($"Undo local receive changes ({locals})", $"撤销本地接收更改（{locals}）"), "locals",
                    L.T($"Set the {locals} ILS slot{(locals == 1 ? "" : "s")} Route Optimizer changed back to their previous local setting?", $"将 Route Optimizer 修改的 {locals} 个栏位恢复为之前的本地设置？"),
                    L.T("Undo", "撤销"), () => IlsActions.Queue(() =>
                    {
                        int n = IlsActions.UndoLocalDemand();
                        ShowResult(L.T($"{n} ILS set back to their previous local setting.", $"已将 {n} 个站恢复为之前的本地设置。"));
                    }));
            }
            int off = IlsActions.DisabledRoutes.Count;
            if (off > 0)
            {
                ConfirmButton(L.T($"Switch routes back on ({off})", $"重新开启航线（{off}）"), "reenable",
                    L.T($"Switch back on the {off} route{(off == 1 ? "" : "s")} Route Optimizer switched off?", $"重新开启 Route Optimizer 关闭的 {off} 条航线？"),
                    L.T("Switch on", "开启"), () => IlsActions.Queue(() =>
                    {
                        int n = IlsActions.ReenableRoutes();
                        ShowResult(L.T($"{n} route(s) switched back on.", $"已重新开启 {n} 条航线。"));
                    }));
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(L.T("Close", "关闭"), GUILayout.Width(ButtonW(L.T("Close", "关闭")))))
            {
                open = false;
                OnClosed();
                ClearConfirm();
            }
            GUILayout.EndHorizontal();
        }

        /// <summary>A button that asks first: shows the question and Confirm/Cancel in place of the button.</summary>
        private static bool ConfirmButton(string label, object owner, string question, string yes, Action action)
        {
            if (confirmOwner != null && Equals(confirmOwner, owner))
            {
                GUILayout.BeginVertical();
                GUILayout.Label(confirmText, wrap);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(confirmButton, GUILayout.Width(ButtonW(confirmButton))))
                {
                    confirmAction?.Invoke();
                    ClearConfirm();
                }
                if (GUILayout.Button(L.T("Cancel", "取消"), GUILayout.Width(ButtonW(L.T("Cancel", "取消")))))
                {
                    ClearConfirm();
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return false;
            }
            if (GUILayout.Button(label, GUILayout.ExpandWidth(false)))
            {
                confirmOwner = owner;
                confirmText = question;
                confirmButton = yes;
                confirmAction = action;
                return true;
            }
            return false;
        }

        private static void ClearConfirm()
        {
            confirmOwner = null;
            confirmText = null;
            confirmAction = null;
            confirmButton = null;
        }

        private static string Num(double v) => double.IsNaN(v) ? "?" : v.ToString("N0", CultureInfo.InvariantCulture);
    }
}
