using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    // ---- Drive the VR frame from the game camera, so the rig is placed AFTER the game moved the camera. ----
    [HarmonyPatch(typeof(GameCamera), "LateUpdate")]
    static class GameCamera_LateUpdate
    {
        static void Postfix() { if (VRManager.Instance != null) VRManager.Instance.Tick(); }
    }

    // ---- Feed SteamVR actions into Valheim's input layer (ZInput). Names verified against l-1.0.21. ----

    [HarmonyPatch(typeof(ZInput), "GetButton", typeof(string))]
    static class ZInput_GetButton
    {
        static void Postfix(string name, ref bool __result) { if (!__result && VRInput.Held(name)) __result = true; }
    }

    [HarmonyPatch(typeof(ZInput), "GetButtonDown", typeof(string))]
    static class ZInput_GetButtonDown
    {
        static void Postfix(string name, ref bool __result) { if (!__result && VRInput.Down(name)) __result = true; }
    }

    // Inventory: thumb on the right trackpad = Left Shift held, so clicking a stack opens Valheim's split dialog
    // (InventoryGrid.OnLeftDown: LeftShift/RightShift/JoyLTrigger -> Modifier.Split). Same touch as craft x5.
    [HarmonyPatch(typeof(ZInput), "GetKey", typeof(KeyCode), typeof(bool))]
    static class ZInput_GetKey
    {
        static void Postfix(KeyCode key, ref bool __result)
        {
            if (!__result && key == KeyCode.LeftShift && VRInput.InventoryThumbOnPad) __result = true;
        }
    }

    [HarmonyPatch(typeof(ZInput), "GetButtonUp", typeof(string))]
    static class ZInput_GetButtonUp
    {
        static void Postfix(string name, ref bool __result) { if (!__result && VRInput.Up(name)) __result = true; }
    }

    // PlayerController.FixedUpdate does: movedir.x += stick.x; movedir.z += stick.y (no sign flip), only while it takes input.
    [HarmonyPatch(typeof(ZInput), "GetJoyLeftStick")]
    static class ZInput_GetJoyLeftStick
    {
        static void Postfix(ref Vector2 __result)
        {
            var vr = VRManager.Instance;
            if (vr == null || !vr.Active || !VRInput.Ready) return;
            var m = vr.MoveVector();
            if (m != Vector2.zero) __result = m;
        }
    }

    // Valheim hides the local player when the game camera is close to it (its first-person mode). We put the game
    // camera at the headset, so without this you'd have no body, no arms and no weapons.
    [HarmonyPatch(typeof(Character), "SetVisible")]
    static class Character_SetVisible
    {
        static void Prefix(Character __instance, ref bool visible)
        {
            if (!visible && Plugin.ShowBody.Value && VRManager.Instance != null && VRManager.Instance.Active &&
                ReferenceEquals(__instance, Player.m_localPlayer)) visible = true;
        }
    }

    // Building: right stick flicks rotate the piece (Player.UpdatePlacement reads the scroll wheel).
    // Valheim's key hints ("Attack Mouse-1 / Block Mouse-2 / Dodge ...") only show keyboard/gamepad keys,
    // which mean nothing on VR controllers, and they ended up as a tiny strip on the ground in the headset.
    // UpdateHints hides every hint when m_keyHintsEnabled is false; force that off in VR without touching
    // the player's saved "Key hints" setting (so flat play is unaffected).
    [HarmonyPatch(typeof(KeyHints), "UpdateHints")]
    static class KeyHints_UpdateHints
    {
        static void Prefix(ref bool ___m_keyHintsEnabled) { ___m_keyHintsEnabled = false; }
    }

    [HarmonyPatch(typeof(ZInput), "GetMouseScrollWheel")]
    static class ZInput_GetMouseScrollWheel
    {
        static void Postfix(ref float __result)
        {
            if (!VRBuild.Active) return;
            float s = VRBuild.TakeScroll();
            if (s != 0f) __result = s;
        }
    }

    // Equipping a one-handed weapon (by any means: hotbar, inventory) also equips the first shield in the hotbar,
    // if your left hand is empty. Skipped while loading a character (triggerEquipEffects is false then).
    [HarmonyPatch(typeof(Humanoid), "EquipItem")]
    static class Humanoid_EquipItem
    {
        static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LeftItem = AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem");

        static void Postfix(Humanoid __instance, ItemDrop.ItemData item, bool triggerEquipEffects, bool __result)
        {
            if (!__result || !triggerEquipEffects || !Plugin.AutoEquipShield.Value || item == null) return;
            if (VRManager.Instance == null || !VRManager.Instance.Active || !ReferenceEquals(__instance, Player.m_localPlayer)) return;
            if (item.m_shared.m_itemType != ItemDrop.ItemData.ItemType.OneHandedWeapon || LeftItem(__instance) != null) return;
            var inv = __instance.GetInventory();
            if (inv == null) return;
            for (int x = 0; x < 8; x++)
            {
                var it = inv.GetItemAt(x, 0);
                if (it == null || it.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Shield) continue;
                if (!it.m_equipped) __instance.EquipItem(it);
                return;
            }
        }
    }

    // Interaction laser: Player.FindHoverObject raycasts from the game camera. Point the camera along the right
    // hand for just this call (audio, culling etc. keep using the headset pose).
    [HarmonyPatch(typeof(Player), "FindHoverObject")]
    static class Player_FindHoverObject
    {
        static void Prefix(Player __instance, out object __state)
        {
            __state = null;   // null = camera not moved
            var cam = GameCamera.instance;
            if (cam == null || !VRInteract.UseHandRay(__instance)) return;
            var t = cam.transform;
            __state = new Pose(t.position, t.rotation);
            var hand = VRManager.Instance.RightHand;
            t.SetPositionAndRotation(hand.position, hand.rotation);
        }

        static void Finalizer(object __state)
        {
            if (!(__state is Pose) || GameCamera.instance == null) return;
            var pose = (Pose)__state;
            GameCamera.instance.transform.SetPositionAndRotation(pose.position, pose.rotation);
        }
    }

    // Boss altars: pressing Use offers the required item straight from your inventory (no hotbar needed).
    [HarmonyPatch(typeof(OfferingBowl), "Interact")]
    static class OfferingBowl_Interact
    {
        static bool Prefix(OfferingBowl __instance, Humanoid user, bool hold, ref bool __result)
        {
            if (hold || !Plugin.OfferFromInventory.Value || __instance.m_useItemStands || __instance.m_bossItem == null) return true;
            if (VRManager.Instance == null || !VRManager.Instance.Active || !ReferenceEquals(user, Player.m_localPlayer)) return true;
            var item = Offerings.Find(user, i => i.m_shared.m_name == __instance.m_bossItem.m_itemData.m_shared.m_name);
            if (item == null) return true;   // vanilla message ("needs X")
            __result = __instance.UseItem(user, item);
            return false;
        }
    }

    // Altars built from item stands (e.g. dragon eggs): Use on an empty stand places a matching item from your inventory.
    // Only stands that accept a specific list of items, so ordinary trophy walls don't grab random loot.
    [HarmonyPatch(typeof(ItemStand), "Interact")]
    static class ItemStand_Interact
    {
        static readonly System.Reflection.MethodInfo CanAttach = AccessTools.Method(typeof(ItemStand), "CanAttach");

        static bool Prefix(ItemStand __instance, Humanoid user, bool hold, ref bool __result)
        {
            if (hold || !Plugin.OfferFromInventory.Value || __instance.HaveAttachment()) return true;
            if (__instance.m_supportedItems == null || __instance.m_supportedItems.Count == 0 || CanAttach == null) return true;
            if (VRManager.Instance == null || !VRManager.Instance.Active || !ReferenceEquals(user, Player.m_localPlayer)) return true;
            var item = Offerings.Find(user, i => (bool)CanAttach.Invoke(__instance, new object[] { i }));
            if (item == null) return true;
            __result = __instance.UseItem(user, item);
            return false;
        }
    }

    static class Offerings
    {
        public static ItemDrop.ItemData Find(Humanoid user, System.Func<ItemDrop.ItemData, bool> match)
        {
            var inv = user.GetInventory();
            if (inv == null) return null;
            foreach (var it in inv.GetAllItems())
                if (it != null && match(it)) return it;
            return null;
        }
    }

    // Two-handed bow: draw strength comes from how far you pull the string.
    [HarmonyPatch(typeof(Humanoid), "GetAttackDrawPercentage")]
    static class Humanoid_GetAttackDrawPercentage
    {
        static void Postfix(Humanoid __instance, ref float __result)
        {
            if (VRBow.Active && ReferenceEquals(__instance, Player.m_localPlayer)) __result = VRBow.DrawPercentage;
        }
    }

    // Don't force anything while ZInput is still constructing itself (that caused a NullReferenceException).
    [HarmonyPatch(typeof(ZInput), "Initialize")]
    static class ZInput_Initialize
    {
        static void Postfix() { VRManager.ZInputReady = true; Plugin.Log.LogDebug("ZInput initialized."); }
    }

    // Optional: pretend a gamepad is in use (off by default; the laser pointer needs mouse mode).
    [HarmonyPatch(typeof(ZInput), "IsGamepadActive")]
    static class ZInput_IsGamepadActive
    {
        static void Postfix(ref bool __result)
        {
            if (Plugin.ForceGamepadMode.Value && VRManager.ZInputReady && VRManager.Instance != null && VRManager.Instance.Active) __result = true;
        }
    }

    // ---- Aiming: projectiles (Attack.GetProjectileSpawnPoint) and melee direction (Attack.GetMeleeAttackDir)
    //      both ask Humanoid.GetAimDir. For the local player, answer with the controller's pointing direction. ----
    [HarmonyPatch(typeof(Humanoid), "GetAimDir")]
    static class Humanoid_GetAimDir
    {
        static void Postfix(Humanoid __instance, ref Vector3 __result)
        {
            var vr = VRManager.Instance;
            if (vr == null || !vr.Active || !ReferenceEquals(__instance, Player.m_localPlayer)) return;
            if (VRWeapons.AimOverride.HasValue) { __result = VRWeapons.AimOverride.Value; return; }
            if (VRBow.Active) { __result = VRBow.AimDirection; return; }
            if (!Plugin.AimWithController.Value) return;
            var hand = vr.AimHand;
            if (hand == null || !hand.gameObject.activeInHierarchy) return;
            __result = hand.forward;
        }
    }

    // Portals, signs and pet renaming: open SteamVR's keyboard automatically when TextInput appears,
    // and commit text to the portal/sign on Done.
    [HarmonyPatch(typeof(TextInput), "Show")]
    static class TextInput_Show
    {
        static void Postfix(TextInput __instance, string topic, string text, int charLimit)
        {
            if (!Plugin.UseVRKeyboard.Value || VRManager.Instance == null || !VRManager.Instance.Active) return;
            VRKeyboard.OpenForTextInput(__instance, topic, text, charLimit);
        }
    }

    [HarmonyPatch(typeof(TextInput), "Hide")]
    static class TextInput_Hide
    {
        static void Postfix()
        {
            VRKeyboard.OnTextInputHidden();
        }
    }

    // ---- Steering a ship (or riding/any doodad): vanilla lets go when attack or secondary attack is pressed. In VR
    // the trigger is pressed for many other reasons (SteamVR screenshot = system button + trigger, clicking in the
    // SteamVR dashboard, reaching for things), so only Use (or jump/dodge) lets go here.
    [HarmonyPatch(typeof(Player), "SetControls")]
    static class Player_SetControls_KeepRudder
    {
        static readonly AccessTools.FieldRef<Player, IDoodadController> Doodad =
            AccessTools.FieldRefAccess<Player, IDoodadController>("m_doodadController");

        static void Prefix(Player __instance, ref bool attack, ref bool secondaryAttack)
        {
            if (__instance != Player.m_localPlayer || Doodad(__instance) == null) return;
            attack = false;
            secondaryAttack = false;
        }
    }

    // ---- Riding: the left stick drives the animal (see VRManager.RideUpdate). Vanilla Sadle.ApplyControlls is
    // cruise control (W = walk and keep walking, S = stop, steering = where you look). Here it follows the stick
    // directly: forward = walk (run with the run button), back = reverse (new speed value, see Sadle_UpdateRiding),
    // sideways only = turn on the spot, released = stop. Speeds: 0 Stop, 1 Walk, 2 Run, 3 Turn, 4 NoChange.
    [HarmonyPatch(typeof(Sadle), "ApplyControlls")]
    static class Sadle_ApplyControlls
    {
        internal const int Reverse = 5;
        static readonly AccessTools.FieldRef<Sadle, ZNetView> NView = AccessTools.FieldRefAccess<Sadle, ZNetView>("m_nview");
        static int lastSpeed;

        static bool Prefix(Sadle __instance, bool run, bool autoRun)
        {
            if (VRManager.RidingSaddle == null || !ReferenceEquals(__instance, VRManager.RidingSaddle)) return true;
            var player = Player.m_localPlayer;
            var nview = NView(__instance);
            if (player == null || nview == null || !nview.IsValid()) return false;
            float skill = player.GetSkills().GetSkillFactor((Skills.SkillType)110);   // Ride
            Vector2 s = VRInput.Move;
            Vector3 dir = Quaternion.Euler(0f, VRManager.RideYaw, 0f) * Vector3.forward;
            int speed;
            if (s.y > 0.3f) speed = run || autoRun ? 2 : 1;
            else if (s.y < -0.3f) speed = Reverse;
            else if (Mathf.Abs(s.x) > 0.3f) speed = 3;
            else speed = 0;
            // RPC_Controls ignores Turn while walking/running: stop first.
            if (speed == 3 && (lastSpeed == 1 || lastSpeed == 2)) nview.InvokeRPC("Controls", dir, 0, skill);
            nview.InvokeRPC("Controls", dir, speed, skill);
            lastSpeed = speed;
            return false;
        }
    }

    // ---- Reverse (speed 5, only sent by this mod): vanilla UpdateRiding does nothing for it (but still keeps the AI
    // from taking over). Back the animal up slowly while it keeps facing the steered heading (creatures turn to their
    // look direction, not their move direction: Character.AlwaysRotateCamera is true for non-players).
    [HarmonyPatch(typeof(Sadle), nameof(Sadle.UpdateRiding))]
    static class Sadle_UpdateRiding
    {
        static readonly System.Reflection.FieldInfo SpeedField = AccessTools.Field(typeof(Sadle), "m_speed");   // enum Speed is private
        static readonly AccessTools.FieldRef<Sadle, Vector3> ControlDir = AccessTools.FieldRefAccess<Sadle, Vector3>("m_controlDir");
        static readonly AccessTools.FieldRef<Sadle, Character> Char = AccessTools.FieldRefAccess<Sadle, Character>("m_character");
        static void Postfix(Sadle __instance, bool __result)
        {
            var ch = Char(__instance);
            if (!__result || System.Convert.ToInt32(SpeedField.GetValue(__instance)) != Sadle_ApplyControlls.Reverse || ch == null) return;
            Vector3 dir = ControlDir(__instance); dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = ch.transform.forward;
            dir.Normalize();
            ch.SetLookDir(dir, 0f);
            ch.SetRun(false);
            ch.SetMoveDir(-ch.transform.forward * Plugin.RideReverseSpeed.Value);
        }
    }

    // ---- Large map open: the left stick pans the map (Minimap.UpdateMap) and must not also walk the character.
    // Vanilla only blocks player input under an open map in gamepad mode; the laser keeps the game in mouse mode.
    [HarmonyPatch(typeof(PlayerController), "TakeInput")]
    static class PlayerController_TakeInput_Map
    {
        static void Postfix(ref bool __result)
        {
            if (__result && VRManager.Instance != null && VRManager.Instance.Active && Minimap.IsOpen()) __result = false;
        }
    }

    // ---- Large map: clicks (pins, pings, removing pins, dragging) landed in the top-right corner of the visible map.
    // Minimap converts the pointer position with a null camera, which is only right for overlay canvases. Ours are
    // rendered by the UI camera, so the result was far outside the map and got clamped to its corner.
    // Fill in the canvas's own camera whenever a caller passes none.
    [HarmonyPatch(typeof(RectTransformUtility), nameof(RectTransformUtility.ScreenPointToLocalPointInRectangle))]
    static class RectTransformUtility_ScreenPointToLocal_CanvasCamera
    {
        static void Prefix(RectTransform rect, ref Camera cam)
        {
            if (cam != null || rect == null) return;
            var canvas = rect.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            canvas = canvas.rootCanvas;
            if (canvas.renderMode == RenderMode.ScreenSpaceCamera) cam = canvas.worldCamera;
        }
    }

    // ---- Main menu > Cinematics: vanilla instantiates each entry at the scene root and then sets transform.parent
    // (world position kept). On a flat overlay canvas that's harmless; on our camera-space VR canvas the entries end
    // up at a wrong depth/rotation, outside what the UI camera sees, so the list looked empty. The layout group only
    // fixes x/y, so reset the rest after the list is built.
    [HarmonyPatch(typeof(FejdStartup), nameof(FejdStartup.OnCinematics))]
    static class FejdStartup_OnCinematics_FixEntries
    {
        static void Prefix(FejdStartup __instance, out Transform __state)
        {
            // The entry templates are destroyed at the end of OnCinematics; grab their list parent first.
            __state = __instance.m_cinematicsEntry != null ? __instance.m_cinematicsEntry.transform.parent : null;
        }

        static void Postfix(Transform __state)
        {
            if (__state == null) return;
            foreach (Transform child in __state)
            {
                var p = child.localPosition;
                child.localPosition = new Vector3(p.x, p.y, 0f);
                child.localRotation = Quaternion.identity;
                child.localScale = Vector3.one;
            }
        }
    }

    // ---- Interact while building: vanilla Player.UpdateHover clears the hover target in place mode (hammer, hoe,
    // cultivator), so Use does nothing until you put the tool away. In VR that's a lot of fiddling just to open a
    // door, so look for a target anyway (with the right-hand ray, see Player_FindHoverObject).
    [HarmonyPatch(typeof(Player), "UpdateHover")]
    static class Player_UpdateHover_WhileBuilding
    {
        delegate void FindHover(Player p, out GameObject hover, out Character hoverCreature);
        static readonly FindHover Find = AccessTools.MethodDelegate<FindHover>(AccessTools.Method(typeof(Player), "FindHoverObject"));
        static readonly AccessTools.FieldRef<Player, GameObject> Hovering = AccessTools.FieldRefAccess<Player, GameObject>("m_hovering");
        static readonly AccessTools.FieldRef<Player, Character> HoveringCreature = AccessTools.FieldRefAccess<Player, Character>("m_hoveringCreature");
        static readonly AccessTools.FieldRef<Player, IDoodadController> Doodad = AccessTools.FieldRefAccess<Player, IDoodadController>("m_doodadController");

        static void Postfix(Player __instance)
        {
            if (!Plugin.InteractWhileBuilding.Value || __instance != Player.m_localPlayer || !__instance.InPlaceMode()) return;
            if (__instance.IsDead() || Doodad(__instance) != null) return;
            if (VRUI.Instance != null && VRUI.Instance.UiMode) return;   // build menu / inventory open
            Find(__instance, out Hovering(__instance), out HoveringCreature(__instance));
        }
    }
}
