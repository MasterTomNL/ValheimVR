using System.Collections.Generic;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// Weapon try-out in the main menu (Fejd): shows the game's own weapon prefabs on the
    /// controllers so grips and scales can be tested without starting a world. Fejd
    /// (FejdStartup.SetupObjectDB) builds a full ObjectDB right in the menu scene, so every
    /// item prefab is available there; we attach it the same way VisEquipment.AttachItem does
    /// (instantiate the prefab's "attach" child onto the hand, plus its "equipoffset"
    /// correction), but onto the VR controller transform.
    ///
    /// Flick the right stick up/down to cycle weapons - the same gesture as the in-game hotbar
    /// (VRManager.HandleHotbar). While the laser points at the menu the gesture scrolls the
    /// panel instead (VRUI), so swapping is paused then.
    /// </summary>
    internal static class VRMenuWeapons
    {
        class Hand
        {
            public GameObject root;                     // container GO on the controller
            public readonly List<GameObject> weapons = new List<GameObject>();
            public int index;                           // which weapon is shown (-1 = none)
        }

        static readonly Hand right = new Hand();
        static bool armed = true;                       // stick has to return to centre between flicks
        static readonly HashSet<string> missingLogged = new HashSet<string>();
        static string configSignature = "";            // list + position + rotation, to notice config edits
        static float fireCooldownUntil;
        static readonly List<GameObject> flyers = new List<GameObject>();   // fired projectiles still in flight
        static readonly HashSet<string> fireWarned = new HashSet<string>();

        /// <summary>Prefab names resolved from ObjectDB (in manifest order), built once.</summary>
        static readonly List<string> names = new List<string>();

        public static void Hide()
        {
            if (right.root != null && right.root.activeSelf) right.root.SetActive(false);
            right.index = -1;
            armed = true;
        }

        static void DestroyAll()
        {
            if (right.root != null) Object.Destroy(right.root);
            right.root = null;
            right.weapons.Clear();
            right.index = -1;
        }

        public static void Update(VRManager vr)
        {
            UpdateFlyers();
            // Only in the main menu (Fejd), with the menu panel up, and never during a cutscene.
            bool active = Plugin.MenuWeapons.Value && FejdStartup.instance != null &&
                          VRUI.Instance != null && VRUI.Instance.UiMode && !VRCinema.Active;
            if (!active) { Hide(); return; }

            // Config edits take effect live (BepInEx applies them as soon as the file changes).
            string sig = Plugin.MenuWeaponList.Value + "|" + Plugin.MenuWeaponPosition.Value + "|" +
                         Plugin.MenuWeaponRotation.Value;
            if (sig != configSignature)
            {
                configSignature = sig;
                DestroyAll();   // rebuilt below
            }
            if (right.root == null)
            {
                Build(vr);
                if (right.weapons.Count == 0) { Hide(); return; }   // no ObjectDB yet (or bad names): retried next frame
            }
            right.root.SetActive(true);
            if (right.index < 0) { right.index = 0; Show(); }

            // Cycle with the right stick, like the in-game hotbar. While the laser points at
            // the panel that axis scrolls the menu, so don't fire (and don't stay armed past
            // a flick that happened while pointing).
            bool pointing = VRUI.Instance != null && VRUI.Instance.LaserHit;
            float y = VRInput.Turn.y;
            if (pointing) { armed = false; return; }
            if (armed && Mathf.Abs(y) > 0.75f)
            {
                armed = false;
                right.index = (right.index + (y > 0 ? 1 : -1) + right.weapons.Count) % right.weapons.Count;
                Show();
                VRInput.Haptic(false, 0.02f, 160f, 0.3f);
                Plugin.Log.LogInfo("Menu weapons: showing '" + names[right.index] + "' (" +
                    (right.index + 1) + "/" + right.weapons.Count + ")");
            }
            else if (Mathf.Abs(y) < 0.3f) armed = true;

            // Fire with the trigger while it is NOT pointing at the menu panel (pointing at the
            // panel, the trigger clicks the menu). Uncompressed hold = one shot per cooldown.
            if (Plugin.MenuWeaponFire.Value && right.index >= 0 && !VRUI.Instance.LaserHit &&
                VRInput.Action("attack") && Time.unscaledTime >= fireCooldownUntil)
            {
                fireCooldownUntil = Time.unscaledTime + 0.45f;
                Fire(vr);
            }
        }

        static void Build(VRManager vr)
        {
            DestroyAll();
            names.Clear();
            var db = ObjectDB.instance;
            if (db == null) return;

            right.root = new GameObject("VRMenuWeapons");
            right.root.transform.SetParent(vr.RightHand, false);

            foreach (string raw in Plugin.MenuWeaponList.Value.Split(','))
            {
                string name = raw.Trim();
                if (name.Length == 0) continue;
                var prefab = db.GetItemPrefab(name);
                if (prefab == null)
                {
                    if (missingLogged.Add(name))
                        Plugin.Log.LogWarning("Menu weapons: item prefab '" + name + "' not found in ObjectDB - skipping.");
                    continue;
                }
                // Same attachment as VisEquipment.AttachItem: the "attach" child onto the hand,
                // plus the prefab's own "equipoffset" correction.
                Transform attach = prefab.transform.Find("attach");
                if (attach == null)
                {
                    if (missingLogged.Add(name)) Plugin.Log.LogWarning("Menu weapons: '" + name + "' has no 'attach' child - skipping.");
                    continue;
                }
                GameObject go = Object.Instantiate(attach.gameObject, right.root.transform, false);
                go.SetActive(true);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                var eo = prefab.transform.Find("equipoffset");
                if (eo != null)
                {
                    go.transform.localPosition += eo.position;
                    go.transform.localRotation *= eo.rotation;
                }
                // Optional extra alignment on top of the in-game grip (config hot-reloads live).
                go.transform.localPosition += Plugin.MenuWeaponPosition.Value;
                go.transform.localRotation *= Quaternion.Euler(Plugin.MenuWeaponRotation.Value);
                right.weapons.Add(go);
                names.Add(name);
            }

            Plugin.Log.LogInfo("Menu weapons: " + right.weapons.Count + " weapon(s) ready on the right controller" +
                (right.weapons.Count == 0 ? "" : "; press the right stick to cycle."));
        }

        static void Show()
        {
            for (int i = 0; i < right.weapons.Count; i++)
                if (right.weapons[i] != null) right.weapons[i].SetActive(i == right.index);
        }

        // ---------------------------------------------------------------- firing
        // The game's own projectiles are network-synced (ZNetView + ZDO) and destroy themselves
        // in the menu because the netcode (ZDOMan) doesn't exist there. So: instantiate the
        // projectile prefab's visuals, strip its netcode and any real-damage components, and
        // fly it ourselves with gravity like the game does. Cosmetic only - nothing in the
        // menu can take damage anyway.

        static void Fire(VRManager vr)
        {
            string name = names[right.index];
            var db = ObjectDB.instance;
            var prefab = db != null ? db.GetItemPrefab(name) : null;
            var item = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
            var proj = item != null && item.m_itemData != null && item.m_itemData.m_shared != null
                ? item.m_itemData.m_shared.m_attack != null ? item.m_itemData.m_shared.m_attack.m_attackProjectile : null
                : null;
            if (proj == null)
            {
                if (fireWarned.Add(name))
                    Plugin.Log.LogInfo("Menu weapons: '" + name + "' has no projectile prefab - nothing to fire.");
                VRInput.Haptic(false, 0.05f, 80f, 0.2f);
                return;
            }

            var go = Object.Instantiate(proj, vr.AimHand.position, Quaternion.LookRotation(vr.AimHand.forward));
            // The network view manages ownership + RPCs and has nothing to talk to: remove it.
            foreach (var nv in go.GetComponentsInChildren<ZNetView>(true)) Object.Destroy(nv);
            // Damage/impact logic depends on the netcode; the visuals must not keep half of it.
            foreach (var c in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                string t = c.GetType().Name;
                if (t == "Projectile" || t == "LineConnect") Object.Destroy(c);
            }
            // A leftover rigidbody would fall on its own and fight our mover.
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(rb);
            flyers.Add(go);
            vr.StartCoroutine(Fly(go, vr.AimHand.forward * Plugin.MenuWeaponSpeed.Value));
            VRInput.Haptic(false, 0.05f, 120f, 0.7f);
            Plugin.Log.LogInfo("Menu weapons: fired '" + name + "' (" + proj.name + ") at " +
                Plugin.MenuWeaponSpeed.Value.ToString("F0") + " m/s.");
        }

        static System.Collections.IEnumerator Fly(GameObject go, Vector3 vel)
        {
            Vector3 p = go.transform.position;
            float t = 0f;
            // Like the game's Projectile.FixedUpdate: gravity until terminal velocity.
            while (go != null && (t += Time.deltaTime) < 12f)   // the menu has no floor: don't fly forever
            {
                yield return null;
                float dt = Time.deltaTime;
                vel += Physics.gravity * dt;
                vel -= vel.normalized * (vel.sqrMagnitude * 0.01f * dt);   // drag, roughly the game's
                p += vel * dt;
                go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(vel));
                if (Physics.CheckSphere(p, 0.15f, -1, QueryTriggerInteraction.Ignore)) break;   // hit something solid
            }
            if (go != null) Object.Destroy(go, 8f);   // let trails/effects fade, then clean up
        }

        static void UpdateFlyers()
        {
            for (int i = flyers.Count - 1; i >= 0; i--)
                if (flyers[i] == null) flyers.RemoveAt(i);
        }
    }
}
