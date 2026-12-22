using UnityEngine;

namespace ValheimVR
{
    public enum SpectatorMode { Off, Smooth, ThirdPerson }

    /// <summary>
    /// A separate camera for the monitor (recording/streaming). The headset is never affected.
    ///  - Smooth: your own view, but with head shake filtered out and the horizon kept level.
    ///  - ThirdPerson: a camera following behind you that shows your whole character (also the parts hidden in VR).
    /// In menus (no player) ThirdPerson falls back to Smooth. F10 cycles Off / Smooth / ThirdPerson.
    /// Costs one extra scene render per frame while on.
    /// </summary>
    internal static class VRSpectator
    {
        static Camera cam;
        static RenderTexture rt;
        static Vector3 pos;
        static Quaternion rot = Quaternion.identity;
        static float tpYaw;
        static bool hasPose;
        static int blockMask = -1;

        /// <summary>Texture to show on the monitor instead of the left eye, or null.</summary>
        public static RenderTexture Texture => Plugin.Spectator.Value != SpectatorMode.Off && hasPose ? rt : null;

        public static void HandleHotkey()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || !kb.f10Key.wasPressedThisFrame) return;
            var m = Plugin.Spectator.Value;
            Plugin.Spectator.Value = m == SpectatorMode.Off ? SpectatorMode.Smooth : m == SpectatorMode.Smooth ? SpectatorMode.ThirdPerson : SpectatorMode.Off;
            hasPose = false;   // jump straight to the new view instead of gliding there
            Plugin.Log.LogInfo("Monitor view: " + Plugin.Spectator.Value);
        }

        /// <summary>Render the monitor view. Called by VRManager right after the eyes, with the same culling settings.</summary>
        public static void Render(VRManager vr, Camera gameCam, Player player, int cullingMask, CameraClearFlags clear, float far)
        {
            var mode = Plugin.Spectator.Value;
            if (mode == SpectatorMode.Off) { hasPose = false; Release(); return; }
            EnsureTarget();
            bool thirdPerson = mode == SpectatorMode.ThirdPerson && player != null && !VRCinema.Active;
            UpdatePose(vr, player, thirdPerson);

            cam.CopyFrom(gameCam);
            cam.enabled = false;
            cam.cullingMask = cullingMask;
            cam.clearFlags = clear;
            if (VRCinema.Active) cam.backgroundColor = Color.black;
            cam.targetTexture = rt;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.ResetProjectionMatrix();
            cam.fieldOfView = Mathf.Clamp(Plugin.SpectatorFov.Value, 30f, 120f);
            cam.aspect = (float)rt.width / rt.height;
            cam.nearClipPlane = thirdPerson ? 0.1f : Plugin.NearClip.Value;
            cam.farClipPlane = far;
            cam.allowHDR = Plugin.EyeHDR.Value;
            cam.allowMSAA = false;
            cam.transform.SetPositionAndRotation(pos, rot);

            if (thirdPerson) VRBody.BeginSpectatorRender(player);
            try { cam.Render(); }
            finally { if (thirdPerson) VRBody.EndSpectatorRender(); }
        }

        static void UpdatePose(VRManager vr, Player player, bool thirdPerson)
        {
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, Plugin.SpectatorSmoothing.Value));
            Vector3 headPos = vr.Head.position;
            Vector3 fwd = vr.Head.forward;
            Vector3 flat = Vector3.ProjectOnPlane(fwd, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = vr.Rig.forward;

            Vector3 wantPos; Quaternion wantRot;
            if (thirdPerson)
            {
                // Yaw follows where you look (smoothed), the camera sits behind and above your head and looks at it.
                float yaw = Quaternion.LookRotation(flat).eulerAngles.y;
                tpYaw = hasPose ? Mathf.LerpAngle(tpYaw, yaw, k) : yaw;
                var yawRot = Quaternion.Euler(0f, tpYaw, 0f);
                Vector3 pivot = player.transform.position + Vector3.up * (headPos.y - player.transform.position.y);
                Vector3 back = yawRot * new Vector3(Plugin.SpectatorSide.Value, Plugin.SpectatorHeight.Value, -Plugin.SpectatorDistance.Value);
                wantPos = pivot + back;
                // Don't go through walls, terrain or the ship.
                if (blockMask == -1) blockMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
                float len = back.magnitude;
                if (len > 0.01f && Physics.SphereCast(pivot, 0.2f, back / len, out var hit, len, blockMask, QueryTriggerInteraction.Ignore))
                    wantPos = pivot + back / len * Mathf.Max(0.3f, hit.distance);
                wantRot = Quaternion.LookRotation(pivot + yawRot * new Vector3(Plugin.SpectatorSide.Value, 0f, 2f) - wantPos, Vector3.up);
                pos = hasPose ? Vector3.Lerp(pos, wantPos, 1f - Mathf.Exp(-dt * 12f)) : wantPos;
                // Never lag behind into a wall: the collision-corrected point wins if it's closer to the pivot.
                if ((wantPos - pivot).sqrMagnitude < (pos - pivot).sqrMagnitude) pos = wantPos;
            }
            else
            {
                // Your eyes, with the rotation smoothed and the roll removed (a level horizon reads much better on video).
                wantPos = headPos;
                wantRot = Quaternion.LookRotation(fwd, Vector3.up);
                pos = wantPos;
            }
            // Teleports, respawns, switching modes: no slow glide across the world.
            if (!hasPose || (pos - wantPos).sqrMagnitude > 25f) { pos = wantPos; rot = wantRot; hasPose = true; return; }
            rot = Quaternion.Slerp(rot, wantRot, k);
        }

        static void EnsureTarget()
        {
            if (cam == null)
            {
                var go = new GameObject("VRSpectatorCam");
                Object.DontDestroyOnLoad(go);
                cam = go.AddComponent<Camera>();
                cam.enabled = false;
            }
            int w = Mathf.Max(64, Screen.width), h = Mathf.Max(64, Screen.height);
            if (rt != null && rt.width == w && rt.height == h) return;
            Release();
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            rt.Create();
            Plugin.Log.LogDebug("Monitor view camera: " + w + "x" + h);
        }

        static void Release()
        {
            if (rt == null) return;
            if (cam != null) cam.targetTexture = null;
            rt.Release();
            Object.Destroy(rt);
            rt = null;
        }
    }
}
