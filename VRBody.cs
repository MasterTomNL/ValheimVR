using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// The game renders your own character and its equipment (VisEquipment); we only move the arms.
    /// After the Animator has posed the body each frame, a two-bone IK solver puts the character's hands on
    /// the controllers. Weapons, shields, bows and torches are parented to the hand bones, so they follow.
    /// Works with any bone axis convention: directions are measured from the skeleton, not assumed.
    /// </summary>
    internal static class VRBody
    {
        class Arm
        {
            public Transform upper, lower, hand;
            public Vector3 fingerLocal, thumbSideLocal;   // hand-bone-local directions: towards the fingers / towards the index-finger side
            public float knuckleDist = 0.08f;
            public bool valid;
        }
        static readonly Arm leftArm = new Arm(), rightArm = new Arm();
        static Player boundPlayer;
        static float weight = 1f;
        static readonly System.Collections.Generic.HashSet<int> hiddenGear = new System.Collections.Generic.HashSet<int>();
        static readonly AccessTools.FieldRef<Humanoid, VisEquipment> VisEq = AccessTools.FieldRefAccess<Humanoid, VisEquipment>("m_visEquipment");
        static readonly AccessTools.FieldRef<VisEquipment, System.Collections.Generic.List<GameObject>> ChestItems =
            AccessTools.FieldRefAccess<VisEquipment, System.Collections.Generic.List<GameObject>>("m_chestItemInstances");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> HelmetItem = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_helmetItemInstance");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> HairItem = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_hairItemInstance");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> BeardItem = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_beardItemInstance");
        static readonly AccessTools.FieldRef<VisEquipment, System.Collections.Generic.List<GameObject>> ShoulderItems =
            AccessTools.FieldRefAccess<VisEquipment, System.Collections.Generic.List<GameObject>>("m_shoulderItemInstances");

        static readonly AccessTools.FieldRef<Character, Animator> CharAnimator = AccessTools.FieldRefAccess<Character, Animator>("m_animator");

        /// <summary>World direction the right hand's fingers point (from the bound skeleton), or zero if unknown.</summary>
        public static Vector3 RightFingerDir => rightArm.valid && rightArm.hand != null ? rightArm.hand.TransformDirection(rightArm.fingerLocal) : Vector3.zero;

        /// <summary>World direction of the right hand's thumb side, or zero if unknown.</summary>
        public static Vector3 RightThumbDir => rightArm.valid && rightArm.hand != null ? rightArm.hand.TransformDirection(rightArm.thumbSideLocal) : Vector3.zero;

        public static void Reset() { boundPlayer = null; leftArm.valid = rightArm.valid = false; hiddenGear.Clear(); hiddenBody.Clear(); feetRenderers.Clear(); legBones = null; bodyScan = 0f; lightHelmet = null; helmetLights = new Light[0]; weight = 1f; trimmedFor = null; BodyHidden = false; }

        /// <summary>True when the torso couldn't be cut out and the whole body is hidden instead (simple VR hands are shown then).</summary>
        public static bool BodyHidden { get; private set; }
        static Mesh trimmedFor, trimmedMesh;
        static bool loggedTrim;

        /// <summary>
        /// Remove the torso from the character's body mesh (triangles skinned mostly to spine/chest/neck/shoulder bones),
        /// keeping arms, hands, hips and legs. Needs a CPU-readable mesh; otherwise falls back to hiding the whole body.
        /// </summary>
        static void TrimTorso(Player p)
        {
            var vis = VisEq(p);
            var r = vis != null ? vis.m_bodyModel : null;
            if (r == null) return;
            var mesh = r.sharedMesh;
            if (!Plugin.HideTorso.Value)
            {
                if (mesh != null && mesh == trimmedMesh && trimmedFor != null) r.sharedMesh = trimmedFor;
                if (BodyHidden) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; BodyHidden = false; }
                return;
            }
            if (mesh == null || mesh == trimmedMesh) return;
            // The game re-assigns the original mesh every frame: reuse our copy instead of rebuilding it.
            if (mesh == trimmedFor && trimmedMesh != null) { r.sharedMesh = trimmedMesh; return; }

            var anim = CharAnimator(p);
            if (!mesh.isReadable || anim == null || !anim.isHuman)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                BodyHidden = true;
                if (!loggedTrim) { loggedTrim = true; Plugin.Log.LogDebug("Body mesh isn't readable: hiding the whole body (shadow kept), showing simple VR hands."); }
                return;
            }

            // Torso = every bone at or below the spine (chest, neck, head, clavicles, hair/jaw bones...)
            // except the two arm chains. Doesn't depend on which optional humanoid bones (Neck, UpperChest) are mapped.
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var lArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var rArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (spine == null) return;
            var bones = r.bones;
            var torsoBone = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                torsoBone[i] = b != null && (b == spine || b.IsChildOf(spine)) &&
                               !(lArm != null && b.IsChildOf(lArm)) && !(rArm != null && b.IsChildOf(rArm));
            }

            var bw = mesh.boneWeights;
            var torsoVert = new bool[bw.Length];
            for (int v = 0; v < bw.Length; v++)
            {
                var w = bw[v];
                float s = 0f;
                if (w.boneIndex0 < torsoBone.Length && torsoBone[w.boneIndex0]) s += w.weight0;
                if (w.boneIndex1 < torsoBone.Length && torsoBone[w.boneIndex1]) s += w.weight1;
                if (w.boneIndex2 < torsoBone.Length && torsoBone[w.boneIndex2]) s += w.weight2;
                if (w.boneIndex3 < torsoBone.Length && torsoBone[w.boneIndex3]) s += w.weight3;
                torsoVert[v] = s > 0.35f;
            }

            var copy = Object.Instantiate(mesh);
            copy.name = mesh.name + " (VR no torso)";
            int removed = 0, kept = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var tris = mesh.GetTriangles(sm);
                var keep = new System.Collections.Generic.List<int>(tris.Length);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int n = (torsoVert[tris[i]] ? 1 : 0) + (torsoVert[tris[i + 1]] ? 1 : 0) + (torsoVert[tris[i + 2]] ? 1 : 0);
                    if (n >= 2) { removed++; continue; }
                    keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]);
                    kept++;
                }
                copy.SetTriangles(keep, sm);
            }
            trimmedFor = mesh;
            trimmedMesh = copy;
            r.sharedMesh = copy;
            Plugin.Log.LogDebug("Torso hidden: removed " + removed + " of " + (removed + kept) + " body triangles.");
        }

        /// <summary>Call after animation, before rendering.</summary>
        public static void Update(Player p, VRManager vr)
        {
            AimHelmetLights(p, vr);
            if (Plugin.HideBody.Value) { HideWholeBody(p); if (Plugin.ShowFeet.Value) UpdateFeet(p); }
            else { HideTorsoGear(p); TrimTorso(p); }
            if (!Plugin.IKArms.Value || p.IsDead()) return;
            if (p != boundPlayer) Bind(p);

            // Let the game's own attack animation play (trigger attacks), then blend back onto the controllers.
            bool animate = Plugin.ShowAttackAnimations.Value && p.InAttack() && !VRBow.Active && !VRWeapons.GrappleInLeftHand;
            weight = Mathf.MoveTowards(weight, animate ? 0f : 1f, Time.deltaTime * (animate ? 10f : 4f));
            if (weight <= 0.001f) return;

            // Grappling hook: the game holds it in the left hand (it's a "bow"); the invisible left arm carries it to the
            // right controller, so the shot and the rope start there too.
            var leftTarget = VRWeapons.GrappleInLeftHand ? vr.RightHand : vr.LeftHand;
            if (leftArm.valid && leftTarget.gameObject.activeInHierarchy) Solve(p, leftArm, leftTarget, true);
            if (rightArm.valid && vr.RightHand.gameObject.activeInHierarchy) Solve(p, rightArm, vr.RightHand, false);
        }

        static void Bind(Player p)
        {
            boundPlayer = p;
            var anim = CharAnimator(p);
            BindArm(p, anim, leftArm, true);
            BindArm(p, anim, rightArm, false);
            Plugin.Log.LogDebug("IK arms: left " + (leftArm.valid ? "ok" : "not found") + ", right " + (rightArm.valid ? "ok" : "not found") +
                               (anim != null && anim.isHuman ? " (humanoid rig)" : " (bones by name)"));
        }

        static void BindArm(Player p, Animator anim, Arm arm, bool left)
        {
            arm.valid = false;
            Transform middle = null, index = null, little = null;
            if (anim != null && anim.isHuman)
            {
                arm.upper = anim.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                arm.lower = anim.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                arm.hand = anim.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                middle = anim.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                index = anim.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                little = anim.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            }
            else
            {
                string s = left ? "Left" : "Right";
                arm.upper = Find(p.transform, s + "Arm");
                arm.lower = Find(p.transform, s + "ForeArm");
                arm.hand = Find(p.transform, s + "Hand");
                middle = Find(p.transform, s + "HandMiddle1");
                index = Find(p.transform, s + "HandIndex1");
                little = Find(p.transform, s + "HandPinky1");
            }
            if (arm.upper == null || arm.lower == null || arm.hand == null) return;

            // Hand frame from the fingers (falls back to the forearm direction).
            Vector3 fingerDir = middle != null ? middle.position - arm.hand.position : arm.hand.position - arm.lower.position;
            arm.knuckleDist = middle != null ? Mathf.Clamp(fingerDir.magnitude, 0.04f, 0.15f) : 0.08f;
            Vector3 thumbSide = (index != null && little != null) ? index.position - little.position
                              : Vector3.Cross(fingerDir, p.transform.forward) * (left ? -1f : 1f);
            var inv = Quaternion.Inverse(arm.hand.rotation);
            arm.fingerLocal = (inv * fingerDir).normalized;
            arm.thumbSideLocal = (inv * thumbSide).normalized;
            arm.valid = arm.fingerLocal.sqrMagnitude > 0.5f && arm.thumbSideLocal.sqrMagnitude > 0.5f;
        }

        static void Solve(Player p, Arm arm, Transform vrHand, bool left)
        {
            Quaternion animUpper = arm.upper.rotation, animLower = arm.lower.rotation, animHand = arm.hand.rotation;

            // Desired hand orientation: fingers along the controller, index-finger side up (thumb on top of the grip).
            var e = Plugin.IKHandRotationOffset.Value;
            if (left && VRWeapons.BowInLeftHand && !VRWeapons.GrappleInLeftHand) e += Plugin.BowRotationOffset.Value;   // grapple: VRWeapons rotates the gun itself
            var ctrl = vrHand.rotation * Quaternion.Euler(e.x, left ? -e.y : e.y, left ? -e.z : e.z);
            Vector3 wantFinger = ctrl * Vector3.forward, wantThumb = ctrl * Vector3.up;
            Quaternion handRot = Quaternion.LookRotation(wantFinger, wantThumb) *
                                 Quaternion.Inverse(Quaternion.LookRotation(arm.fingerLocal, arm.thumbSideLocal));

            // The controller is held around the palm: put the wrist behind it.
            var off = Plugin.HandPositionOffset.Value; if (left) off.x = -off.x;
            Vector3 grip = vrHand.TransformPoint(off);
            Vector3 wrist = grip - wantFinger * (arm.knuckleDist * 0.5f);

            // Two-bone IK: shoulder fixed, elbow placed in the plane towards a pole below/behind/outside the arm.
            Vector3 a = arm.upper.position;
            float lab = Vector3.Distance(a, arm.lower.position);
            float lbc = Vector3.Distance(arm.lower.position, arm.hand.position);
            Vector3 toT = wrist - a;
            float dist = Mathf.Clamp(toT.magnitude, 0.05f, (lab + lbc) * 0.999f);
            Vector3 dir = toT.normalized;

            var body = p.transform;
            Vector3 pole = a + (-body.up * 0.6f + body.right * (left ? -0.35f : 0.35f) - body.forward * 0.25f);
            Vector3 poleDir = Vector3.ProjectOnPlane(pole - a, dir);
            if (poleDir.sqrMagnitude < 1e-6f) poleDir = Vector3.ProjectOnPlane(-body.up, dir);
            poleDir.Normalize();

            float cosA = Mathf.Clamp((lab * lab + dist * dist - lbc * lbc) / (2f * lab * dist), -1f, 1f);
            float angA = Mathf.Acos(cosA);
            Vector3 elbow = a + (dir * Mathf.Cos(angA) + poleDir * Mathf.Sin(angA)) * lab;

            arm.upper.rotation = Quaternion.FromToRotation(arm.lower.position - a, elbow - a) * arm.upper.rotation;
            Vector3 b = arm.lower.position;
            arm.lower.rotation = Quaternion.FromToRotation(arm.hand.position - b, (a + dir * dist) - b) * arm.lower.rotation;
            arm.hand.rotation = handRot;

            if (weight < 0.999f)
            {
                arm.upper.rotation = Quaternion.Slerp(animUpper, arm.upper.rotation, weight);
                arm.lower.rotation = Quaternion.Slerp(animLower, arm.lower.rotation, weight);
                arm.hand.rotation = Quaternion.Slerp(animHand, arm.hand.rotation, weight);
            }
        }

        static readonly AccessTools.FieldRef<VisEquipment, GameObject> RightHandItem = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_rightItemInstance");
        static readonly AccessTools.FieldRef<VisEquipment, GameObject> LeftHandItem = AccessTools.FieldRefAccess<VisEquipment, GameObject>("m_leftItemInstance");
        static readonly System.Collections.Generic.HashSet<int> hiddenBody = new System.Collections.Generic.HashSet<int>();
        static float bodyScan;

        /// <summary>
        /// Half-Life: Alyx style: hide the whole character (body, hands, clothes, armour, hair, items on the back).
        /// Only what you hold stays visible; the (invisible) IK arms still carry it to your controllers.
        /// Re-scans twice a second because equipment changes create new models.
        /// </summary>
        static void HideWholeBody(Player p)
        {
            bodyScan -= Time.unscaledDeltaTime;
            if (bodyScan > 0f) return;
            bodyScan = 0.5f;
            var visual = p.GetVisual();
            var vis = VisEq(p);
            if (visual == null) return;
            // Nothing of the body is drawn any more, but the Animator must keep running: attack hits and bow shots are
            // fired from animation events, and held items hang on animated hand bones. Unity may otherwise stop
            // animating a character it thinks is invisible.
            var anim = CharAnimator(p);
            if (anim != null && anim.cullingMode != AnimatorCullingMode.AlwaysAnimate)
            {
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Plugin.Log.LogDebug("Body hidden; player animator set to always animate.");
            }
            var right = vis != null ? RightHandItem(vis) : null;
            var left = vis != null ? LeftHandItem(vis) : null;
            bool shadow = Plugin.BodyShadow.Value;
            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;   // leave particles/effects alone
                if (right != null && r.transform.IsChildOf(right.transform)) continue;
                if (left != null && r.transform.IsChildOf(left.transform)) continue;
                if (r.name == ShadowTwinName) continue;
                if (!hiddenBody.Add(r.GetInstanceID())) continue;
                // Lower legs and feet stay: UpdateFeet swaps in a legs-only copy of the mesh (or hides it if there's nothing to keep).
                if (Plugin.ShowFeet.Value && r is SkinnedMeshRenderer smr) { feetRenderers.Add(smr); continue; }
                if (shadow) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                else r.forceRenderingOff = true;
            }
        }

        const string ShadowTwinName = "VR body shadow";
        static readonly System.Collections.Generic.List<SkinnedMeshRenderer> feetRenderers = new System.Collections.Generic.List<SkinnedMeshRenderer>();
        static readonly System.Collections.Generic.Dictionary<Mesh, Mesh> feetMeshes = new System.Collections.Generic.Dictionary<Mesh, Mesh>();   // original -> legs-only copy (null: nothing to show)
        static readonly System.Collections.Generic.HashSet<Mesh> feetCopies = new System.Collections.Generic.HashSet<Mesh>();
        static readonly System.Collections.Generic.Dictionary<Mesh, Mesh> copyToOriginal = new System.Collections.Generic.Dictionary<Mesh, Mesh>();

        // ---- Third-person monitor camera (VRSpectator): show the whole character for that one render, then hide it again.
        struct SavedRenderer { public Renderer r; public bool off; public UnityEngine.Rendering.ShadowCastingMode shadow; public Mesh mesh; }
        static readonly System.Collections.Generic.List<Renderer> specScan = new System.Collections.Generic.List<Renderer>();
        static readonly System.Collections.Generic.List<SavedRenderer> specSaved = new System.Collections.Generic.List<SavedRenderer>();
        static Transform specHead;
        static Vector3 specHeadScale;

        public static void BeginSpectatorRender(Player p)
        {
            specSaved.Clear();
            specHead = null;
            var visual = p.GetVisual();
            if (visual == null) return;
            visual.GetComponentsInChildren(true, specScan);
            foreach (var r in specScan)
            {
                if (r == null || !(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                var smr = r as SkinnedMeshRenderer;
                var saved = new SavedRenderer { r = r, off = r.forceRenderingOff, shadow = r.shadowCastingMode, mesh = smr != null ? smr.sharedMesh : null };
                specSaved.Add(saved);
                if (r.name == ShadowTwinName) { r.forceRenderingOff = true; continue; }   // the real body is drawn now
                r.forceRenderingOff = false;
                if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off)
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                if (smr != null && saved.mesh != null)
                {
                    if (copyToOriginal.TryGetValue(saved.mesh, out var orig)) smr.sharedMesh = orig;
                    else if (saved.mesh == trimmedMesh && trimmedFor != null) smr.sharedMesh = trimmedFor;
                }
            }
            // VRManager shrinks the head bone so it doesn't fill your view; the camera behind you should see it.
            var anim = CharAnimator(p);
            specHead = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            if (specHead != null) { specHeadScale = specHead.localScale; specHead.localScale = Vector3.one; }
        }

        public static void EndSpectatorRender()
        {
            foreach (var s in specSaved)
            {
                if (s.r == null) continue;
                s.r.forceRenderingOff = s.off;
                s.r.shadowCastingMode = s.shadow;
                if (s.r is SkinnedMeshRenderer smr && s.mesh != null) smr.sharedMesh = s.mesh;
            }
            specSaved.Clear();
            if (specHead != null) specHead.localScale = specHeadScale;
            specHead = null;
        }
        static Transform[] legBones;   // left/right lower leg (their children are the feet and toes)
        static bool loggedFeet;

        /// <summary>
        /// Every frame (the game re-assigns the original body mesh): give the body and leg armour/boots their legs-only mesh.
        /// With BodyShadow, a shadow-only twin with the full mesh keeps the whole character's shadow.
        /// </summary>
        static void UpdateFeet(Player p)
        {
            if (legBones == null)
            {
                var anim = CharAnimator(p);
                Transform l = null, r = null;
                if (anim != null && anim.isHuman) { l = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg); r = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg); }
                if (l == null) l = Find(p.transform, "LeftLeg");
                if (r == null) r = Find(p.transform, "RightLeg");
                legBones = new[] { l, r };
                if (l == null || r == null) Plugin.Log.LogWarning("ShowFeet: lower leg bones not found, legs stay hidden.");
            }
            for (int i = feetRenderers.Count - 1; i >= 0; i--)
            {
                var r = feetRenderers[i];
                if (r == null) { feetRenderers.RemoveAt(i); continue; }
                var mesh = r.sharedMesh;
                if (mesh == null || feetCopies.Contains(mesh)) continue;
                if (!feetMeshes.TryGetValue(mesh, out var copy))
                {
                    copy = TrimToLowerLegs(r, mesh);
                    feetMeshes[mesh] = copy;
                    if (copy != null) { feetCopies.Add(copy); copyToOriginal[copy] = mesh; }
                }
                if (copy == null)
                {
                    // Nothing of the lower legs in this mesh (or it can't be read): hide it like the rest of the body.
                    if (Plugin.BodyShadow.Value) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                    else r.forceRenderingOff = true;
                    feetRenderers.RemoveAt(i);
                    continue;
                }
                r.sharedMesh = copy;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // shins-only shadow would look odd
                if (Plugin.BodyShadow.Value) ShadowTwin(r, mesh);
            }
        }

        static void ShadowTwin(SkinnedMeshRenderer r, Mesh fullMesh)
        {
            var t = r.transform.Find(ShadowTwinName);
            SkinnedMeshRenderer twin;
            if (t == null)
            {
                var go = new GameObject(ShadowTwinName);
                go.layer = r.gameObject.layer;
                go.transform.SetParent(r.transform, false);
                twin = go.AddComponent<SkinnedMeshRenderer>();
                twin.bones = r.bones;
                twin.rootBone = r.rootBone;
                twin.sharedMaterials = r.sharedMaterials;
                twin.updateWhenOffscreen = true;
                twin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            }
            else twin = t.GetComponent<SkinnedMeshRenderer>();
            if (twin != null && twin.sharedMesh != fullMesh) twin.sharedMesh = fullMesh;
        }

        /// <summary>Copy of the mesh with only the triangles skinned mostly to the lower legs and feet, or null if none.</summary>
        static Mesh TrimToLowerLegs(SkinnedMeshRenderer r, Mesh mesh)
        {
            if (legBones == null || legBones[0] == null || legBones[1] == null) return null;
            if (!mesh.isReadable)
            {
                if (!loggedFeet) { loggedFeet = true; Plugin.Log.LogDebug("ShowFeet: mesh " + mesh.name + " isn't readable, hiding it."); }
                return null;
            }
            var bones = r.bones;
            var legBone = new bool[bones.Length];
            bool any = false;
            for (int i = 0; i < bones.Length; i++)
            {
                var b = bones[i];
                legBone[i] = b != null && (b.IsChildOf(legBones[0]) || b.IsChildOf(legBones[1]));   // IsChildOf includes the bone itself
                any |= legBone[i];
            }
            if (!any) return null;

            var bw = mesh.boneWeights;
            if (bw.Length != mesh.vertexCount) return null;
            var legVert = new bool[bw.Length];
            for (int v = 0; v < bw.Length; v++)
            {
                var w = bw[v];
                float s = 0f;
                if (w.boneIndex0 < legBone.Length && legBone[w.boneIndex0]) s += w.weight0;
                if (w.boneIndex1 < legBone.Length && legBone[w.boneIndex1]) s += w.weight1;
                if (w.boneIndex2 < legBone.Length && legBone[w.boneIndex2]) s += w.weight2;
                if (w.boneIndex3 < legBone.Length && legBone[w.boneIndex3]) s += w.weight3;
                legVert[v] = s > 0.5f;
            }

            var copy = Object.Instantiate(mesh);
            copy.name = mesh.name + " (VR feet)";
            int kept = 0, total = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var tris = mesh.GetTriangles(sm);
                var keep = new System.Collections.Generic.List<int>();
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    total++;
                    int n = (legVert[tris[i]] ? 1 : 0) + (legVert[tris[i + 1]] ? 1 : 0) + (legVert[tris[i + 2]] ? 1 : 0);
                    if (n < 2) continue;
                    keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]);
                    kept++;
                }
                copy.SetTriangles(keep, sm);
            }
            Plugin.Log.LogDebug("ShowFeet: " + mesh.name + " keeps " + kept + " of " + total + " triangles.");
            if (kept == 0) { Object.Destroy(copy); return null; }
            return copy;
        }

        /// <summary>Chest armour and capes block the first-person view: keep their shadows, don't draw them.</summary>
        static void HideTorsoGear(Player p)
        {
            var vis = VisEq(p);
            if (vis == null) return;
            if (Plugin.HideChestArmor.Value)
            {
                HideList(ChestItems(vis));
                HideList(ShoulderItems(vis));
            }
            // Helmets (e.g. padded ones with a neck guard), hair and beard can be skinned to neck/shoulder bones,
            // so shrinking the head bone doesn't hide all of them.
            if (Plugin.HideHead.Value)
            {
                HideOne(HelmetItem(vis));
                HideOne(HairItem(vis));
                HideOne(BeardItem(vis));
            }
        }

        // Helmets with a lamp (Dverger circlet): the light hangs off the head bone, which only roughly follows the look
        // direction. Aim it along the HMD instead, from the forehead.
        static GameObject lightHelmet;
        static Light[] helmetLights = new Light[0];

        static void AimHelmetLights(Player p, VRManager vr)
        {
            var vis = VisEq(p);
            var helmet = vis != null ? HelmetItem(vis) : null;
            if (helmet != lightHelmet)
            {
                lightHelmet = helmet;
                helmetLights = helmet != null ? helmet.GetComponentsInChildren<Light>(true) : new Light[0];
            }
            if (helmetLights.Length == 0 || vr.Head == null) return;
            var head = vr.Head;
            Vector3 pos = head.position + head.up * 0.07f + head.forward * 0.05f;
            foreach (var l in helmetLights)
            {
                if (l == null) continue;
                l.transform.SetPositionAndRotation(pos, head.rotation);
            }
        }

        static void HideOne(GameObject go)
        {
            if (go == null || !hiddenGear.Add(go.GetInstanceID())) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        }

        static void HideList(System.Collections.Generic.List<GameObject> list)
        {
            if (list == null) return;
            foreach (var go in list)
            {
                if (go == null || !hiddenGear.Add(go.GetInstanceID())) continue;
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            }
        }

        static Transform Find(Transform t, string name)
        {
            if (t.name == name || t.name.EndsWith(":" + name)) return t;
            for (int i = 0; i < t.childCount; i++) { var r = Find(t.GetChild(i), name); if (r != null) return r; }
            return null;
        }
    }
}
