using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Valve.VR;

namespace ValheimVR
{
    /// <summary>
    /// Owns the OpenVR session: poses, two eye cameras rendering into RenderTextures,
    /// Submit() to the SteamVR compositor, and syncing the player's look/turn with the headset.
    /// </summary>
    internal class VRManager : MonoBehaviour
    {
        public static VRManager Instance { get; private set; }
        public bool Active { get; private set; }
        public static bool ZInputReady;   // set once ZInput.Initialize() has finished

        public Transform Rig { get; private set; }       // tracking-space origin, follows the player
        public Transform Head { get; private set; }      // HMD
        public Transform LeftHand { get; private set; }  // controller aim ("tip") pose: forward = pointing direction
        public Transform RightHand { get; private set; }
        public Vector3 LeftVelocity { get; private set; } // m/s, tracking space
        public Vector3 RightVelocity { get; private set; }

        public Transform AimHand => VRWeapons.GrappleInLeftHand ? RightHand   // the hook is carried to the right hand (VRBody/VRWeapons)
                                  : VRWeapons.BowInLeftHand ? LeftHand
                                  : (Plugin.AimHand.Value == HandSide.Left ? LeftHand : RightHand);

        readonly Camera[] eyeCams = new Camera[2];
        readonly RenderTexture[] eyeRTs = new RenderTexture[2];
        readonly TrackedDevicePose_t[] renderPoses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        readonly TrackedDevicePose_t[] gamePoses = new TrackedDevicePose_t[0];

        ETextureType texType;
        VRTextureBounds_t texBounds;
        int monitorCamMask = -1;
        readonly Dictionary<Camera, int> origMasks = new Dictionary<Camera, int>();
        readonly Dictionary<Camera, CameraClearFlags> origClear = new Dictionary<Camera, CameraClearFlags>();
        readonly Dictionary<Camera, List<Behaviour>> flatCamEffects = new Dictionary<Camera, List<Behaviour>>();
        HmdMatrix34_t headPoseUsed;
        readonly System.Diagnostics.Stopwatch renderWatch = new System.Diagnostics.Stopwatch();
        float renderMsAccum;
        float loggedLod = -1f;
        int lastTickFrame = -1;

        // turning / player sync
        float rigYaw;            // in game: our own yaw state (snap/smooth turn); in menus: offset on the menu camera's yaw
        float menuYawOffset;
        Player syncedPlayer;
        float smoothedEyeHeight = 1.6f;
        bool snapArmed = true, hotbarArmed = true;
        float swingCooldownUntil;
        Transform headBone;
        bool warnedPoseFallback;

        static readonly AccessTools.FieldRef<Character, Quaternion> LookYaw = AccessTools.FieldRefAccess<Character, Quaternion>("m_lookYaw");
        static readonly AccessTools.FieldRef<Player, float> LookPitch = AccessTools.FieldRefAccess<Player, float>("m_lookPitch");
        static readonly AccessTools.FieldRef<Character, Vector3> LookDir = AccessTools.FieldRefAccess<Character, Vector3>("m_lookDir");
        static readonly AccessTools.FieldRef<Player, IDoodadController> DoodadRef = AccessTools.FieldRefAccess<Player, IDoodadController>("m_doodadController");

        /// <summary>Saddle the local player is riding with stick steering on (null otherwise); see Sadle_ApplyControlls.</summary>
        internal static Sadle RidingSaddle;
        /// <summary>World yaw the ridden animal is steered towards.</summary>
        internal static float RideYaw;
        Character rideChar;
        float lastRideYaw;

        /// <summary>
        /// Riding: Sadle.ApplyControlls steers the animal along the player's look direction (vanilla: your head).
        /// Instead the left stick's X turns a heading (kept within 30 deg of where the animal faces, so holding the stick
        /// while it stands still doesn't wind it up), and the view turns with the animal like on a ship (the right stick
        /// still turns the view as usual). Returns the animal's yaw change this frame (added to the rig).
        /// </summary>
        float RideUpdate(Player player)
        {
            var sadle = player != null && Plugin.RideStickSteers.Value ? DoodadRef(player) as Sadle : null;
            var ch = sadle != null ? sadle.GetCharacter() : null;
            if (ch == null) { RidingSaddle = null; rideChar = null; return 0f; }
            float y = ch.transform.eulerAngles.y;
            float d = 0f;
            if (ch != rideChar) { rideChar = ch; RideYaw = y; Plugin.Log.LogDebug("Riding " + ch.name + ": left stick drives and steers."); }
            else d = Mathf.DeltaAngle(lastRideYaw, y);
            lastRideYaw = y;
            float x = VRInput.Move.x;
            if (Mathf.Abs(x) > 0.15f) RideYaw += x * Plugin.RideTurnSpeed.Value * Time.deltaTime;
            RideYaw = y + Mathf.Clamp(Mathf.DeltaAngle(y, RideYaw), -30f, 30f);
            RidingSaddle = sadle;
            return d;
        }
        static readonly AccessTools.FieldRef<Character, Animator> CharAnimator = AccessTools.FieldRefAccess<Character, Animator>("m_animator");
        static readonly MethodInfo UpdateEyeRotation = AccessTools.Method(typeof(Character), "UpdateEyeRotation");

        void Awake()
        {
            if (Instance != null) { Destroy(this); return; }
            Instance = this;
        }

        void Start()
        {
            switch (SystemInfo.graphicsDeviceType)
            {
                case GraphicsDeviceType.Direct3D11:
                    texType = ETextureType.DirectX;
                    texBounds = new VRTextureBounds_t { uMin = 0, uMax = 1, vMin = 1, vMax = 0 };  // D3D: flipped v
                    break;
                case GraphicsDeviceType.OpenGLCore:
                    texType = ETextureType.OpenGL;
                    texBounds = new VRTextureBounds_t { uMin = 0, uMax = 1, vMin = 0, vMax = 1 };
                    break;
                default:
                    Plugin.Log.LogError("Graphics API " + SystemInfo.graphicsDeviceType + " is not supported. " +
                        "On Linux set the Steam launch option to:  ./run_bepinex.sh %command% -force-glcore   (OpenGL). Staying flat.");
                    enabled = false;
                    return;
            }
            Plugin.Log.LogInfo("Graphics API: " + SystemInfo.graphicsDeviceType);

            var err = EVRInitError.None;
            OpenVR.Init(ref err, EVRApplicationType.VRApplication_Scene);
            if (err != EVRInitError.None)
            {
                Plugin.Log.LogError("OpenVR.Init failed: " + err);
                enabled = false;
                return;
            }
            OpenVR.Compositor.SetTrackingSpace(ETrackingUniverseOrigin.TrackingUniverseStanding);

            uint w = 0, h = 0;
            OpenVR.System.GetRecommendedRenderTargetSize(ref w, ref h);
            w = (uint)(w * Plugin.RenderScale.Value);
            h = (uint)(h * Plugin.RenderScale.Value);
            Plugin.Log.LogInfo("Eye target " + w + "x" + h);

            BuildRig((int)w, (int)h);

            var pe = ETrackedPropertyError.TrackedProp_Success;
            hmdHz = OpenVR.System.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref pe);
            if (hmdHz <= 0f) hmdHz = 90f;
            VRSubmit.Init(eyeRTs[0], eyeRTs[1], texType, texBounds, hmdHz);

            string dir = Path.GetDirectoryName(Plugin.Instance.Info.Location);
            VRInput.Init(Path.Combine(dir, "actions.json"));

            // The HMD paces the frame (WaitGetPoses), so don't let the monitor's vsync double-throttle us.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            Active = true;
            StartCoroutine(EndOfFrameSubmit());
        }

        void BuildRig(int w, int h)
        {
            Rig = new GameObject("VRRig").transform;
            DontDestroyOnLoad(Rig.gameObject);
            Head = new GameObject("VRHead").transform; Head.SetParent(Rig, false);
            LeftHand = new GameObject("VRLeftHand").transform; LeftHand.SetParent(Rig, false);
            RightHand = new GameObject("VRRightHand").transform; RightHand.SetParent(Rig, false);

            if (Plugin.ShowHands.Value)
            {
                VRHand.Create(LeftHand, true);
                VRHand.Create(RightHand, false);
            }

            for (int i = 0; i < 2; i++)
            {
                eyeRTs[i] = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                eyeRTs[i].antiAliasing = 1;
                eyeRTs[i].Create();

                var go = new GameObject(i == 0 ? "EyeL" : "EyeR");
                go.transform.SetParent(Head, false);
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;               // we call Render() manually
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                eyeCams[i] = cam;
            }
        }

        // Fallback for screens without a GameCamera (loading). In-game, GameCamera's patch calls Tick().
        Transform lastAnchor;

        void LateUpdate()
        {
            if (Active && GameCamera.instance == null) Tick();
        }

        /// <summary>True when there is a local player and no menu/inventory has the cursor.</summary>
        public static bool InGame => Player.m_localPlayer != null;

        /// <summary>One VR frame: poses -> input -> turn -> follow player -> UI -> render both eyes.</summary>
        public void Tick()
        {
            if (!Active || lastTickFrame == Time.frameCount) return;
            lastTickFrame = Time.frameCount;

            VRSubmit.GetPoses(renderPoses, gamePoses);
            headPoseUsed = renderPoses[OpenVR.k_unTrackedDeviceIndex_Hmd].mDeviceToAbsoluteTracking;
            VRInput.Update();
            VRKeyboard.PumpEvents();
            Diagnostics();

            // --- poses (tracking space, local to Rig) ---
            ApplyPose(Head, renderPoses[OpenVR.k_unTrackedDeviceIndex_Hmd]);
            LeftVelocity = ApplyHand(LeftHand, VRInput.LeftAim, ETrackedControllerRole.LeftHand);
            RightVelocity = ApplyHand(RightHand, VRInput.RightAim, ETrackedControllerRole.RightHand);

            // Main menu has no GameCamera. While a cutscene plays there, Valheim disables the menu camera (so
            // Camera.main is null); keep using the last one, its pose and settings are still valid.
            Transform anchor = GameCamera.instance != null ? GameCamera.instance.transform
                             : (Camera.main != null ? Camera.main.transform : lastAnchor);
            if (anchor == null) return;
            lastAnchor = anchor;
            var gameCam = anchor.GetComponent<Camera>();
            if (gameCam == null) return;
            int mask;
            if (!origMasks.TryGetValue(gameCam, out mask))
            {
                mask = gameCam.cullingMask;
                origMasks[gameCam] = mask;
                origClear[gameCam] = gameCam.clearFlags;
                var comps = new List<string>();
                foreach (var c in gameCam.GetComponents<Component>()) if (c != null) comps.Add(c.GetType().Name);
                Plugin.Log.LogDebug("Components on '" + gameCam.name + "': " + string.Join(", ", comps.ToArray()));
                Plugin.Log.LogDebug("VR camera source: '" + gameCam.name + "' cullingMask=" + mask + " clearFlags=" + gameCam.clearFlags);
                if (!Plugin.MonitorPostProcessing.Value) FindFlatCameraEffects(gameCam);
            }
            monitorCamMask = mask;
            // Nobody sees the flat camera: keep its full-screen effects off (Valheim's settings code can re-enable them).
            if (flatCamEffects.TryGetValue(gameCam, out var fx))
                foreach (var b in fx) if (b != null && b.enabled) b.enabled = false;

            // Valheim's graphics settings re-apply vsync / its FPS limit; the headset must pace the game instead.
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != -1) Application.targetFrameRate = -1;

            float turn = TurnInput();
            float rideDelta = RideUpdate(Player.m_localPlayer);
            VRComfort.Update(Player.m_localPlayer, this, Plugin.SnapTurn.Value ? 0f : turn);
            var player = Player.m_localPlayer;
            bool uiMode = VRUI.Instance != null && VRUI.Instance.UiMode;

            if (player != null)
            {
                if (player != syncedPlayer) BeginPlayer(player);
                rigYaw += turn + ShipYawDelta() + rideDelta;
                RestoreHead();
                SyncPlayerLook(player);

                // Place the rig so the HMD sits at the character's eyes (smoothed to remove animation bob).
                Vector3 feet = player.transform.position;
                float eyeH = player.m_eye != null ? player.m_eye.position.y - feet.y : 1.6f;
                smoothedEyeHeight = Mathf.Lerp(smoothedEyeHeight, eyeH, 1f - Mathf.Exp(-Time.deltaTime * 6f));
                Rig.rotation = Quaternion.Euler(0f, rigYaw, 0f);
                Vector3 headFlat = Head.localPosition; headFlat.y = 0f;
                Rig.position = new Vector3(feet.x, feet.y + smoothedEyeHeight + Plugin.HeightOffset.Value - Head.localPosition.y, feet.z)
                               - Rig.rotation * headFlat;

                VRMenuWeapons.Hide();                   // the menu try-out weapon must not survive into the game
                VRBody.Update(player, this);            // arms onto the controllers (after animation)
                VRWeapons.Update(player, this, uiMode); // physical hits use the IK-placed weapon
                VRBow.Update(this, uiMode);
                VRBuild.Update(player, this, uiMode);
                VRWristHud.Update(player, this);
                VRReticle.Update(player, this, uiMode);
                VRHudLayout.Update(player, this);
                VRInteract.Update(player, this, uiMode);
                if (!uiMode)
                {
                    HandleAutoCrouch(player);
                    HandleHotbar(player);
                    if (!Plugin.PhysicalHits.Value) HandleSwing(player);
                }
                HideHead(player);
            }
            else
            {
                syncedPlayer = null; headBone = null;
                VRWeapons.Reset(); VRBody.Reset(); VRBow.Reset(); VRBuild.Disable(); VRWristHud.Hide(); VRReticle.Hide(); VRInteract.Hide(); VRWristButtons.Hide();
                VRMenuWeapons.Update(this);   // weapon try-out in the main menu (Fejd)
                menuYawOffset += turn;
                Rig.rotation = Quaternion.Euler(0f, anchor.eulerAngles.y + menuYawOffset, 0f);
                Rig.position = anchor.position - Rig.rotation * Head.localPosition;
            }

            VRCinema.Update(this);
            if (VRUI.Instance != null) VRUI.Instance.Tick();

            // --- render ---
            renderWatch.Restart();
            float near = Plugin.NearClip.Value, far = gameCam.farClipPlane;
            float savedShadow = QualitySettings.shadowDistance, savedLod = QualitySettings.lodBias;
            if (Plugin.ShadowDistance.Value > 0f) QualitySettings.shadowDistance = Plugin.ShadowDistance.Value;
            if (Plugin.LodBias.Value > 0f) QualitySettings.lodBias = savedLod * Plugin.LodBias.Value;
            if (!Mathf.Approximately(savedLod, loggedLod))
            {
                loggedLod = savedLod;
                Plugin.Log.LogDebug("Distance detail: game LOD bias " + savedLod.ToString("F2") + " x LodBias " + Plugin.LodBias.Value.ToString("F2") +
                                   " = " + QualitySettings.lodBias.ToString("F2") + " in the headset.");
            }
            CameraClearFlags clear;
            if (!origClear.TryGetValue(gameCam, out clear)) clear = gameCam.clearFlags;
            for (int i = 0; i < 2; i++)
            {
                var eye = i == 0 ? EVREye.Eye_Left : EVREye.Eye_Right;
                var cam = eyeCams[i];
                cam.CopyFrom(gameCam);
                // gameCam's mask/clear are zeroed below. Our overlay layer (UI panel, lasers, cinema screen) is always drawn;
                // during a cutscene only that layer is drawn, on black.
                int overlay = 1 << VRCinema.OverlayLayer;
                cam.cullingMask = VRCinema.Active ? overlay : (monitorCamMask | overlay);
                cam.clearFlags = VRCinema.Active ? CameraClearFlags.SolidColor : clear;
                if (VRCinema.Active) cam.backgroundColor = Color.black;
                cam.targetTexture = eyeRTs[i];
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                cam.nearClipPlane = near;
                cam.allowHDR = Plugin.EyeHDR.Value;
                cam.allowMSAA = false;

                var e2h = VRMath.ToMatrix(OpenVR.System.GetEyeToHeadTransform(eye));
                cam.transform.localPosition = e2h.GetColumn(3);
                cam.transform.localRotation = VRMath.Rotation(e2h);
                cam.projectionMatrix = Projection(eye, near, far);
                cam.Render();
            }

            // Monitor view for recording (Smooth / ThirdPerson), same culling as the eyes.
            VRSpectator.HandleHotkey();
            {
                int overlay = 1 << VRCinema.OverlayLayer;
                VRSpectator.Render(this, gameCam, player, VRCinema.Active ? overlay : (monitorCamMask | overlay),
                                   VRCinema.Active ? CameraClearFlags.SolidColor : clear, far);
            }

            QualitySettings.shadowDistance = savedShadow;
            QualitySettings.lodBias = savedLod;
            renderWatch.Stop();
            renderMsAccum += (float)renderWatch.Elapsed.TotalMilliseconds;

            // The flat monitor camera does no real work now (we mirror the left eye in OnGUI instead).
            gameCam.cullingMask = 0;
            gameCam.clearFlags = CameraClearFlags.SolidColor;
            gameCam.backgroundColor = Color.black;

            // Let the game "see" through the headset: hover/interact, build placement and audio follow the HMD.
            // While building, the placement ray comes from your right hand instead.
            if (player != null && GameCamera.instance != null)
            {
                if (VRBuild.Active) { Vector3 bp; Quaternion br; VRBuild.GetRay(this, out bp, out br); GameCamera.instance.transform.SetPositionAndRotation(bp, br); }
                else GameCamera.instance.transform.SetPositionAndRotation(Head.position, Head.rotation);
            }
        }

        // Image effects on the flat game camera: Valheim's post-processing stack, Amplify AO, DOF, sun shafts...
        static readonly HashSet<string> EffectNames = new HashSet<string> {
            "PostProcessingBehaviour", "PostProcessLayer", "AmplifyOcclusionEffect", "DepthOfField", "SunShafts", "Bloom",
            "BloomOptimized", "MotionBlur", "SMAA", "Tonemapping", "ColorCorrectionCurves", "ScreenSpaceAmbientOcclusion"
        };

        void FindFlatCameraEffects(Camera cam)
        {
            var list = new List<Behaviour>();
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                if (b == null || b is Camera || b is GameCamera || b is CameraEffects) continue;
                var t = b.GetType();
                bool imageEffect = EffectNames.Contains(t.Name) ||
                    t.GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
                if (!imageEffect) continue;
                list.Add(b);
                b.enabled = false;
            }
            flatCamEffects[cam] = list;
            var names = new List<string>();
            foreach (var b in list) names.Add(b.GetType().Name);
            Plugin.Log.LogDebug("Disabled " + list.Count + " full-screen effects on the flat camera (saves GPU): " + string.Join(", ", names.ToArray()));
        }

        // ---------------------------------------------------------------- diagnostics

        float perfTimer, perfWorst, startTime = -1f, hmdHz;
        int perfFrames, perfSlow, gpuSamples;
        float gpuMsAccum;
        bool bindingChecked;

        void Diagnostics()
        {
            if (startTime < 0f) startTime = Time.realtimeSinceStartup;

            if (!bindingChecked && Time.realtimeSinceStartup - startTime > 25f)
            {
                bindingChecked = true;
                if (!VRInput.AnyActionBound)
                    Plugin.Log.LogError("No ValheimVR controller actions are bound, so the laser, sticks and buttons won't work. " +
                        "SteamVR is probably using an old or community (legacy) binding for Valheim. Fix: SteamVR -> Settings -> Controllers -> " +
                        "Manage Controller Bindings -> Valheim -> choose 'ValheimVR Index defaults' (while the game is running).");
                else Plugin.Log.LogInfo("Controller bindings OK.");
            }

            if (!Plugin.PerfLog.Value) return;
            float dt = Time.unscaledDeltaTime;
            perfFrames++; perfTimer += dt; perfWorst = Mathf.Max(perfWorst, dt);
            if (dt > 1.5f / hmdHz) perfSlow++;
            var ft = new Compositor_FrameTiming { m_nSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Compositor_FrameTiming)) };
            if (OpenVR.Compositor.GetFrameTiming(ref ft, 0)) { gpuMsAccum += ft.m_flPreSubmitGpuMs + ft.m_flPostSubmitGpuMs; gpuSamples++; }
            if (perfTimer >= 10f)
            {
                float frameMs = 1000f * perfTimer / perfFrames;
                float renderMs = renderMsAccum / perfFrames;
                float gpuMs = gpuSamples > 0 ? gpuMsAccum / gpuSamples : 0f;
                float fps = perfFrames / perfTimer;
                string verdict;
                if (Mathf.Abs(fps - hmdHz * 0.5f) < 2f && fps < hmdHz * 0.9f)
                    verdict = "locked to half rate: SteamVR halves the frame rate when frames take longer than " + (1000f / hmdHz).ToString("F1") +
                              " ms. Set the headset to 90 Hz (or 80) in SteamVR, or lower RenderScale / ShadowDistance";
                else if (fps > hmdHz * 0.95f) verdict = "fine";
                else verdict = gpuMs > frameMs * 0.85f ? "GPU-bound: lower RenderScale / ShadowDistance"
                             : "CPU-bound: lower ShadowDistance / LodBias, game view distance" + (VRSubmit.RenderThread ? "" : ", remove -force-gfx-direct");
                Plugin.Log.LogInfo(string.Format("Perf: {0:F1} fps (HMD {1:F0} Hz, budget {2:F1} ms), frame {3:F1} ms, eye render CPU {4:F1} ms, GPU {5:F1} ms, " +
                    "{6:F0}% frames missed refresh, worst {7:F0} ms, submit={8}. Looks {9}.",
                    perfFrames / perfTimer, hmdHz, 1000f / hmdHz, frameMs, renderMs, gpuMs, 100f * perfSlow / perfFrames, perfWorst * 1000f,
                    VRSubmit.RenderThread ? "render thread" : "main thread", verdict));
                perfFrames = 0; perfSlow = 0; perfTimer = 0f; perfWorst = 0f; renderMsAccum = 0f; gpuMsAccum = 0f; gpuSamples = 0;
            }
        }

        // ---------------------------------------------------------------- player sync

        void BeginPlayer(Player player)
        {
            syncedPlayer = player;
            headBone = null;
            // Continue facing where the character faces.
            rigYaw = LookYaw(player).eulerAngles.y - Head.localEulerAngles.y;
            smoothedEyeHeight = player.m_eye != null ? player.m_eye.position.y - player.transform.position.y : 1.6f;
            // Valheim moves the player in FixedUpdate (50 Hz). Without interpolation the view judders at 90+ Hz.
            var body = AccessTools.FieldRefAccess<Character, Rigidbody>("m_body")(player);
            if (body != null && body.interpolation == RigidbodyInterpolation.None)
            {
                body.interpolation = RigidbodyInterpolation.Interpolate;
                Plugin.Log.LogDebug("Enabled Rigidbody interpolation on the player.");
            }
            Plugin.Log.LogDebug("VR attached to local player.");
        }

        /// <summary>The character looks where the headset looks: body, attacks and interaction follow your head.</summary>
        void SyncPlayerLook(Player player)
        {
            float yaw = rigYaw + Head.localEulerAngles.y;
            float pitch = Mathf.Clamp(VRMath.Signed(Head.localEulerAngles.x), -89f, 89f);
            LookYaw(player) = Quaternion.Euler(0f, yaw, 0f);
            LookPitch(player) = pitch;
            if (UpdateEyeRotation != null) UpdateEyeRotation.Invoke(player, null);
            if (player.m_eye != null) LookDir(player) = player.m_eye.forward;
        }

        float TurnInput()
        {
            float x = VRInput.Turn.x;
            if (Plugin.SnapTurn.Value)
            {
                if (snapArmed && Mathf.Abs(x) > 0.7f) { snapArmed = false; return Mathf.Sign(x) * Plugin.SnapTurnAngle.Value; }
                if (Mathf.Abs(x) < 0.3f) snapArmed = true;
                return 0f;
            }
            return Mathf.Abs(x) > 0.15f ? x * Plugin.SmoothTurnSpeed.Value * Time.deltaTime : 0f;
        }

        void HandleHotbar(Player player)
        {
            if (!Plugin.StickHotbar.Value) return;
            if (DoodadRef(player) is Sadle) { hotbarArmed = false; return; }   // riding: no weapon switching
            float y = VRInput.Turn.y;
            if (hotbarArmed && Mathf.Abs(y) > 0.75f && Mathf.Abs(y) > Mathf.Abs(VRInput.Turn.x))
            {
                hotbarArmed = false;
                if (CycleHotbar(player, y > 0 ? 1 : -1)) VRInput.Haptic(false, 0.02f, 160f, 0.3f);
            }
            else if (Mathf.Abs(y) < 0.3f) hotbarArmed = true;
        }

        /// <summary>
        /// Equip the next/previous equippable hotbar item, starting from what's equipped now.
        /// Skips empty slots and consumables (so cycling never eats your food).
        /// </summary>
        static bool CycleHotbar(Player player, int dir)
        {
            var inv = player.GetInventory();
            if (inv == null) return false;
            int current = -1;
            var weapon = player.GetCurrentWeapon();
            for (int x = 0; x < 8; x++)
            {
                var it = inv.GetItemAt(x, 0);
                if (it != null && it.m_equipped && it.IsEquipable() && (it == weapon || current < 0)) current = x;
            }
            int start = current >= 0 ? current : (dir > 0 ? -1 : 8);
            for (int i = 1; i <= 8; i++)
            {
                int x = ((start + dir * i) % 8 + 8) % 8;
                var it = inv.GetItemAt(x, 0);
                if (it == null || !it.IsEquipable() || it.m_equipped) continue;
                // Not UseHotbarItem: that first tries to use the item ON whatever you're hovering (e.g. your
                // building pieces while the hammer aims from your hand) and then doesn't equip it.
                bool ok = player.EquipItem(it);
                if (!ok && weapon != null && weapon.m_equipped)
                {
                    // EquipItem refuses e.g. while the game thinks you're mid-attack (placing a piece counts). Unequip first, then retry.
                    player.UnequipItem(weapon);
                    ok = player.EquipItem(it);
                }
                Plugin.Log.LogDebug("Hotbar: " + (weapon != null ? weapon.m_shared.m_name : "nothing") + " -> " + it.m_shared.m_name + " (slot " + (x + 1) + "): " +
                    (ok ? "equipped" : "refused (inAttack=" + player.InAttack() + ", placeMode=" + player.InPlaceMode() + ")"));
                return ok;
            }
            return false;
        }

        // Auto-crouch: track standing head height (slowly forgets, so sitting down later re-calibrates).
        float standingHeight;
        bool autoCrouched;
        float autoCrouchCooldown;

        void HandleAutoCrouch(Player player)
        {
            if (!Plugin.AutoCrouch.Value) return;
            float h = Head.localPosition.y;
            if (h > standingHeight) standingHeight = h;
            else standingHeight = Mathf.Max(h, standingHeight - Time.deltaTime * 0.003f);
            if (standingHeight < 1.0f) return;   // not calibrated yet (or seated)

            float ratio = Plugin.AutoCrouchRatio.Value;
            bool want = autoCrouched ? h < standingHeight * (ratio + 0.05f) : h < standingHeight * ratio;
            if (want != autoCrouched && Time.time > autoCrouchCooldown)
            {
                autoCrouched = want;
                autoCrouchCooldown = Time.time + 0.5f;
                if (player.IsCrouching() != want) VRInput.CrouchPulseUntil = Time.time + 0.12f;
            }
        }

        void HandleSwing(Player player)
        {
            if (!Plugin.SwingToAttack.Value || Time.time < swingCooldownUntil) return;
            bool left = Plugin.AimHand.Value == HandSide.Left;
            Vector3 v = left ? LeftVelocity : RightVelocity;
            if (v.magnitude < Plugin.SwingSpeed.Value) return;
            if (player.InPlaceMode()) return;   // hammer/hoe/cultivator: "attack" means place
            var weapon = player.GetCurrentWeapon();
            if (weapon != null && weapon.m_shared != null && weapon.m_shared.m_attack != null &&
                weapon.m_shared.m_attack.m_attackType == Attack.AttackType.Projectile) return;   // bows/crossbows/staffs: use the trigger
            VRInput.SwingAttackUntil = Time.time + 0.15f;
            swingCooldownUntil = Time.time + 0.6f;
            VRInput.Haptic(left, 0.06f, 80f, 0.8f);
        }

        // Shrink the head bone for rendering only; restored at the start of the next Tick so game logic sees normal bones.
        void HideHead(Player player)
        {
            if (!Plugin.HideHead.Value) return;
            if (headBone == null)
            {
                var anim = CharAnimator(player);
                if (anim != null && anim.isHuman) headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                if (headBone == null) headBone = FindDeep(player.transform, "Head");
                if (headBone == null) return;
            }
            headBone.localScale = Vector3.one * 0.001f;
        }

        void RestoreHead() { if (headBone != null) headBone.localScale = Vector3.one; }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), name); if (r != null) return r; }
            return null;
        }

        /// <summary>Left stick as Valheim expects it (x = strafe, y = forward), relative to the head or left hand.</summary>
        // Standing on (or steering) a ship: turn the view with the ship, so the deck stays still around you
        // while the world turns, like a real boat. Head-look stays completely free.
        Ship lastShip;
        float lastShipYaw;

        float ShipYawDelta()
        {
            var ship = Plugin.ShipTurnsView.Value ? Ship.GetLocalShip() : null;
            if (ship == null) { lastShip = null; return 0f; }
            float y = ship.transform.eulerAngles.y;
            float d = ship == lastShip ? Mathf.DeltaAngle(lastShipYaw, y) : 0f;
            lastShip = ship; lastShipYaw = y;
            return d;
        }

        /// <summary>Stick input for Valheim's movement / ship controls (x = strafe or rudder, y = forward or sail).</summary>
        public Vector2 MoveVector()
        {

            Vector2 m = VRInput.Move;
            if (m.magnitude < 0.1f) return Vector2.zero;
            if (Plugin.MoveDirection.Value == MoveDirectionMode.LeftHand)
            {
                float delta = VRMath.Signed(LeftHand.localEulerAngles.y - Head.localEulerAngles.y);
                var v = Quaternion.Euler(0f, delta, 0f) * new Vector3(m.x, 0f, m.y);
                m = new Vector2(v.x, v.z);
            }
            return m;
        }

        // ---------------------------------------------------------------- frame submit / mirror

        IEnumerator EndOfFrameSubmit()
        {
            while (true)
            {
                yield return new WaitForEndOfFrame();
                if (!Active || eyeRTs[0] == null) continue;
                VRSubmit.SubmitFrame(headPoseUsed);
            }
        }

        // Mirror the left eye (or the spectator camera) onto the monitor.
        void OnGUI()
        {
            if (!Active || eyeRTs[0] == null || Event.current.type != EventType.Repaint) return;
            // Menus float in the world, so both views already show them as you see them in VR (no flat copy on top).
            var spec = VRSpectator.Texture;
            if (spec != null) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), spec, ScaleMode.StretchToFill, false);
            else DrawMirror(eyeRTs[0]);
        }

        // ---- Monitor zoom (screenshots): show the middle of the left eye, filling the window. Headset unaffected.
        static readonly float[] ZoomSteps = { 1f, 1.5f, 2f, 3f };
        float mirrorCenterU = -1f;

        void DrawMirror(RenderTexture eye)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.f9Key.wasPressedThisFrame && Event.current.type == EventType.Repaint)
            {
                int i = System.Array.IndexOf(ZoomSteps, Plugin.MirrorZoom.Value);
                Plugin.MirrorZoom.Value = ZoomSteps[(i + 1) % ZoomSteps.Length];
                Plugin.Log.LogInfo("Monitor zoom: " + Plugin.MirrorZoom.Value + "x");
            }
            if (mirrorCenterU < 0f)
            {
                // The eye's view centre isn't the texture centre (lenses are offset towards the nose).
                float l = 0, rr = 0, t = 0, b = 0;
                OpenVR.System.GetProjectionRaw(EVREye.Eye_Left, ref l, ref rr, ref t, ref b);
                mirrorCenterU = rr - l > 0f ? Mathf.Clamp01(-l / (rr - l)) : 0.5f;
            }
            float zoom = Mathf.Max(1f, Plugin.MirrorZoom.Value);
            float eyeAspect = (float)eye.width / eye.height, screenAspect = (float)Screen.width / Screen.height;
            float hv = 1f / zoom;                         // visible fraction of the eye image height
            float wv = hv * screenAspect / eyeAspect;     // ...and width, to fill the window width
            if (wv > 1f) wv = 1f;                         // can't fill it: black bars at the sides (like before)
            float contentAspect = wv * eyeAspect / hv;
            float w = Screen.height * contentAspect, h = Screen.height;
            if (w > Screen.width) { h *= Screen.width / w; w = Screen.width; }
            var dst = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            float u = Mathf.Clamp(mirrorCenterU - wv * 0.5f, 0f, 1f - wv);
            GUI.DrawTextureWithTexCoords(dst, eye, new Rect(u, 0.5f - hv * 0.5f, wv, hv), false);
        }

        bool shutdownPending;

        // Quitting: only stop using SteamVR here. This runs before Valheim's own OnApplicationQuit (which saves), and
        // OpenVR.Shutdown can hang while the render thread is inside WaitGetPoses: that froze the game before it saved.
        void OnApplicationQuit()
        {
            if (!Active) return;
            Active = false;
            shutdownPending = VRSubmit.Stop(1000);
            if (!shutdownPending) Plugin.Log.LogWarning("SteamVR call still running on the render thread; leaving SteamVR when the game exits.");
        }

        // Objects are destroyed after every OnApplicationQuit has run, so the game has saved by now.
        void OnDestroy()
        {
            if (!shutdownPending) return;
            shutdownPending = false;
            OpenVR.Shutdown();
        }

        // ---------------------------------------------------------------- helpers

        Vector3 ApplyHand(Transform t, VRInput.Pose aim, ETrackedControllerRole role)
        {
            if (aim.Valid)
            {
                t.gameObject.SetActive(true);
                t.localPosition = aim.Pos; t.localRotation = aim.Rot;
                return aim.Vel;
            }
            // No aim pose from SteamVR Input (e.g. a custom binding without poses): use the raw device pose.
            uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
            if (idx == OpenVR.k_unTrackedDeviceIndexInvalid || !renderPoses[idx].bPoseIsValid) { t.gameObject.SetActive(false); return Vector3.zero; }
            if (!warnedPoseFallback && startTime > 0f && Time.realtimeSinceStartup - startTime > 25f) { warnedPoseFallback = true; Plugin.Log.LogWarning("Aim pose action inactive; using raw controller poses. Select the ValheimVR default binding in SteamVR."); }
            t.gameObject.SetActive(true);
            ApplyPose(t, renderPoses[idx]);
            return VRMath.ToVector(renderPoses[idx].vVelocity);
        }

        static void ApplyPose(Transform t, TrackedDevicePose_t pose)
        {
            if (!pose.bPoseIsValid) return;
            var m = VRMath.ToMatrix(pose.mDeviceToAbsoluteTracking);
            t.localPosition = m.GetColumn(3);
            t.localRotation = VRMath.Rotation(m);
        }

        static Matrix4x4 Projection(EVREye eye, float near, float far)
        {
            float l = 0, r = 0, t = 0, b = 0;
            OpenVR.System.GetProjectionRaw(eye, ref l, ref r, ref t, ref b);
            float idx = 1f / (r - l), idy = 1f / (b - t);
            float sx = r + l, sy = b + t;
            var m = Matrix4x4.zero;
            m.m00 = 2f * idx; m.m02 = sx * idx;
            m.m11 = 2f * idy; m.m12 = sy * idy;
            m.m22 = -(far + near) / (far - near);
            m.m23 = -(2f * far * near) / (far - near);
            m.m32 = -1f;
            return m;
        }
    }
}
