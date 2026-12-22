using System;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using Valve.VR;

namespace ValheimVR
{
    /// <summary>
    /// GPU-led adaptive distance controller.
    ///
    /// V2 changes:
    /// - Does not use raw application frame time, so SteamVR half-rate pacing cannot trap quality at minimum.
    /// - Ignores menus, loading spikes, scene/player transitions and invalid/extreme samples.
    /// - Never writes to Plugin.LodBias.Value or Plugin.ShadowDistance.Value.
    /// - Only supplies temporary effective values to VRManager through VRManager_AdaptiveDistance.cs.
    /// </summary>
    internal static class AdaptiveDistance
    {
        static ConfigFile config;
        static ConfigEntry<bool> enabled;
        static ConfigEntry<float> minQuality;
        static ConfigEntry<float> minShadowDistance;
        static ConfigEntry<float> gpuTargetFraction;
        static ConfigEntry<float> gpuHoldFraction;
        static ConfigEntry<float> smoothingSeconds;
        static ConfigEntry<float> dropDelay;
        static ConfigEntry<float> raiseDelay;
        static ConfigEntry<float> dropSpeed;
        static ConfigEntry<float> raiseSpeed;
        static ConfigEntry<float> transitionFreezeSeconds;
        static ConfigEntry<bool> logState;

        static bool initialized;
        static float hmdHz = 80f;
        static float quality = 1f;
        static float desiredQuality = 1f;
        static float smoothedGpuMs;
        static float badFor;
        static float goodFor;
        static float freezeUntil;
        static float logTimer;
        static Player lastPlayer;
        static string state = "STARTING";

        public static float Quality { get { Initialize(); return quality; } }
        public static float SmoothedGpuMs { get { return smoothedGpuMs; } }
        public static float BudgetMs { get { return 1000f / Mathf.Max(1f, hmdHz); } }

        static void Initialize()
        {
            if (initialized) return;
            initialized = true;

            config = new ConfigFile(
                System.IO.Path.Combine(Paths.ConfigPath, "local.valheimvr.adaptive.cfg"), true);

            enabled = config.Bind("Adaptive Distance", "Enabled", true,
                "Dynamically reduce headset LOD and shadow distance when SteamVR GPU time is high.");
            minQuality = config.Bind("Adaptive Distance", "MinQuality", 0.55f,
                "Lowest adaptive quality. This multiplies the configured LodBias; 0.55 keeps more distance detail than the V1 default of 0.45.");
            minShadowDistance = config.Bind("Adaptive Distance", "MinShadowDistance", 25f,
                "Lowest headset shadow distance in metres.");
            gpuTargetFraction = config.Bind("Adaptive Distance", "GpuTargetFraction", 0.82f,
                "GPU target as a fraction of the HMD budget. At 80 Hz, 0.82 is 10.25 ms.");
            gpuHoldFraction = config.Bind("Adaptive Distance", "GpuHoldFraction", 0.72f,
                "Below this fraction of the HMD budget, quality may recover after RaiseDelay. At 80 Hz, 0.72 is 9.0 ms.");
            smoothingSeconds = config.Bind("Adaptive Distance", "SmoothingSeconds", 1.5f,
                "Exponential smoothing time for valid GPU measurements.");
            dropDelay = config.Bind("Adaptive Distance", "DropDelay", 1.0f,
                "Seconds above the GPU target before reducing distance detail.");
            raiseDelay = config.Bind("Adaptive Distance", "RaiseDelay", 6.0f,
                "Seconds below the recovery threshold before restoring distance detail.");
            dropSpeed = config.Bind("Adaptive Distance", "DropSpeed", 0.22f,
                "Maximum quality reduction per second.");
            raiseSpeed = config.Bind("Adaptive Distance", "RaiseSpeed", 0.045f,
                "Maximum quality restoration per second.");
            transitionFreezeSeconds = config.Bind("Adaptive Distance", "TransitionFreezeSeconds", 8f,
                "Freeze adaptation after the local player appears/disappears or changes, to ignore loading and teleport-like transients.");
            logState = config.Bind("Adaptive Distance", "LogState", true,
                "With [Debug] PerfLog on: also log adaptive quality and effective distance settings every 10 seconds.");

            try
            {
                var error = ETrackedPropertyError.TrackedProp_Success;
                float detected = OpenVR.System.GetFloatTrackedDeviceProperty(
                    OpenVR.k_unTrackedDeviceIndex_Hmd,
                    ETrackedDeviceProperty.Prop_DisplayFrequency_Float,
                    ref error);
                if (error == ETrackedPropertyError.TrackedProp_Success && detected > 0f)
                    hmdHz = detected;
            }
            catch { hmdHz = 80f; }

            Plugin.Log.LogDebug("Adaptive distance V2 initialized: GPU-led, " +
                hmdHz.ToString("F0") + " Hz, target " +
                (BudgetMs * gpuTargetFraction.Value).ToString("F1") + " ms.");
        }

        /// <summary>Called once from the VRManager.Tick prefix.</summary>
        public static void Update()
        {
            Initialize();
            if (!enabled.Value) { quality = 1f; state = "DISABLED"; return; }

            float now = Time.realtimeSinceStartup;
            float dt = Time.unscaledDeltaTime;
            Player player = Player.m_localPlayer;

            if (player != lastPlayer)
            {
                lastPlayer = player;
                freezeUntil = now + Mathf.Max(0f, transitionFreezeSeconds.Value);
                smoothedGpuMs = 0f;
                badFor = goodFor = 0f;
                state = player == null ? "MENU" : "WARMING UP";
            }

            // Menus/loading scenes always use the configured maximum quality and do not train the controller.
            if (player == null)
            {
                quality = Mathf.MoveTowards(quality, 1f, Mathf.Max(0.01f, raiseSpeed.Value) * Mathf.Clamp(dt, 0f, 0.05f));
                desiredQuality = 1f;
                LogIfDue();
                return;
            }

            // Ignore hitches and the transition window. A 100+ ms loading frame must not poison smoothing.
            if (now < freezeUntil || dt <= 0f || dt > 0.10f)
            {
                state = "FROZEN";
                LogIfDue();
                return;
            }

            float gpuMs;
            if (!TryReadGpuMs(out gpuMs) || gpuMs <= 0f || gpuMs > 50f)
            {
                state = "NO GPU SAMPLE";
                LogIfDue();
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0.001f, 0.05f);
            float alpha = 1f - Mathf.Exp(-safeDt / Mathf.Max(0.10f, smoothingSeconds.Value));
            smoothedGpuMs = smoothedGpuMs <= 0f ? gpuMs : Mathf.Lerp(smoothedGpuMs, gpuMs, alpha);

            float budget = BudgetMs;
            float target = budget * Mathf.Clamp(gpuTargetFraction.Value, 0.50f, 0.98f);
            float recoverBelow = budget * Mathf.Clamp(gpuHoldFraction.Value, 0.40f, gpuTargetFraction.Value - 0.02f);
            float minQ = Mathf.Clamp(minQuality.Value, 0.30f, 1f);

            // Map target..110% of budget to quality 1..minQ. Below target, hold/recover; never use paced frame time.
            float pressure = Mathf.InverseLerp(target, budget * 1.10f, smoothedGpuMs);
            desiredQuality = Mathf.Lerp(1f, minQ, pressure);

            if (smoothedGpuMs > target && desiredQuality < quality - 0.01f)
            {
                badFor += safeDt;
                goodFor = 0f;
                state = badFor >= dropDelay.Value ? "REDUCING" : "WAITING TO REDUCE";
                if (badFor >= Mathf.Max(0f, dropDelay.Value))
                    quality = Mathf.MoveTowards(quality, desiredQuality, Mathf.Max(0.01f, dropSpeed.Value) * safeDt);
            }
            else if (smoothedGpuMs < recoverBelow && quality < 0.995f)
            {
                goodFor += safeDt;
                badFor = 0f;
                desiredQuality = 1f;
                state = goodFor >= raiseDelay.Value ? "RESTORING" : "WAITING TO RESTORE";
                if (goodFor >= Mathf.Max(0f, raiseDelay.Value))
                    quality = Mathf.MoveTowards(quality, 1f, Mathf.Max(0.005f, raiseSpeed.Value) * safeDt);
            }
            else
            {
                badFor = Mathf.Max(0f, badFor - safeDt);
                goodFor = Mathf.Max(0f, goodFor - safeDt);
                desiredQuality = quality;
                state = "HOLDING";
            }

            quality = Mathf.Clamp(quality, minQ, 1f);
            LogIfDue();
        }

        static bool TryReadGpuMs(out float gpuMs)
        {
            gpuMs = 0f;
            try
            {
                var timing = new Compositor_FrameTiming
                {
                    m_nSize = (uint)Marshal.SizeOf(typeof(Compositor_FrameTiming))
                };
                if (!OpenVR.Compositor.GetFrameTiming(ref timing, 0)) return false;
                gpuMs = timing.m_flPreSubmitGpuMs + timing.m_flPostSubmitGpuMs;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Effective multiplier used instead of Plugin.LodBias.Value inside VRManager.Tick.</summary>
        public static float EffectiveLodBias(float configured)
        {
            Initialize();
            if (!enabled.Value || Player.m_localPlayer == null || configured <= 0f) return configured;
            return configured * quality;
        }

        /// <summary>Effective distance used instead of Plugin.ShadowDistance.Value inside VRManager.Tick.</summary>
        public static float EffectiveShadowDistance(float configured)
        {
            Initialize();
            if (!enabled.Value || Player.m_localPlayer == null) return configured;

            // Configured 0 means "use game setting". Use the actual game distance as the adaptive maximum.
            float maximum = configured > 0f ? configured : QualitySettings.shadowDistance;
            if (maximum <= 0f) return configured;
            float minimum = Mathf.Min(Mathf.Max(0f, minShadowDistance.Value), maximum);
            return Mathf.Lerp(minimum, maximum, quality);
        }

        static void LogIfDue()
        {
            if (!logState.Value || !Plugin.PerfLog.Value) return;
            logTimer += Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.10f);
            if (logTimer < 10f) return;
            logTimer = 0f;

            float configuredLod = Plugin.LodBias != null ? Plugin.LodBias.Value : 1f;
            float configuredShadow = Plugin.ShadowDistance != null ? Plugin.ShadowDistance.Value : 0f;
            Plugin.Log.LogInfo("Adaptive distance V2: quality " + quality.ToString("F2") +
                " (target " + desiredQuality.ToString("F2") + ")" +
                ", LOD x" + EffectiveLodBias(configuredLod).ToString("F2") +
                ", shadow " + EffectiveShadowDistance(configuredShadow).ToString("F0") + " m" +
                ", GPU " + smoothedGpuMs.ToString("F1") + "/" +
                (BudgetMs * gpuTargetFraction.Value).ToString("F1") + " ms" +
                ", " + state + ".");
        }
    }
}
