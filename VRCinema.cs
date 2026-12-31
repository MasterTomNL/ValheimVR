using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace ValheimVR
{
    /// <summary>
    /// Cutscenes (boss dreams after sleeping, biome/intro cinematics). Valheim plays them with a VideoPlayer drawing
    /// to its own camera, which the headset never sees. While one plays we redirect the video into a texture and
    /// show it on a big screen in a dark room in front of you. Subtitles appear on the UI panel. Press A to skip.
    /// The new-character intro ("Long ago, the Allfather Oden...") is not a video but text on the game UI: it gets the
    /// same dark room, with the UI panel itself as the screen.
    /// </summary>
    internal static class VRCinema
    {
        public static bool Active { get; private set; }
        /// <summary>Head yaw and position (rig space) the screen was placed from; the UI panel (subtitles) lines up with it.</summary>
        public static float PlacedYaw { get; private set; }
        public static Vector3 PlacedCenter { get; private set; }

        static int overlayLayer = -1;
        /// <summary>An unused layer for the mod's own overlay objects (UI panel, lasers, cinema screen).</summary>
        public static int OverlayLayer
        {
            get
            {
                if (overlayLayer >= 0) return overlayLayer;
                overlayLayer = 31;
                for (int i = 31; i >= 8; i--)
                    if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) { overlayLayer = i; break; }
                Plugin.Log.LogDebug("VR overlay layer: " + overlayLayer);
                return overlayLayer;
            }
        }

        static Transform screen;
        static Material mat;
        static RenderTexture rt;

        public static void Update(VRManager vr)
        {
            var cm = CinematicsManager.s_instance;
            bool playing = Plugin.VRCinema.Value && cm != null && cm.m_videoPlayer != null && CinematicsManager.IsPlaying();
            bool active = playing || (Plugin.VRCinema.Value && TextIntro());
            if (playing) Hook(cm.m_videoPlayer);
            if (active && !Active) { Place(vr); Plugin.Log.LogDebug("Cutscene (" + (playing ? "video" : "intro text") + "): VR cinema on."); }
            Active = active;
            if (screen != null && screen.gameObject.activeSelf != playing) screen.gameObject.SetActive(playing);
        }

        /// <summary>The scrolling intro text is on screen (it ends before the Valkyrie flight, which you see normally).</summary>
        static bool TextIntro()
        {
            var tv = TextViewer.instance;
            return tv != null && tv.m_introRoot != null && tv.m_introRoot.activeInHierarchy && TextViewer.IsShowingIntro();
        }

        static void Hook(VideoPlayer vp)
        {
            int w = 1920, h = 1080;
            if (vp.clip != null && vp.clip.width > 0 && vp.clip.height > 0) { w = (int)vp.clip.width; h = (int)vp.clip.height; }
            if (rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                rt.Create();
            }
            if (vp.renderMode != VideoRenderMode.RenderTexture || vp.targetTexture != rt)
            {
                vp.renderMode = VideoRenderMode.RenderTexture;
                vp.targetTexture = rt;
            }
            if (screen == null) Build();
            mat.mainTexture = rt;
            screen.localScale = new Vector3(Plugin.CinemaWidth.Value, Plugin.CinemaWidth.Value * h / w, 1f);
        }

        static void Place(VRManager vr)
        {
            if (screen == null) Build();
            PlacedYaw = vr.Head.localEulerAngles.y;
            PlacedCenter = vr.Head.localPosition;
            var yaw = Quaternion.Euler(0f, vr.Head.eulerAngles.y, 0f);
            screen.position = vr.Head.position + yaw * new Vector3(0f, 0f, Plugin.CinemaDistance.Value);
            screen.rotation = yaw;
            screen.SetParent(vr.Rig, true);   // stays put in your room while the game is paused
        }

        static void Build()
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            q.name = "VRCinemaScreen";
            q.layer = OverlayLayer;
            Object.DontDestroyOnLoad(q);
            screen = q.transform;
            mat = new Material(Shader.Find("UI/Default"));
            mat.renderQueue = 3500;
            var r = q.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            q.SetActive(false);
        }
    }
}
