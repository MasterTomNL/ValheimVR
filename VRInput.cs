using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using Valve.VR;

namespace ValheimVR
{
    /// <summary>
    /// SteamVR Input (action-based). Default Index bindings ship in bindings_knuckles.json;
    /// you can still rebind everything in SteamVR's binding UI.
    /// </summary>
    internal static class VRInput
    {
        public static bool Ready { get; private set; }
        public static Vector2 Move, Turn, PadRight, PadLeft;

        // Aim ("tip") poses in tracking space. Valid=false -> VRManager falls back to the raw device pose.
        public struct Pose { public bool Valid; public Vector3 Pos; public Quaternion Rot; public Vector3 Vel; }
        public static Pose LeftAim, RightAim;

        // Finger curl 0 (open) .. 1 (closed): thumb, index, middle, ring, pinky. From Index finger tracking.
        public static readonly float[] LeftCurl = new float[5], RightCurl = new float[5];
        public static bool LeftSkeletonValid, RightSkeletonValid;

        // A melee swing detected by VRManager injects a short "Attack" press.
        public static float SwingAttackUntil;
        /// <summary>Auto-crouch: Valheim's crouch is a toggle, so we send a short press when your real height crosses the threshold.</summary>
        public static float CrouchPulseUntil;

        /// <summary>False when SteamVR has no binding for our actions (e.g. an old/community binding is selected).</summary>
        public static bool AnyActionBound { get; private set; }

        const string Set = "/actions/main";
        static ulong padRightHandle, padLeftHandle;
        static ulong setHandle, moveHandle, turnHandle, aimL, aimR, skelL, skelR, hapL, hapR;
        static readonly Dictionary<string, ulong> digitalHandles = new Dictionary<string, ulong>();
        static readonly Dictionary<string, bool> now = new Dictionary<string, bool>();
        static readonly Dictionary<string, bool> prev = new Dictionary<string, bool>();

        // Must match actions.json
        static readonly string[] DigitalActions = {
            "attack", "secondary_attack", "block", "jump", "use", "inventory", "menu", "map", "crouch", "run",
            "grip_left", "grip_right"
        };

        // Valheim ZInput button name -> our action (names verified against assembly_valheim l-1.0.21).
        static readonly Dictionary<string, string> ValheimToAction = new Dictionary<string, string> {
            { "Attack", "attack" }, { "SecondaryAttack", "secondary_attack" }, { "Block", "block" },
            { "Jump", "jump" }, { "Use", "use" }, { "Inventory", "inventory" }, { "JoyMenu", "menu" },
            { "Map", "map" }, { "Crouch", "crouch" }, { "Run", "run" }, { "BuildMenu", "secondary_attack" },
        };
        // Buttons held when a menu closes (e.g. the trigger that picked a build piece) are ignored until released,
        // so picking a piece doesn't immediately place it.
        static readonly HashSet<string> heldFromUi = new HashSet<string>();
        static bool wasUiMode;
        static bool mapOpen;          // the large map was open when this frame's buttons were read
        static float lastBuildMenuPress = -10f;

        // These must not leak into the game while the laser pointer is driving a menu.
        static readonly HashSet<string> CombatButtons = new HashSet<string> { "Attack", "SecondaryAttack", "Block", "Jump", "Crouch", "Run" };

        public static void Init(string manifestPath)
        {
            var input = OpenVR.Input;
            var e = input.SetActionManifestPath(manifestPath);
            if (e != EVRInputError.None) { Plugin.Log.LogError("SetActionManifestPath: " + e + " (" + manifestPath + ")"); return; }

            input.GetActionSetHandle(Set, ref setHandle);
            foreach (var a in DigitalActions)
            {
                ulong h = 0;
                input.GetActionHandle(Set + "/in/" + a, ref h);
                digitalHandles[a] = h; now[a] = false; prev[a] = false;
            }
            input.GetActionHandle(Set + "/in/move", ref moveHandle);
            input.GetActionHandle(Set + "/in/turn", ref turnHandle);
            input.GetActionHandle(Set + "/in/pad_right", ref padRightHandle);
            input.GetActionHandle(Set + "/in/pad_left", ref padLeftHandle);
            input.GetActionHandle(Set + "/in/aim_left", ref aimL);
            input.GetActionHandle(Set + "/in/aim_right", ref aimR);
            input.GetActionHandle(Set + "/in/skeleton_left", ref skelL);
            input.GetActionHandle(Set + "/in/skeleton_right", ref skelR);
            input.GetActionHandle(Set + "/out/haptic_left", ref hapL);
            input.GetActionHandle(Set + "/out/haptic_right", ref hapR);
            Ready = true;
        }

        /// <summary>Call once per frame, right after WaitGetPoses.</summary>
        public static void Update()
        {
            if (!Ready) return;
            var input = OpenVR.Input;

            var active = new VRActiveActionSet_t[] {
                new VRActiveActionSet_t { ulActionSet = setHandle, ulRestrictedToDevice = OpenVR.k_ulInvalidInputValueHandle, nPriority = 0 }
            };
            input.UpdateActionState(active, (uint)Marshal.SizeOf(typeof(VRActiveActionSet_t)));

            uint dSize = (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t));
            bool anyBound = false;
            foreach (var a in DigitalActions)
            {
                prev[a] = now[a];
                var d = new InputDigitalActionData_t();
                input.GetDigitalActionData(digitalHandles[a], ref d, dSize, OpenVR.k_ulInvalidInputValueHandle);
                now[a] = d.bActive && d.bState;
                anyBound |= d.bActive;
            }

            Move = Analog(moveHandle);
            Turn = Analog(turnHandle);
            PadRight = Analog(padRightHandle);
            PadLeft = Analog(padLeftHandle);

            bool ui = VRUI.Instance != null && VRUI.Instance.UiMode;
            // SteamVR dashboard open (system button) or another app has the controllers: treat it like a menu, so
            // buttons still held when it closes (the trigger you clicked with) don't attack / release the rudder.
            if (!OpenVR.System.IsInputAvailable() || (OpenVR.Overlay != null && OpenVR.Overlay.IsDashboardVisible())) ui = true;
            if (wasUiMode && !ui) foreach (var a in DigitalActions) if (now[a]) heldFromUi.Add(a);
            wasUiMode = ui;
            // Right B / left B close the large map (see Down). Still held after that: no interact / inventory until released.
            bool wasMapOpen = mapOpen;
            mapOpen = Minimap.instance != null && Minimap.instance.m_mode == Minimap.MapMode.Large;
            if (wasMapOpen && !mapOpen) { ConsumeUntilReleased("use"); ConsumeUntilReleased("inventory"); }
            if (heldFromUi.Count > 0) heldFromUi.RemoveWhere(a => !now[a]);

            LeftAim = ReadPose(aimL);
            RightAim = ReadPose(aimR);
            AnyActionBound = anyBound || LeftAim.Valid || RightAim.Valid;
            LeftSkeletonValid = ReadCurl(skelL, LeftCurl);
            RightSkeletonValid = ReadCurl(skelR, RightCurl);
        }

        static Vector2 Analog(ulong h)
        {
            var d = new InputAnalogActionData_t();
            OpenVR.Input.GetAnalogActionData(h, ref d, (uint)Marshal.SizeOf(typeof(InputAnalogActionData_t)), OpenVR.k_ulInvalidInputValueHandle);
            return d.bActive ? new Vector2(d.x, d.y) : Vector2.zero;
        }

        static Pose ReadPose(ulong h)
        {
            var d = new InputPoseActionData_t();
            var e = OpenVR.Input.GetPoseActionDataForNextFrame(h, ETrackingUniverseOrigin.TrackingUniverseStanding, ref d,
                (uint)Marshal.SizeOf(typeof(InputPoseActionData_t)), OpenVR.k_ulInvalidInputValueHandle);
            if (e != EVRInputError.None || !d.bActive || !d.pose.bPoseIsValid) return default(Pose);
            var m = VRMath.ToMatrix(d.pose.mDeviceToAbsoluteTracking);
            return new Pose { Valid = true, Pos = m.GetColumn(3), Rot = VRMath.Rotation(m), Vel = VRMath.ToVector(d.pose.vVelocity) };
        }

        static bool ReadCurl(ulong h, float[] curl)
        {
            var s = new VRSkeletalSummaryData_t();
            if (OpenVR.Input.GetSkeletalSummaryData(h, EVRSummaryType.FromDevice, ref s) != EVRInputError.None) return false;
            curl[0] = s.flFingerCurl0; curl[1] = s.flFingerCurl1; curl[2] = s.flFingerCurl2; curl[3] = s.flFingerCurl3; curl[4] = s.flFingerCurl4;
            return true;
        }

        public static void Haptic(bool left, float seconds = 0.03f, float frequency = 120f, float amplitude = 0.5f)
        {
            if (!Ready) return;
            OpenVR.Input.TriggerHapticVibrationAction(left ? hapL : hapR, 0f, seconds, frequency, amplitude, OpenVR.k_ulInvalidInputValueHandle);
        }

        // ---- raw action state ----
        public static bool Action(string a) { bool v; return Ready && now.TryGetValue(a, out v) && v; }
        public static bool ActionDown(string a) { return Action(a) && !prev[a]; }

        // ---- Valheim button names ----
        static bool Map(string valheimButton, out string action)
        {
            action = null;
            if (!Ready || !ValheimToAction.TryGetValue(valheimButton, out action)) return false;
            bool ui = VRUI.Instance != null && VRUI.Instance.UiMode;
            if (valheimButton == "Jump" && VRCinema.Active) return true;   // A skips a cutscene
            if (CombatButtons.Contains(valheimButton) && ui) return false;
            if (mapOpen && (valheimButton == "Use" || valheimButton == "Inventory")) return false;   // these close the map
            // Spear: touching the right trackpad switches grips (VRWeapons) and its click does nothing; the right trigger
            // stabs, or throws in the throw grip.
            if (VRWeapons.SpearInRightHand && Plugin.SpearThrowGrip.Value && !ui)
            {
                if (valheimButton == "SecondaryAttack") { if (!VRWeapons.SpearThrowGrip) return false; action = "attack"; }
                else if (valheimButton == "Attack" && VRWeapons.SpearThrowGrip) return false;
            }
            // In menus the laser's right-click already toggles the build menu (Valheim binds BuildMenu to the right
            // mouse button too); sending it from here as well made the menu open and close in the same press.
            if (valheimButton == "BuildMenu" && ui) return false;
            // Pointing at a tamed creature you can saddle: the right trackpad click saddles it (VRInteract) instead.
            if ((valheimButton == "SecondaryAttack" || valheimButton == "BuildMenu") && VRInteract.SaddleTarget != null) return false;
            if (heldFromUi.Contains(action)) return false;
            return true;
        }

        /// <summary>Inventory open and the right thumb resting on the trackpad: craft x5 / split stacks (acts as Shift).</summary>
        public static bool InventoryThumbOnPad => Ready && PadRight.sqrMagnitude > 1e-6f && InventoryGui.IsVisible();

        /// <summary>Ignore this action (in the game) until it's released, e.g. a press the mod used for something else.</summary>
        public static void ConsumeUntilReleased(string action) { if (Ready && now.ContainsKey(action) && now[action]) heldFromUi.Add(action); }

        public static bool Held(string b)
        {
            if (b == "Attack" && (Time.time < SwingAttackUntil || VRBow.Drawing)) return true;
            if (b == "Block" && VRWeapons.ShieldRaised) return true;
            if (b == "Crouch" && Time.time < CrouchPulseUntil) return true;
            // Crafting: thumb on the right trackpad = Shift held, which Valheim's InventoryGui (UpdateRecipe /
            // OnCraftPressed) turns into "craft x5". Nothing else in the inventory reads AltPlace.
            if (b == "AltPlace" && InventoryThumbOnPad) return true;
            if (VRBuild.Active)
            {
                if (b == "Remove") return Action("block");
                if (b == "AltPlace") return VRBuild.AltPlace;   // keyboard path: "Shift held" = alternative placement on
                if (b == "Block" || b == "SecondaryAttack") return false;   // left trigger removes, trackpad opens the build menu
            }
            string a; return Map(b, out a) && now[a];
        }
        /// <summary>Frame on which the game should see a "GP" (elder power) press; set by touching the wrist button.</summary>
        public static int PowerPressFrame = -1;

        public static bool Down(string b)
        {
            if (b == "GP" && Time.frameCount == PowerPressFrame) return true;
            if (VRBuild.Active && b == "Remove") return ActionDown("block");
            if (b == "TabLeft" && Time.frameCount == VRBuild.PrevSnapFrame) return true;    // Player.UpdatePlacementGhost: previous snap point
            if (b == "TabRight" && Time.frameCount == VRBuild.NextSnapFrame) return true;   // next snap point
            // Large map: right B and left B close it, like the left trackpad (Minimap.Update toggles the map on "Map").
            if (b == "Map" && mapOpen && (ActionDown("use") || ActionDown("inventory"))) return true;
            string a;
            if (!(Map(b, out a) && now[a] && !prev[a])) return false;
            if (b == "BuildMenu")
            {
                if (Time.unscaledTime - lastBuildMenuPress < 0.4f) return false;   // trackpad clicks can bounce
                lastBuildMenuPress = Time.unscaledTime;
                VRBuild.OnBuildMenuOpened();
            }
            return true;
        }
        public static bool Up(string b)
        {
            if (VRBuild.Active && b == "Remove") return Ready && !now["block"] && prev["block"];
            string a; return Map(b, out a) && !now[a] && prev[a];
        }

    }
}
