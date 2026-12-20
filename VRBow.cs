using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// Two-handed bow: with a bow in the left hand, bring the right hand to the bow, squeeze the right grip
    /// to grab the string, pull back, release the grip to shoot. Arrows fly from the string hand through the
    /// bow hand; draw strength follows how far you pull. (The right trigger still works the normal way.)
    /// </summary>
    internal static class VRBow
    {
        public static bool Drawing { get; private set; }
        static float pull, releasedAt = -10f;
        static Vector3 lastAim;

        /// <summary>True while drawing and briefly after release (the shot is fired a moment later by the game).</summary>
        public static bool Active => Drawing || Time.time - releasedAt < 0.6f;
        public static Vector3 AimDirection => lastAim;
        public static float DrawPercentage => Mathf.Clamp01(pull / Mathf.Max(0.1f, Plugin.BowDrawLength.Value));

        public static void Reset() { if (Drawing) releasedAt = Time.time; Drawing = false; VRArrow.Hide(); }

        public static void Update(VRManager vr, bool uiMode)
        {
            bool canDraw = Plugin.PhysicalBow.Value && !uiMode && VRWeapons.BowInLeftHand && !VRWeapons.GrappleInLeftHand &&
                           vr.LeftHand.gameObject.activeInHierarchy && vr.RightHand.gameObject.activeInHierarchy;
            bool grip = VRInput.Action("grip_right");
            if (!canDraw) { if (Drawing) Release(); return; }

            Vector3 bow = vr.LeftHand.position, str = vr.RightHand.position;
            if (!Drawing)
            {
                if (VRInput.ActionDown("grip_right") && Vector3.Distance(bow, str) < 0.25f)
                {
                    Drawing = true;
                    VRArrow.Grab();   // show the equipped arrow in the string hand while drawing
                    VRInput.Haptic(false, 0.03f, 100f, 0.6f);
                }
                return;
            }

            if (!grip) { Release(); return; }
            float newPull = Vector3.Distance(bow, str);
            if (Mathf.FloorToInt(newPull * 20f) != Mathf.FloorToInt(pull * 20f)) VRInput.Haptic(false, 0.01f, 200f, 0.15f + 0.5f * DrawPercentage);
            pull = newPull;
            if (pull > 0.05f) lastAim = (bow - str).normalized;
            VRArrow.Update(vr);
        }

        static void Release()
        {
            Drawing = false;
            releasedAt = Time.time;
            VRArrow.Hide();   // the game spawns the real arrow a moment later
            VRInput.Haptic(true, 0.05f, 80f, 0.7f);
            VRInput.Haptic(false, 0.05f, 80f, 0.7f);
        }
    }
}
