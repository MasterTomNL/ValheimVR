using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// Hand-based building. With the hammer/hoe/cultivator out, the game's placement ray (it uses the game
    /// camera's position and forward) comes from your right hand instead of your head, with a laser showing it.
    /// Swipe the right trackpad to rotate the piece, trigger places, left trigger removes, right trackpad press opens the build menu.
    /// Left trackpad: swipe up/down for the previous/next snap point, rest the thumb on it (no swipe) to free-place.
    /// The right stick keeps cycling the hotbar, so you can switch away from the hammer.
    /// </summary>
    internal static class VRBuild
    {
        public static bool Active { get; private set; }
        static int pendingScroll;
        static bool padTouching;
        static float padAnchor;
        static LineRenderer laser;

        // Left trackpad swipes (snap point / alternative placement)
        static bool leftTouching, leftSwiped;
        static float leftTouchStart;
        static Vector2 leftAnchor, leftStart;
        /// <summary>Frame on which the game should see a TabLeft / TabRight press (Player.UpdatePlacementGhost steps the snap point).</summary>
        public static int PrevSnapFrame = -1, NextSnapFrame = -1;
        /// <summary>Free placement while the thumb rests on the left pad (sets Player.m_altPlace; reported to the game as "AltPlace" held).</summary>
        public static bool AltPlace { get; private set; }
        static readonly AccessTools.FieldRef<Player, bool> AltPlaceField = AccessTools.FieldRefAccess<Player, bool>("m_altPlace");

        /// <summary>Consumed by the ZInput.GetMouseScrollWheel patch (one "notch" per stick flick).</summary>
        public static float TakeScroll()
        {
            if (pendingScroll == 0) return 0f;
            float v = pendingScroll; pendingScroll = 0; return v;
        }

        static bool hintShown;

        /// <summary>First time the build menu opens: tell the player how to pick a piece.</summary>
        public static void OnBuildMenuOpened()
        {
            if (hintShown || MessageHud.instance == null) return;
            hintShown = true;
            MessageHud.instance.ShowMessage(MessageHud.MessageType.Center,
                "Point at a piece and pull the trigger to pick it. Trackpad press or A closes the menu.");
        }

        public static void Disable() { Active = false; padTouching = false; leftTouching = false; AltPlace = false; ShowLaser(false); }

        public static void Update(Player p, VRManager vr, bool uiMode)
        {
            Active = Plugin.HandBuilding.Value && !uiMode && p.InPlaceMode() && vr.RightHand.gameObject.activeInHierarchy;
            if (!Active)
            {
                if (AltPlace && p != null) AltPlaceField(p) = false;
                padTouching = false; leftTouching = false; AltPlace = false; ShowLaser(false); return;
            }
            UpdateLeftPad(p);

            // Swipe up/down on the right trackpad to rotate (one step per third of the pad). Pressing it opens the build menu.
            var pad = VRInput.PadRight;
            bool touching = pad.sqrMagnitude > 1e-6f;
            if (!touching) padTouching = false;
            else if (!padTouching) { padTouching = true; padAnchor = pad.y; }
            else if (Mathf.Abs(pad.y - padAnchor) > 0.33f)
            {
                pendingScroll = pad.y > padAnchor ? 1 : -1;
                padAnchor = pad.y;
                VRInput.Haptic(false, 0.02f, 160f, 0.3f);
            }

            var hand = vr.RightHand;
            float len = 8f;
            RaycastHit hit;
            if (Physics.Raycast(hand.position, hand.forward, out hit, 50f, ~0, QueryTriggerInteraction.Ignore)) len = hit.distance;
            ShowLaser(true);
            laser.SetPosition(0, hand.position);
            laser.SetPosition(1, hand.position + hand.forward * len);
        }

        /// <summary>
        /// Left trackpad: a vertical swipe steps the snap point (one step per ~40% of the pad, so a long swipe can
        /// step more than once). Resting the thumb on the pad without swiping = free placement (Valheim's
        /// "alternative placement", Shift on keyboard), for as long as it rests there. It only kicks in after a short
        /// still moment so the start of a swipe doesn't flick it on, and a swipe cancels it for the rest of that touch.
        /// Pressing the pad still opens the map (that's a click, not a touch).
        /// </summary>
        static void UpdateLeftPad(Player p)
        {
            bool wasAlt = AltPlace;
            var pad = VRInput.PadLeft;
            bool touching = pad.sqrMagnitude > 1e-6f;
            if (!touching) leftTouching = false;
            else if (!leftTouching) { leftTouching = true; leftSwiped = false; leftTouchStart = Time.time; leftAnchor = pad; leftStart = pad; }
            else
            {
                float dy = pad.y - leftAnchor.y;
                if (Mathf.Abs(dy) > 0.4f)
                {
                    if (dy > 0f) NextSnapFrame = Time.frameCount + 1;   // the game reads input in the next frame's Player.Update
                    else PrevSnapFrame = Time.frameCount + 1;
                    leftAnchor = pad;
                    leftSwiped = true;
                    VRInput.Haptic(true, 0.02f, 160f, 0.3f);
                }
                else if ((pad - leftStart).magnitude > 0.15f && Time.time - leftTouchStart < 0.2f) leftSwiped = true;   // moving = starting a swipe
            }

            AltPlace = leftTouching && !leftSwiped && Time.time - leftTouchStart >= 0.2f;
            // Set the game's flag too (it's what the snapping icon shows, and the only path in gamepad mode).
            AltPlaceField(p) = AltPlace;
            if (AltPlace != wasAlt) VRInput.Haptic(true, AltPlace ? 0.03f : 0.015f, 120f, AltPlace ? 0.4f : 0.2f);
        }

        /// <summary>Pose for GameCamera while building (Player.PieceRayTest raycasts from it).</summary>
        public static void GetRay(VRManager vr, out Vector3 pos, out Quaternion rot)
        {
            pos = vr.RightHand.position;
            rot = vr.RightHand.rotation;
        }

        static void ShowLaser(bool on)
        {
            if (laser == null)
            {
                if (!on) return;
                var go = new GameObject("VRBuildLaser");
                Object.DontDestroyOnLoad(go);
                laser = go.AddComponent<LineRenderer>();
                laser.useWorldSpace = true;
                laser.positionCount = 2;
                laser.startWidth = 0.005f; laser.endWidth = 0.003f;
                laser.shadowCastingMode = ShadowCastingMode.Off;
                laser.receiveShadows = false;
                laser.material = new Material(Shader.Find("UI/Default"));
                laser.startColor = new Color(1f, 0.85f, 0.4f, 0.8f);
                laser.endColor = new Color(1f, 0.85f, 0.4f, 0.2f);
            }
            if (laser.gameObject.activeSelf != on) laser.gameObject.SetActive(on);
        }
    }
}
