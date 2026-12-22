using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using Valve.VR;

namespace ValheimVR
{
    /// <summary>
    /// Getting frames to SteamVR. Two paths, picked automatically from Unity's threading mode:
    ///
    ///  Direct (Steam launch option -force-gfx-direct): Unity renders on the main thread, so we WaitGetPoses and
    ///    Submit from the main thread. Simple and safe, but the main thread does all the GL work (slow).
    ///
    ///  Multithreaded (no -force-gfx-direct): Unity's render thread owns the GL context, so Submit and WaitGetPoses
    ///    must run there. We queue them with GL.IssuePluginEvent using a managed callback. The main thread renders
    ///    with predicted poses and passes the exact head pose it used (Submit_TextureWithPose), so reprojection is correct.
    /// </summary>
    internal static unsafe class VRSubmit
    {
        public static bool RenderThread { get; private set; }
        public static string Mode { get; private set; } = "?";

        static readonly IntPtr[] tex = new IntPtr[2];
        static ETextureType texType;
        static VRTextureBounds_t bounds;

        // Head pose per queued frame (the render thread runs up to a frame or two behind the main thread).
        const int Slots = 8;
        const int EvSubmitBase = 0x56520000, EvWaitGetPoses = 0x56521000;
        static readonly HmdMatrix34_t[] slotPose = new HmdMatrix34_t[Slots];
        static int nextSlot;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void RenderEventFn(int eventId);
        static RenderEventFn callback;     // must stay referenced or the GC frees the thunk
        static IntPtr callbackPtr;

        static readonly TrackedDevicePose_t[] rtPoses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        static readonly TrackedDevicePose_t[] rtGamePoses = new TrackedDevicePose_t[0];
        static volatile int rtErrors;
        static volatile string rtLastError;
        static volatile int rtSubmitErrors;
        static int loggedErrors;

        static float frameSeconds = 1f / 90f, vsyncToPhotons = 0.011f;

        public static void Init(RenderTexture left, RenderTexture right, ETextureType type, VRTextureBounds_t texBounds, float hmdHz)
        {
            // Cache native pointers once: GetNativeTexturePtr syncs with the render thread.
            tex[0] = left.GetNativeTexturePtr();
            tex[1] = right.GetNativeTexturePtr();
            texType = type;
            bounds = texBounds;
            if (hmdHz > 0f) frameSeconds = 1f / hmdHz;
            var e = ETrackedPropertyError.TrackedProp_Success;
            float p = OpenVR.System.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_SecondsFromVsyncToPhotons_Float, ref e);
            if (e == ETrackedPropertyError.TrackedProp_Success && p > 0f) vsyncToPhotons = p;

            var mode = SystemInfo.renderingThreadingMode;
            RenderThread = mode != RenderingThreadingMode.Direct && mode != RenderingThreadingMode.SingleThreaded;
            Mode = mode.ToString();
            if (RenderThread)
            {
                callback = OnRenderEvent;
                callbackPtr = Marshal.GetFunctionPointerForDelegate(callback);
            }
            Plugin.Log.LogInfo("Unity rendering threading mode: " + mode + " -> " +
                (RenderThread ? "submitting from the render thread." : "submitting from the main thread. (Remove -force-gfx-direct from the Steam launch options for better performance.)"));
        }

        /// <summary>Poses for this frame. Direct mode blocks in WaitGetPoses (paces the game to the HMD).</summary>
        public static void GetPoses(TrackedDevicePose_t[] poses, TrackedDevicePose_t[] gamePoses)
        {
            if (!RenderThread)
            {
                OpenVR.Compositor.WaitGetPoses(poses, gamePoses);
                return;
            }
            // Render-thread mode: WaitGetPoses runs on the render thread; predict for when this frame reaches the display
            // (rest of this vsync interval + one frame of render-thread latency + scan-out).
            float sinceVsync = 0f; ulong frameCounter = 0;
            OpenVR.System.GetTimeSinceLastVsync(ref sinceVsync, ref frameCounter);
            float predict = Mathf.Clamp(2f * frameSeconds - sinceVsync, 0f, 0.1f) + vsyncToPhotons;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, predict, poses);
        }

        /// <summary>Call once per frame after both eyes were rendered (end of frame).</summary>
        public static void SubmitFrame(HmdMatrix34_t headPoseUsed)
        {
            if (RenderThread)
            {
                int s = nextSlot; nextSlot = (s + 1) % Slots;
                slotPose[s] = headPoseUsed;
                GL.IssuePluginEvent(callbackPtr, EvSubmitBase + s);
                GL.IssuePluginEvent(callbackPtr, EvWaitGetPoses);
                ReportRenderThreadErrors();
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                var t = new Texture_t { handle = tex[i], eType = texType, eColorSpace = EColorSpace.Auto };
                var b = bounds;
                var err = OpenVR.Compositor.Submit(i == 0 ? EVREye.Eye_Left : EVREye.Eye_Right, ref t, ref b, EVRSubmitFlags.Submit_Default);
                if (err != EVRCompositorError.None && Time.frameCount % 300 == 0) Plugin.Log.LogWarning("Submit: " + err);
            }
        }

        // Runs on Unity's render thread. No Unity API here, and never let an exception escape into native code.
        static void OnRenderEvent(int id)
        {
            System.Threading.Interlocked.Increment(ref inCallback);   // before reading 'stopped', see Stop()
            try
            {
                if (stopped) return;
                if (id >= EvSubmitBase && id < EvSubmitBase + Slots)
                {
                    var pose = slotPose[id - EvSubmitBase];
                    for (int i = 0; i < 2; i++)
                    {
                        // VRTextureWithPose_t starts with the same fields as Texture_t; Submit reads the pose after them.
                        var t = new VRTextureWithPose_t { handle = tex[i], eType = texType, eColorSpace = EColorSpace.Auto, mDeviceToAbsoluteTracking = pose };
                        var b = bounds;
                        var err = OpenVR.Compositor.Submit(i == 0 ? EVREye.Eye_Left : EVREye.Eye_Right, ref *(Texture_t*)&t, ref b, EVRSubmitFlags.Submit_TextureWithPose);
                        if (err != EVRCompositorError.None) { rtSubmitErrors++; rtLastError = "Submit: " + err; }
                    }
                }
                else if (id == EvWaitGetPoses)
                {
                    OpenVR.Compositor.WaitGetPoses(rtPoses, rtGamePoses);
                }
            }
            catch (Exception e) { rtErrors++; rtLastError = e.GetType().Name + ": " + e.Message; }
            finally { System.Threading.Interlocked.Decrement(ref inCallback); }
        }

        static volatile bool stopped;
        static int inCallback;

        /// <summary>No more SteamVR calls from the render thread: queued ones are skipped, a running one is waited for.
        /// False if it's still running after the timeout (then OpenVR.Shutdown isn't safe).</summary>
        public static bool Stop(int timeoutMs)
        {
            stopped = true;
            System.Threading.Thread.MemoryBarrier();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (System.Threading.Volatile.Read(ref inCallback) != 0)
            {
                if (watch.ElapsedMilliseconds > timeoutMs) return false;
                System.Threading.Thread.Sleep(1);
            }
            return true;
        }

        static void ReportRenderThreadErrors()
        {
            int total = rtErrors + rtSubmitErrors;
            if (total > loggedErrors && Time.frameCount % 300 == 0)
            {
                Plugin.Log.LogWarning("Render-thread submit problems (" + total + " so far), last: " + rtLastError);
                loggedErrors = total;
            }
        }
    }
}
