using System;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using crecheng.DSPModSave;
using HarmonyLib;
using UnityEngine;

namespace RouteOptimizer
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("crecheng.DSPModSave")]
    [BepInProcess("DSPGAME.exe")]
    public class Plugin : BaseUnityPlugin, IModCanSave
    {
        public const string Guid = "buffylvr.dsp.routeoptimizer";
        public const string Name = "Route Optimizer";
        public const string Version = "1.3.0";
        private const string ZhNote = "\n（中文由 AI 语言模型生成，作者不懂中文。）";

        internal static ManualLogSource Log;
        internal static float UiScale = 1f;
        private static Plugin instance;

        private ConfigEntry<KeyboardShortcut> hotkey;
        private ConfigEntry<float> uiScale;
        private ConfigEntry<bool> monitor;
        private ConfigEntry<float> windowSeconds;
        private ConfigEntry<int> volumePercent;
        private ConfigEntry<bool> playWithSoundOff;
        private ConfigEntry<bool> useCurrentSpeed;
        private ConfigEntry<float> reevaluateMinutes;
        private ConfigEntry<string> noticePosition;
        private ConfigEntry<float> newSlotGrace;
        private Harmony harmony;

        // set on load when the save has no Route Optimizer data: look for the old ILS advisor data once the game runs
        private static bool migrationPending;

        private void Awake()
        {
            Log = Logger;
            instance = this;
            hotkey = Config.Bind("UI", "WindowHotkey", new KeyboardShortcut(KeyCode.I, KeyCode.LeftControl, KeyCode.LeftShift),
                "Opens/closes the Route Optimizer window (ILS shortages, supply planets, route review).\n"
                + "打开/关闭航线优化器窗口（星际物流短缺、供应星球、航线检查）。" + ZhNote);
            uiScale = Config.Bind("UI", "Scale", 1f, "Scale of the window and the shortage notice.\n窗口和短缺提示的缩放比例。" + ZhNote);
            noticePosition = Config.Bind("UI", "NoticePosition", "",
                "Where the ILS shortage notice sits: its centre across and its top down the screen, as fractions (0 to 1). "
                + "Set by dragging the notice in game; double-click the notice to put it back. Empty: top centre, below Dashboard Alarms' banner.\n"
                + "星际物流短缺提示的位置：其水平中心与顶部在屏幕上的比例（0 到 1）。在游戏中拖动提示即可设置；双击提示可恢复默认。留空：屏幕顶部居中，位于 Dashboard Alarms 横幅下方。" + ZhNote);
            monitor = Config.Bind("ILS", "Enabled", true,
                "Watch interstellar logistics: which items' ILS run dry, why, and what would help. Reads every ILS once a second (game time).\n"
                + "监视星际物流：哪些物品的星际物流站会断供、原因以及解决办法。每秒（游戏时间）读取一次所有星际物流站。" + ZhNote);
            newSlotGrace = Config.Bind("ILS", "NewIlsGraceMinutes", 10f,
                "Game minutes a new ILS demand slot (newly built, or newly set to an item) is left out of shortages and the alarm, "
                + "so a planet just pasted from a blueprint can fill up first. ILS already there when a save loads count at once. 0 = no wait.\n"
                + "新的星际物流站需求栏位（新建造或新设置物品）在多少游戏分钟内不计入短缺和警报，让刚粘贴蓝图的星球先补货。读档时已存在的站会立即计入。0 = 不等待。" + ZhNote);
            windowSeconds = Config.Bind("ILS", "WindowSeconds", 60f,
                "Length of one measuring window in game seconds. Results and the shortage alarm update once per window. Minimum 20.\n"
                + "一个测量周期的长度（游戏秒）。结果和短缺警报每个周期更新一次。最小 20。" + ZhNote);
            volumePercent = Config.Bind("Sound", "AlarmVolumePercent", 50,
                new ConfigDescription("Volume of the ILS shortage alarm sound in percent.\n星际物流短缺警报的音量（百分比）。" + ZhNote,
                    new AcceptableValueRange<int>(0, 100)));
            playWithSoundOff = Config.Bind("Sound", "PlayWithSoundOff", true,
                "true: the alarm plays at AlarmVolumePercent even when the game's master or sound effects volume is down or off. "
                + "false: it follows the game's Game Master x Sound Effects volume.\n"
                + "true：即使游戏主音量或音效音量调低或关闭，警报仍按 AlarmVolumePercent 播放。false：跟随游戏 主音量 x 音效音量。" + ZhNote);
            useCurrentSpeed = Config.Bind("RouteReview", "UseCurrentVesselSpeed", true,
                "Route review estimates (ships freed, warp trips saved) use your current vessel and warp speed from the Logistics Carrier Engine research. "
                + "false: use the round-trip times measured at Logistics Carrier Engine level 84 (vessel speed 25,500 m/s). Also a checkbox in the Route review tab.\n"
                + "航线检查的估算（释放的运输船、节省的曲速航行）使用你当前由运输船引擎（Logistics Carrier Engine）研究决定的运输船速度和曲速。"
                + "false：使用在运输船引擎 84 级（运输船速度 25,500 米/秒）下实测的往返时间。也可在“航线检查”标签页中勾选。" + ZhNote);
            reevaluateMinutes = Config.Bind("RouteReview", "ReevaluateMinutes", 15f,
                "After you add, replace or switch off routes and close the window, the Route review tab waits this many game minutes for the ships to settle "
                + "before it suggests again (a \"Make suggestions now\" button skips the wait). 0: no wait.\n"
                + "在你添加、替换或关闭航线并关闭窗口后，“航线检查”标签页会等待这么多游戏分钟，让运输船适应后再给出建议（“立即给出建议”按钮可跳过等待）。0：不等待。" + ZhNote);
            IlsCensus.ReportReady += IlsAlarm.Evaluate;
            ApplyConfig();
            Config.SettingChanged += (_, __) => ApplyConfig();
            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Patches));
            harmony.PatchAll(typeof(EscapeClose));
            Log.LogInfo($"{Name} {Version} loaded");
        }

        private void ApplyConfig()
        {
            UiScale = Mathf.Clamp(uiScale.Value, 0.5f, 3f);
            IlsCensus.Enabled = monitor.Value;
            IlsCensus.WindowTicks = (int)(Mathf.Max(20f, windowSeconds.Value) * 60);
            Sound.Volume = Mathf.Clamp(volumePercent.Value, 0, 100) / 100f;
            Sound.PlayWithSoundOff = playWithSoundOff.Value;
            IlsCensus.UseCurrentVesselSpeed = useCurrentSpeed.Value;
            IlsWindow.ReevaluateMinutes = Mathf.Max(0f, reevaluateMinutes.Value);
            IlsCensus.NewSlotGraceMinutes = Mathf.Max(0f, newSlotGrace.Value);
            IlsWindow.NoticeFx = IlsWindow.NoticeFy = float.NaN;
            string[] xy = (noticePosition.Value ?? "").Split(',');
            if (xy.Length == 2
                && float.TryParse(xy[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float fx)
                && float.TryParse(xy[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float fy))
            {
                IlsWindow.NoticeFx = Mathf.Clamp01(fx);
                IlsWindow.NoticeFy = Mathf.Clamp01(fy);
            }
        }

        /// <summary>The dragged notice position (NaN, NaN = automatic): saved to the config file.</summary>
        internal static void SaveNoticePosition(float fx, float fy)
        {
            IlsWindow.NoticeFx = fx;
            IlsWindow.NoticeFy = fy;
            string v = float.IsNaN(fx) || float.IsNaN(fy) ? "" : string.Format(CultureInfo.InvariantCulture, "{0:0.####},{1:0.####}", fx, fy);
            if (instance != null && instance.noticePosition.Value != v)
            {
                instance.noticePosition.Value = v;
            }
        }

        /// <summary>The Route review checkbox: saved to the config file.</summary>
        internal static void SetUseCurrentVesselSpeed(bool on)
        {
            IlsCensus.UseCurrentVesselSpeed = on;
            if (instance != null && instance.useCurrentSpeed.Value != on)
            {
                instance.useCurrentSpeed.Value = on;
            }
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
        }

        private void Update()
        {
            try
            {
                if (hotkey.Value.IsDown() && GameMain.isRunning && !VFInput.inputing && IlsCensus.Enabled)
                {
                    IlsWindow.Toggle();
                }
                if (migrationPending && GameMain.isRunning)
                {
                    migrationPending = false;
                    TakeOverLegacyData();
                }
                IlsCensus.Tick();
                IlsActions.RunPending();
                InputBlocker.Sync(IlsWindow.ActiveRects(), UiScale);
            }
            catch (Exception e)
            {
                Log.LogError("Route Optimizer tick failed: " + e);
            }
        }

        private void OnGUI()
        {
            try
            {
                IlsWindow.DrawRoot();
            }
            catch (Exception e)
            {
                Log.LogError("Route Optimizer UI failed: " + e);
            }
        }

        // ---------------------------------------------------------------- DSPModSave

        public void Export(BinaryWriter w) => SaveData.Write(w);

        public void Import(BinaryReader r)
        {
            ResetRuntime();
            SaveData.Read(r);
            migrationPending = false;
        }

        public void IntoOtherSave()
        {
            // new game, or a save without our data (maybe one with the old ILS advisor data in Dashboard Alarms)
            ResetRuntime();
            IlsAlarm.ResetSettings();
            IlsActions.ClearSaved();
            migrationPending = true;
        }

        private static void ResetRuntime()
        {
            IlsCensus.Reset();
            IlsAlarm.ResetRuntime();
            IlsWindow.Reset();
        }

        /// <summary>
        /// The ILS advisor started inside Dashboard Alarms (1.1.0 test builds), which saved its settings, undo lists and
        /// dismissed suggestions in its own save data. Take them over once, if Dashboard Alarms kept them for us.
        /// </summary>
        private static void TakeOverLegacyData()
        {
            byte[] legacy = DashboardAlarmsLink.TakeLegacyIlsData();
            if (legacy == null || legacy.Length == 0)
            {
                return;
            }
            try
            {
                using (var r = new BinaryReader(new MemoryStream(legacy)))
                {
                    SaveData.ReadLegacy(r);
                }
                Log.LogInfo($"Took over the ILS advisor settings saved by Dashboard Alarms ({IlsActions.LocalChanges.Count} local change(s), {IlsActions.DisabledRoutes.Count} switched-off route(s), {IlsActions.Dismissed.Count} dismissed suggestion(s))");
            }
            catch (Exception e)
            {
                IlsAlarm.ResetSettings();
                IlsActions.ClearSaved();
                Log.LogWarning("Could not read the ILS advisor data saved by Dashboard Alarms: " + e.Message);
            }
        }
    }

    /// <summary>Route Optimizer's save data (container version 1): the shortage alarm settings, then the actions' undo lists.</summary>
    public static class SaveData
    {
        public static void Write(BinaryWriter w)
        {
            w.Write(1);
            IlsAlarm.Write(w);
            IlsActions.Write(w);
        }

        public static void Read(BinaryReader r)
        {
            int version = r.ReadInt32();
            _ = version;
            IlsAlarm.Read(r);
            IlsActions.Read(r);
        }

        /// <summary>The block Dashboard Alarms 1.1.0 test builds wrote after their alarms (same formats, no container header).</summary>
        public static void ReadLegacy(BinaryReader r)
        {
            IlsAlarm.Read(r);
            IlsActions.Read(r);
        }
    }
}
