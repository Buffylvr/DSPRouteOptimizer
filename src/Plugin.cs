using System;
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
        public const string Version = "1.0.0";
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
            monitor = Config.Bind("ILS", "Enabled", true,
                "Watch interstellar logistics: which items' ILS run dry, why, and what would help. Reads every ILS once a second (game time).\n"
                + "监视星际物流：哪些物品的星际物流站会断供、原因以及解决办法。每秒（游戏时间）读取一次所有星际物流站。" + ZhNote);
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
            IlsCensus.ReportReady += IlsAlarm.Evaluate;
            ApplyConfig();
            Config.SettingChanged += (_, __) => ApplyConfig();
            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Patches));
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
