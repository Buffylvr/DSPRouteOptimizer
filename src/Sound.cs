using System;
using UnityEngine;

namespace RouteOptimizer
{
    /// <summary>
    /// Plays one of the game's sounds through the mod's own 2D AudioSource (the same way Dashboard Alarms does).
    /// The game's own VFAudio scales by the Sound Effects slider, so players who turn effects off would never hear
    /// the alarm; this uses Volume x (optionally) the game's master x effects volume instead.
    /// </summary>
    internal static class Sound
    {
        public const string Default = "warning-popup-1";

        /// <summary>0..1 (config Sound.AlarmVolumePercent / 100).</summary>
        public static float Volume = 0.5f;
        /// <summary>Play even when the game's master or effects volume is down or off.</summary>
        public static bool PlayWithSoundOff = true;

        private static AudioSource source;

        public static void Play(string name)
        {
            try
            {
                AudioProto proto = LDB.audios[string.IsNullOrEmpty(name) ? Default : name];
                if (proto == null)
                {
                    return;
                }
                if (proto.audioClip == null)
                {
                    proto.Preload();
                }
                AudioClip clip = proto.audioClip;
                if (clip == null)
                {
                    return;
                }
                float game = PlayWithSoundOff ? 1f : Mathf.Clamp01(VFAudio.audioVolume) * Mathf.Clamp01(VFAudio.soundVolume);
                EnsureSource().PlayOneShot(clip, Mathf.Clamp01(Volume) * game * (proto.Volume > 0 ? proto.Volume : 1f));
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"Could not play sound '{name}': {e.GetType().Name}: {e.Message}");
            }
        }

        private static AudioSource EnsureSource()
        {
            if (source != null)
            {
                return source;
            }
            var go = new GameObject("RouteOptimizer.Audio");
            UnityEngine.Object.DontDestroyOnLoad(go);
            source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.bypassEffects = true;
            source.bypassListenerEffects = true;
            source.bypassReverbZones = true;
            source.priority = 0;
            return source;
        }
    }
}
