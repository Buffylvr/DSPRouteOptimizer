using System;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;

namespace RouteOptimizer
{
    /// <summary>
    /// Optional link to the author's Dashboard Alarms mod (found by reflection, no dependency): when it is installed,
    /// the window gets a "Dashboard alarms" tab with its alarm list, and the shortage notice sits below its banner.
    /// </summary>
    internal static class DashboardAlarmsLink
    {
        private const string Guid = "buffylvr.dsp.dashboardalarms";
        private static bool looked;
        private static Type api;
        private static Func<int> alarmCount;
        private static Func<float> bannerBottom;
        private static Func<Vector2, float, Vector2> drawRows;
        private static Func<byte[]> takeLegacy;

        public static bool Present
        {
            get
            {
                Find();
                return drawRows != null && alarmCount != null;
            }
        }

        public static int AlarmCount => Call(alarmCount, 0);

        public static float BannerBottomPixels => Call(bannerBottom, 0f);

        /// <summary>Old ILS advisor data from a save made by a Dashboard Alarms 1.1.0 test build, or null.</summary>
        public static byte[] TakeLegacyIlsData() => Call(takeLegacy, null);

        public static Vector2 DrawAlarmRows(Vector2 scroll, float height)
        {
            if (!Present)
            {
                return scroll;
            }
            try
            {
                return drawRows(scroll, height);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("Dashboard Alarms link: " + e.Message);
                drawRows = null;
                return scroll;
            }
        }

        private static T Call<T>(Func<T> f, T fallback)
        {
            Find();
            if (f == null)
            {
                return fallback;
            }
            try
            {
                return f();
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("Dashboard Alarms link: " + e.Message);
                return fallback;
            }
        }

        private static void Find()
        {
            if (looked)
            {
                return;
            }
            looked = true;
            try
            {
                if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || info.Instance == null)
                {
                    return;
                }
                api = info.Instance.GetType().Assembly.GetType("DashboardAlarms.Api");
                if (api == null)
                {
                    return; // an older Dashboard Alarms without the API
                }
                alarmCount = Getter<int>("AlarmCount");
                bannerBottom = Getter<float>("BannerBottomPixels");
                MethodInfo rows = api.GetMethod("DrawAlarmRows", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vector2), typeof(float) }, null);
                if (rows != null)
                {
                    drawRows = (Func<Vector2, float, Vector2>)Delegate.CreateDelegate(typeof(Func<Vector2, float, Vector2>), rows);
                }
                MethodInfo legacy = api.GetMethod("TakeLegacyIlsData", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (legacy != null)
                {
                    takeLegacy = (Func<byte[]>)Delegate.CreateDelegate(typeof(Func<byte[]>), legacy);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("Dashboard Alarms link: " + e.Message);
            }
        }

        private static Func<T> Getter<T>(string property)
        {
            MethodInfo m = api.GetProperty(property, BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
            return m == null ? null : (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), m);
        }
    }
}
