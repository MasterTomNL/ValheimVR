using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// Melee hits happen where the weapon physically touches. The weapon is the game's own model in the
    /// character's hand (VisEquipment); with IK arms it follows the controller. We measure its blade from the
    /// model's bounds (longest axis, extending away from the grip).
    ///
    /// Hits: while the blade moves fast, we overlap-test the blade. On touching something damageable we run
    /// Valheim's own melee attack instantly (Attack.StartWithoutAnimation -> DoMeleeAttack) aimed at the
    /// touch point, so damage, skills, durability, effects and multiplayer sync all stay vanilla.
    /// </summary>
    internal static class VRWeapons
    {
        public static bool BowInLeftHand { get; private set; }
        /// <summary>The left "bow" is the grappling hook (ItemType Bow in 1.0.31): no physical draw, carried to the right hand, fired with the right trigger / trackpad.</summary>
        public static bool GrappleInLeftHand { get; private set; }
        /// <summary>A spear is in the right hand (the right trackpad then switches grips, see VRInput.Map).</summary>
        public static bool SpearInRightHand { get; private set; }
        /// <summary>Throw grip (right thumb on the trackpad): point forward along the right hand's aim; the right trigger throws.</summary>
        public static bool SpearThrowGrip { get; private set; }
        static GameObject spearGo; static Quaternion spearBaseRot; static Vector3 spearPointLocal;
        static ItemDrop.ItemData.SharedData grappleCheckedFor; static bool grappleCheckResult;

        /// <summary>Weapon whose projectile spawns a GrapplingPoint on hit (the grappling hook).</summary>
        static bool IsGrapple(ItemDrop.ItemData item)
        {
            if (item == null || item.m_shared == null) return false;
            if (ReferenceEquals(grappleCheckedFor, item.m_shared)) return grappleCheckResult;
            bool r = false;
            foreach (var a in new[] { item.m_shared.m_attack, item.m_shared.m_secondaryAttack })
            {
                var proj = a != null && a.m_attackProjectile != null ? a.m_attackProjectile.GetComponent<Projectile>() : null;
                if (proj != null && proj.m_spawnOnHit != null && proj.m_spawnOnHit.GetComponent<GrapplingPoint>() != null) r = true;
            }
            if (!r && item.m_shared.m_name != null && item.m_shared.m_name.IndexOf("grapl", System.StringComparison.OrdinalIgnoreCase) >= 0) r = true;
            grappleCheckedFor = item.m_shared; grappleCheckResult = r;
            return r;
        }
        public static bool ShieldRaised { get; private set; }
        /// <summary>When set, Humanoid.GetAimDir returns this for the local player (used during a physical hit).</summary>
        public static Vector3? AimOverride;

        class Held
        {
            public GameObject go;
            public bool valid;
            public Quaternion localBasisInv = Quaternion.identity;
            public Vector3 tipLocal;
            public Vector3 baseLocal;   // hit segment start (the grip, or the butt end of a spear)
            public Vector3 axisLocal;   // the model's long axis
        }
        static readonly Held right = new Held(), left = new Held();

        static Vector3 prevTipLocal;
        static bool havePrev;
        static float hitCooldownUntil;
        static readonly Collider[] overlap = new Collider[48];

        static readonly AccessTools.FieldRef<Humanoid, VisEquipment> VisEq = AccessTools.FieldRefAccess<Humanoid, VisEquipment>("m_visEquipment");
        static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> RightItem = AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_rightItem");
        static readonly AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LeftItem = AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> RightInstance = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_rightItemInstance");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> LeftInstance = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_leftItemInstance");
        static readonly AccessTools.FieldRef<Character, Rigidbody> Body = AccessTools.FieldRefAccess<Character, Rigidbody>("m_body");
        static readonly MethodInfo GetAttackStamina = AccessTools.Method(typeof(Attack), "GetAttackStamina");

        public static void Reset()
        {
            right.go = null; left.go = null; havePrev = false;
            BowInLeftHand = false; GrappleInLeftHand = false; ShieldRaised = false; AimOverride = null;
        }

        public static void Update(Player p, VRManager vr, bool uiMode)
        {
            var vis = VisEq(p);
            var rItem = RightItem(p);
            var lItem = LeftItem(p);
            BowInLeftHand = lItem != null && lItem.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Bow;
            GrappleInLeftHand = BowInLeftHand && IsGrapple(lItem);
            // Grappling hook: the left (IK) hand carries it to the right controller; point the gun straight along that
            // controller and put it in the grip even if the left arm can't quite reach (set after VRBody's IK).
            if (GrappleInLeftHand && vis != null && LeftInstance(vis) != null && vr.RightHand.gameObject.activeInHierarchy)
            {
                var gun = LeftInstance(vis).transform;
                gun.rotation = vr.RightHand.rotation * Quaternion.Euler(Plugin.GrappleModelRotation.Value);
                gun.position = vr.RightHand.TransformPoint(Plugin.HandPositionOffset.Value);
            }

            // The game renders the items in the character's hands (moved onto the controllers by VRBody's IK).
            var rGo = vis != null ? RightInstance(vis) : null;
            if (rGo != null && rItem != null && rGo != right.go && Plugin.FlipSpears.Value && rItem.m_shared.m_skillType == Skills.SkillType.Spears)
                FlipInFist(rGo);
            Track(right, rGo, rItem);
            UpdateSpearGrip(vr, rItem, uiMode);
            Track(left, vis != null ? LeftInstance(vis) : null, lItem);

            ShieldRaised = Plugin.ShieldRaiseBlocks.Value && !uiMode && lItem != null &&
                           lItem.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield && IsRaised(vr, vr.LeftHand);

            if (Plugin.PhysicalHits.Value && !uiMode) PhysicalHits(p, vr, rItem);
            else havePrev = false;
        }

        // ------------------------------------------------------------------ visuals

        static Vector3 PalmOffset(bool isLeft)
        {
            var o = Plugin.HandPositionOffset.Value;
            if (isLeft) o.x = -o.x;
            return o;
        }

        /// <summary>
        /// Spears are attached for Valheim's overhand stab: the point comes out of the little-finger side of the fist,
        /// so with the controller held thumb-up it points down. Turn it end over end around the finger axis.
        /// </summary>
        static void FlipInFist(GameObject go)
        {
            var fingers = VRBody.RightFingerDir;
            var parent = go.transform.parent;
            if (fingers.sqrMagnitude < 0.5f || parent == null) return;
            go.transform.localRotation = Quaternion.AngleAxis(180f, parent.InverseTransformDirection(fingers)) * go.transform.localRotation;
            Plugin.Log.LogDebug("Spear turned point-up in the hand.");
        }

        /// <summary>
        /// Throw grip: while the right thumb rests on the trackpad, the spear's point runs along the right
        /// controller's aim (where the throw goes) and the right trigger throws. Runs after VRBody's IK.
        /// </summary>
        static void UpdateSpearGrip(VRManager vr, ItemDrop.ItemData rItem, bool uiMode)
        {
            SpearInRightHand = rItem != null && rItem.m_shared.m_skillType == Skills.SkillType.Spears && right.go != null && right.valid;
            if (!SpearInRightHand) { SpearThrowGrip = false; spearGo = null; return; }
            var t = right.go.transform;
            if (t.gameObject != spearGo) { spearGo = t.gameObject; spearBaseRot = t.localRotation; SpearThrowGrip = false; }
            if (!Plugin.SpearThrowGrip.Value) { if (SpearThrowGrip) t.localRotation = spearBaseRot; SpearThrowGrip = false; return; }
            // Thumb resting on the right trackpad (touch, no click needed) = throw grip; lift it = normal grip.
            bool want = !uiMode && VRInput.PadRight.sqrMagnitude > 1e-6f && vr.RightHand.gameObject.activeInHierarchy;
            if (!want)
            {
                if (SpearThrowGrip) { t.localRotation = spearBaseRot; VRInput.Haptic(false, 0.02f, 120f, 0.3f); }
                SpearThrowGrip = false;
                return;
            }
            t.localRotation = spearBaseRot;
            if (!SpearThrowGrip)
            {
                // The point is on the thumb side when FlipSpears turned it, else on the little-finger side (Valheim's grip).
                var thumb = VRBody.RightThumbDir;
                if (thumb.sqrMagnitude < 0.5f) return;
                float side = Vector3.Dot(t.TransformDirection(right.axisLocal), thumb) >= 0f ? 1f : -1f;
                spearPointLocal = right.axisLocal * (Plugin.FlipSpears.Value ? side : -side);
                VRInput.Haptic(false, 0.03f, 120f, 0.5f);
            }
            SpearThrowGrip = true;
            t.rotation = Quaternion.FromToRotation(t.TransformDirection(spearPointLocal), vr.AimHand.forward) * t.rotation;
        }

        static void Track(Held h, GameObject go, ItemDrop.ItemData item)
        {
            if (go == null || item == null) { h.go = null; return; }
            if (h.go != go) Analyze(h, go, item.m_shared.m_itemType);
        }

        /// <summary>Find the model's long axis (and which way it extends from the grip) and its thinnest axis.</summary>
        static void Analyze(Held h, GameObject go, ItemDrop.ItemData.ItemType type)
        {
            h.go = go; h.valid = false;
            var root = go.transform;
            bool any = false;
            var b = new Bounds();
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null) Encapsulate(ref b, ref any, mf.transform, mf.sharedMesh.bounds, root);
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (smr.sharedMesh != null) Encapsulate(ref b, ref any, smr.transform, smr.sharedMesh.bounds, root);
            if (!any || b.size.magnitude < 0.01f) return;

            var size = b.size;
            int thin = 0; for (int i = 1; i < 3; i++) if (size[i] < size[thin]) thin = i;
            int dom = thin == 0 ? 1 : 0; for (int i = 0; i < 3; i++) if (i != thin && size[i] > size[dom]) dom = i;
            float sign = Mathf.Abs(b.center[dom]) < 0.01f ? 1f : Mathf.Sign(b.center[dom]);
            var a = Vector3.zero; a[dom] = sign;
            var t = Vector3.zero; t[thin] = 1f;
            float reach = sign > 0 ? b.max[dom] : -b.min[dom];

            h.localBasisInv = Quaternion.Inverse(Quaternion.LookRotation(a, t));
            h.axisLocal = a;
            h.tipLocal = a * Mathf.Max(reach, 0.1f);
            // Spears: the whole shaft hits (either end), whichever way the model is set up.
            h.baseLocal = Vector3.zero;
            if (type == ItemDrop.ItemData.ItemType.OneHandedWeapon || type == ItemDrop.ItemData.ItemType.TwoHandedWeapon)
            {
                float back = sign > 0 ? -b.min[dom] : b.max[dom];
                if (back > 0.4f) h.baseLocal = -a * back;   // long shaft behind the grip
            }
            h.valid = true;
            Plugin.Log.LogDebug("Holding '" + go.name + "' (" + type + "): length " + reach.ToString("F2") + " m, long axis " + "xyz"[dom] + (sign > 0 ? "+" : "-") + ", thin axis " + "xyz"[thin]);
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

        static bool IsRaised(VRManager vr, Transform hand)
        {
            var yaw = Quaternion.Euler(0f, vr.Head.localEulerAngles.y, 0f);
            var rel = Quaternion.Inverse(yaw) * (hand.localPosition - vr.Head.localPosition);
            return rel.y > -0.35f && rel.z > 0.12f;
        }

        // ------------------------------------------------------------------ physical hits

        static void PhysicalHits(Player p, VRManager vr, ItemDrop.ItemData rItem)
        {
            var weapon = p.GetCurrentWeapon();
            if (weapon == null || weapon.m_shared == null || weapon.m_shared.m_attack == null || p.InPlaceMode()) { havePrev = false; return; }
            var type = weapon.m_shared.m_itemType;
            if (type == ItemDrop.ItemData.ItemType.Bow || type == ItemDrop.ItemData.ItemType.Shield || type == ItemDrop.ItemData.ItemType.Tool ||
                weapon.m_shared.m_attack.m_attackType == Attack.AttackType.Projectile) { havePrev = false; return; }
            if (!vr.RightHand.gameObject.activeInHierarchy) { havePrev = false; return; }

            // Blade segment (or the fist when unarmed / the weapon isn't in the right hand).
            Vector3 baseW, tipW; float radius;
            if (right.go != null && right.valid && rItem == weapon)
            {
                baseW = right.go.transform.TransformPoint(right.baseLocal);
                tipW = right.go.transform.TransformPoint(right.tipLocal);
                radius = 0.05f;
            }
            else
            {
                baseW = vr.RightHand.TransformPoint(PalmOffset(false));
                tipW = baseW + vr.RightHand.forward * 0.07f;
                radius = 0.06f;
            }

            // Speed in rig space, so walking/turning doesn't count as swinging.
            var tipL = vr.Rig.InverseTransformPoint(tipW);
            if (!havePrev) { prevTipLocal = tipL; havePrev = true; return; }
            float speed = (tipL - prevTipLocal).magnitude / Mathf.Max(Time.deltaTime, 1e-4f);
            var prevTipW = vr.Rig.TransformPoint(prevTipLocal);
            prevTipLocal = tipL;
            Vector3 point;
            // After a hit, the weapon must come away from whatever it hit (no contact for a moment) before the
            // next hit counts: one swing = one hit, however long the blade stays in the tree/enemy or jitters there.
            if (!hitArmed)
            {
                if (Touching(p, baseW, tipW, radius, out point) || Touching(p, prevTipW, tipW, radius, out point)) lastContact = Time.time;
                else if (Time.time - lastContact > RearmSeconds) hitArmed = true;
                return;
            }
            if (speed < Plugin.PhysicalHitSpeed.Value || Time.time < hitCooldownUntil) return;

            if (!Touching(p, baseW, tipW, radius, out point) && !Touching(p, prevTipW, tipW, radius, out point)) return;
            Hit(p, weapon, point);
        }

        static bool hitArmed = true;
        static float lastContact;
        const float RearmSeconds = 0.15f;

        static bool Touching(Player p, Vector3 a, Vector3 b, float radius, out Vector3 point)
        {
            point = b;
            int n = Physics.OverlapCapsuleNonAlloc(a, b, radius, overlap, AttackMask(), QueryTriggerInteraction.Ignore);   // only what the game's attack can hit too
            for (int i = 0; i < n; i++)
            {
                var col = overlap[i];
                if (col == null) continue;
                if (col.GetComponentInParent<Player>() == p) continue;
                var target = col.GetComponentInParent<IDestructible>();
                if (target == null) continue;
                point = ContactPoint(col, a, b);
                touched = target as Component;
                return true;
            }
            return false;
        }

        static Component touched;

        /// <summary>Where the blade (grip a, tip b) touches the collider: the spot on it closest to the blade.</summary>
        static Vector3 ContactPoint(Collider col, Vector3 a, Vector3 b)
        {
            var mesh = col as MeshCollider;
            if (mesh != null && !mesh.convex)
            {
                // ClosestPoint doesn't work on these meshes: see where the blade goes in.
                var d = b - a; float len = d.magnitude;
                RaycastHit hit;
                if (len > 0.001f && col.Raycast(new Ray(a, d / len), out hit, len + 0.1f)) return hit.point;
                return col.bounds.ClosestPoint(b);
            }
            Vector3 best = b; float bestD = float.MaxValue;
            for (int i = 0; i <= 8; i++)
            {
                var s = Vector3.Lerp(b, a, i / 8f);   // from the tip: on a tie the blade counts, not the shaft
                var c = col.ClosestPoint(s);
                float d = (c - s).sqrMagnitude;
                if (d < bestD - 1e-6f) { bestD = d; best = c; }
            }
            return best;
        }

        // ---- Valheim's melee attack searches a fan in front of the CHARACTER, up to the weapon's flat-screen range, and
        // ignores the sideways part of the aim direction. A real swing reaches beside and beyond that, so touching a tree
        // could cost stamina and still hit nothing. During a physical hit, point the search at the touched spot and make
        // sure it reaches it.
        static Attack physicalAttack;
        static Vector3 physicalPoint;

        [HarmonyPatch(typeof(Attack), "GetMeleeAttackDir")]
        static class AimAtTouchPatch
        {
            static void Postfix(Attack __instance, Transform originJoint, ref Vector3 attackDir)
            {
                if (physicalAttack == null || !ReferenceEquals(__instance, physicalAttack)) return;
                var p = Player.m_localPlayer;
                if (p == null || originJoint == null) return;
                // Same start point as Attack.DoMeleeAttack.
                var from = originJoint.position + Vector3.up * __instance.m_attackHeight + p.transform.right * __instance.m_attackOffset;
                var to = physicalPoint - from;
                float dist = to.magnitude;
                if (dist < 0.05f) return;
                float range = __instance.m_attackRange;
                attackDir = to / dist;
                __instance.m_attackRange = Mathf.Max(range, dist + 0.3f);   // our own copy of the attack, not the weapon's
                Plugin.Log.LogDebug("Physical hit: " + (touched != null ? touched.name : "?") + ", " + dist.ToString("F2") + " m away (weapon range " +
                                   range.ToString("F2") + "), " + Vector3.Angle(p.transform.forward, attackDir).ToString("F0") + " deg from the character's facing.");
            }
        }

        static readonly AccessTools.FieldRef<int> AttackMaskRef = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(Attack), "m_attackMask"));
        static readonly AccessTools.FieldRef<int> AttackMaskTerrainRef = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(Attack), "m_attackMaskTerrain"));
        static readonly AccessTools.FieldRef<int> AttackMaskCharactersRef = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(Attack), "m_attackMaskCharacters"));
        static readonly AccessTools.FieldRef<int> HarvestRayMaskRef = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(Attack), "m_harvestRayMask"));
        static readonly AccessTools.FieldRef<int> SnowShovelRayMaskRef = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(Attack), "m_snowShovelRayMask"));
        /// <summary>
        /// The layers melee can hit. Valheim fills these in when the first normal (animated) attack of the session starts,
        /// which physical hits never do: until then they would hit nothing at all. Same layers as Attack.Start.
        /// </summary>
        static int AttackMask()
        {
            if (AttackMaskRef() == 0)
            {
                AttackMaskRef() = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid", "character", "character_net", "character_ghost", "hitbox", "character_noenv", "vehicle");
                AttackMaskTerrainRef() = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "piece_nonsolid", "terrain", "character", "character_net", "character_ghost", "hitbox", "character_noenv", "vehicle");
                AttackMaskCharactersRef() = LayerMask.GetMask("character", "character_net", "character_ghost", "hitbox", "character_noenv", "vehicle");
                HarvestRayMaskRef() = LayerMask.GetMask("piece", "piece_nonsolid", "item");
                SnowShovelRayMaskRef() = LayerMask.GetMask("piece", "piece_nonsolid", "item", "terrain");
            }
            return AttackMaskRef();
        }

        static void Hit(Player p, ItemDrop.ItemData weapon, Vector3 point)
        {
            var cfg = weapon.m_shared.m_attack;
            if (!p.HaveStamina(cfg.m_attackStamina * 0.5f))
            {
                if (Hud.instance != null) Hud.instance.StaminaBarEmptyFlash();
                hitCooldownUntil = Time.time + 0.3f;
                return;
            }

            var origin = p.transform.position + Vector3.up * 1.2f;
            AimOverride = (point - origin).normalized;
            var atk = cfg.Clone();
            physicalAttack = atk; physicalPoint = point;
            try { atk.StartWithoutAnimation(p, Body(p), VisEq(p), weapon, 0f); }
            catch (System.Exception e) { Plugin.Log.LogWarning("Physical hit failed: " + e.Message); }
            finally { AimOverride = null; physicalAttack = null; }

            float cost = cfg.m_attackStamina;
            try { if (GetAttackStamina != null) cost = (float)GetAttackStamina.Invoke(atk, null); } catch { }
            p.UseStamina(cost);

            hitCooldownUntil = Time.time + Plugin.PhysicalHitCooldown.Value;
            hitArmed = false; lastContact = Time.time;
            VRInput.Haptic(false, 0.08f, 60f, 1f);
        }
    }
}
