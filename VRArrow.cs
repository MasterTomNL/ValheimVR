using System.Collections.Generic;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// Nocked arrow: while drawing the physical bow, the visual of the arrow the game would actually fire
    /// (Player.GetAmmoItem, so it matches the selected ammo type) is held at the string hand and points
    /// along the aim line, so grabbing the string feels like grabbing the arrow. Destroyed on release;
    /// the game spawns its own projectile there as usual. Valheim has no nocked-arrow visual of its own
    /// (not even in third person), so the model comes from the ammo item's drop prefab.
    /// </summary>
    internal static class VRArrow
    {
        static GameObject visual;
        static GameObject builtFrom;          // prefab the visual was built from
        static Quaternion toShaft = Quaternion.identity;  // maps the arrow's +Z onto its shaft axis
        static Vector3 tailLocal;             // nock end, in the visual's local space
        static bool valid;
        static bool loggedFirstUpdate;

        // Player.GetAmmoItem only returns EXPLICITLY equipped ammo; the game fires via Attack.FindAmmo,
        // which falls back to the first matching ammo in the inventory. Use the same lookup.
        delegate ItemDrop.ItemData FindAmmoFn(Humanoid character, ItemDrop.ItemData weapon);
        static readonly FindAmmoFn FindAmmo =
            HarmonyLib.AccessTools.MethodDelegate<FindAmmoFn>(HarmonyLib.AccessTools.Method(typeof(Attack), "FindAmmo"));
        static readonly HarmonyLib.AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LeftItem =
            HarmonyLib.AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem");

        /// <summary>Build the arrow visual for the player's equipped ammo (once per draw).</summary>
        public static void Grab()
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            var bow = LeftItem(p) ?? p.GetCurrentWeapon();
            ItemDrop.ItemData ammo = null;
            try { ammo = bow != null ? FindAmmo(p, bow) : null; }
            catch (System.Exception e) { Plugin.Log.LogWarning("Nocked arrow: FindAmmo failed: " + e.Message); }
            if (ammo == null) ammo = p.GetAmmoItem();
            // Prefer the projectile (the arrow that actually flies): Projectile.FixedUpdate sets its rotation to
            // LookRotation(velocity), so its +Z is tip-first by construction. The drop model (the item lying on
            // the ground) has no such convention, so it's only a fallback with the tip guessed from the mesh bulk.
            var proj = ammo != null && ammo.m_shared.m_attack != null ? ammo.m_shared.m_attack.m_attackProjectile : null;
            var drop = ammo != null ? (ammo.m_dropPrefab ?? PrefabFor(ammo)) : null;
            var want = proj ?? drop;
            if (visual != null && want != builtFrom) Hide();
            if (visual != null) return;
            if (want == null)
            {
                Plugin.Log.LogDebug("Nocked arrow: no ammo model (bow " + (bow != null ? bow.m_shared.m_name : "none") +
                                   ", ammo " + (ammo != null ? ammo.m_shared.m_name : "none") + ")");
                return;
            }

            if (proj != null && TryBuild(proj, true)) return;
            if (drop != null && drop != proj && TryBuild(drop, false)) return;
            Plugin.Log.LogDebug("Nocked arrow: no usable shaft for " + ammo.m_shared.m_name);
        }

        static bool TryBuild(GameObject src, bool tipIsPlusZ)
        {
            builtFrom = src;
            visual = new GameObject("VRArrowNocked");
            int made = CopyMeshes(src, visual.transform);
            bool ok;
            try { ok = made > 0 && Analyze(visual.transform, tipIsPlusZ); }
            catch (System.Exception e) { Plugin.Log.LogWarning("Nocked arrow: " + e.Message); ok = false; }
            if (!ok)
            {
                Plugin.Log.LogDebug("Nocked arrow: no usable shaft in " + src.name + " (" + made + " meshes)");
                Hide();
                builtFrom = null;
                return false;
            }
            loggedFirstUpdate = false;
            Plugin.Log.LogDebug("Nocked arrow visual: " + src.name + (tipIsPlusZ ? " (projectile)" : " (drop model)") + ", meshes " + made);
            return true;
        }

        /// <summary>
        /// Minimal visual clone: instantiating the prefab would run ZNetView.Awake and register a real, saved
        /// world object (which ZNetScene then culls/respawns). So copy only meshes and materials - only parts
        /// that are actually shown on the prefab (skips hidden style variants / piece objects), and for LOD
        /// groups only the most detailed level, so nothing is drawn twice.
        /// </summary>
        static int CopyMeshes(GameObject want, Transform into)
        {
            var skip = new HashSet<Renderer>();
            foreach (var lod in want.GetComponentsInChildren<LODGroup>(true))
            {
                var levels = lod.GetLODs();
                for (int i = 1; i < levels.Length; i++)
                    foreach (var lr in levels[i].renderers) if (lr != null) skip.Add(lr);
            }
            var rootInv = want.transform.worldToLocalMatrix;
            int made = 0;
            // (includeInactive + own check: activeInHierarchy is unreliable on prefab assets outside a scene)
            foreach (var mf in want.GetComponentsInChildren<MeshFilter>(true))
            {
                var src = mf.transform;
                var ren = src.GetComponent<MeshRenderer>();
                if (mf.sharedMesh == null || ren == null || !ren.enabled || skip.Contains(ren) || !ShownIn(src, want.transform)) continue;
                var node = new GameObject("part");
                node.transform.SetParent(into, false);
                // Pose relative to the prefab ROOT (parents' offsets/rotations/scales included), not the direct parent.
                var m = rootInv * src.localToWorldMatrix;
                node.transform.localPosition = m.GetColumn(3);
                node.transform.localRotation = m.rotation;
                node.transform.localScale = m.lossyScale;
                node.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                var r = node.AddComponent<MeshRenderer>();
                r.sharedMaterials = ren.sharedMaterials;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                made++;
            }
            return made;
        }

        public static void Update(VRManager vr)
        {
            if (visual == null || !valid) return;
            var hand = vr.RightHand;
            if (hand == null || !hand.gameObject.activeInHierarchy) return;

            // Tail at the string hand (slightly above the palm, where the fingers hold the nock),
            // shaft along the hand-to-bow line, so the tip leads towards where the arrow will go.
            var off = Plugin.HandPositionOffset.Value;
            Vector3 grip = hand.TransformPoint(off + Vector3.up * 0.025f);
            Vector3 dir = (vr.LeftHand.position - hand.position);
            if (dir.sqrMagnitude < 0.001f) return;
            dir.Normalize();

            visual.transform.rotation = Quaternion.LookRotation(dir, hand.up) * toShaft;
            visual.transform.position = grip - visual.transform.rotation * tailLocal;

            // One-shot placement diagnostics per draw, to tell "not rendered" from "rendered elsewhere".
            if (!loggedFirstUpdate)
            {
                loggedFirstUpdate = true;
                Plugin.Log.LogDebug("Nocked arrow placed: hand=" + hand.position.ToString("F2") +
                                   ", nock=" + grip.ToString("F2") + ", head=" + vr.Head.position.ToString("F2") +
                                   ", scale=" + visual.transform.lossyScale.ToString("F2") +
                                   ", renderersOn=" + CountRenderersOn());
            }
        }

        static string CountRenderersOn()
        {
            var rs = visual.GetComponentsInChildren<Renderer>();
            int on = 0;
            foreach (var r in rs) if (r.enabled) on++;
            return on + "/" + rs.Length;
        }

        static bool ShownIn(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent) if (!t.gameObject.activeSelf) return false;
            return true;
        }

        static GameObject PrefabFor(ItemDrop.ItemData item)
        {
            var db = ObjectDB.instance;
            if (db == null) return null;
            foreach (var go in db.m_items)
            {
                var d = go != null ? go.GetComponent<ItemDrop>() : null;
                if (d != null && d.m_itemData.m_shared.m_name == item.m_shared.m_name) return go;
            }
            return null;
        }

        public static void Hide()
        {
            if (visual != null) Object.Destroy(visual);
            visual = null;
            builtFrom = null;
            valid = false;
        }

        /// <summary>Find the shaft axis and which end is the tip (thinner half of the model, no fletching).</summary>
        static bool Analyze(Transform root, bool tipIsPlusZ)
        {
            var b = new Bounds();
            bool any = false;
            // (no ValueTuple: Valheim's Mono has no System.ValueTuple assembly)
            var centers = new List<Vector3>();
            var thicks = new List<float>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null || mf.GetComponent<Renderer>() == null) continue;
                Encapsulate(ref b, ref any, mf.transform, mf.sharedMesh.bounds, root);
                centers.Add(WorldCenter(mf.transform, mf.sharedMesh.bounds)); thicks.Add(Thick(mf.transform, mf.sharedMesh.bounds.size));
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (smr.sharedMesh == null) continue;
                Encapsulate(ref b, ref any, smr.transform, smr.sharedMesh.bounds, root);
                centers.Add(WorldCenter(smr.transform, smr.sharedMesh.bounds)); thicks.Add(Thick(smr.transform, smr.sharedMesh.bounds.size));
            }
            if (!any || b.size.magnitude < 0.1f) return false;

            if (tipIsPlusZ)
            {
                // Projectile: flies along +Z, so the nock is the -Z end. (No shaft-shape check: effects meshes
                // such as a fire arrow's flame may widen the bounds.)
                tailLocal = b.center - Vector3.forward * b.extents.z;
                toShaft = Quaternion.identity;
                valid = true;
                Plugin.Log.LogDebug("Arrow axis: z+ (projectile), size " + b.size.ToString("F3"));
                return true;
            }

            int axis = 0;
            if (b.size.y > b.size[axis]) axis = 1;
            if (b.size.z > b.size[axis]) axis = 2;
            if (Mathf.Min(b.size[(axis + 1) % 3], b.size[(axis + 2) % 3]) > 0.6f * b.size[axis]) return false;  // not a shaft

            // Tip is on the half with the smaller (perpendicular) mesh bulk - the head, not the feathers.
            float nearBulk = 0f, farBulk = 0f;
            for (int i = 0; i < centers.Count; i++)
            {
                float thick = thicks[i];
                float t = root.InverseTransformPoint(centers[i])[axis] - b.center[axis];
                if (t > 0) farBulk += thick; else nearBulk += thick;
            }
            if (nearBulk + farBulk <= 0f) return false;
            int sign = farBulk <= nearBulk ? 1 : -1;   // +1 = tip towards +axis
            if (nearBulk <= 0f || farBulk <= 0f) sign = 1;  // one-sided model: fall back to +axis

            var a = Vector3.zero; a[axis] = sign;
            tailLocal = b.center - a * b.extents[axis];
            var shaft = a;   // direction from tail to tip, in local space
            toShaft = Quaternion.FromToRotation(Vector3.forward, shaft);
            valid = true;
            Plugin.Log.LogDebug("Arrow axis: " + "xyz"[axis] + (sign > 0 ? "+" : "-") + ", bulk near/far " +
                               nearBulk.ToString("F3") + "/" + farBulk.ToString("F3") + ", size " + b.size.ToString("F3"));
            return true;
        }

        static Vector3 WorldCenter(Transform t, Bounds local) { return t.position + t.rotation * Vector3.Scale(local.center, t.lossyScale); }
        static float Thick(Transform t, Vector3 localSize)
        {
            var s = Vector3.Scale(localSize, t.lossyScale);
            return Mathf.Min(s.x, Mathf.Min(s.y, s.z));
        }

        static void Encapsulate(ref Bounds b, ref bool any, Transform t, Bounds local, Transform root)
        {
            var c = local.center; var e = local.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = root.InverseTransformPoint(t.TransformPoint(corner));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
    }
}
