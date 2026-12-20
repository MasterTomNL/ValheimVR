using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>Health / stamina / eitr bars lying flat on top of the left forearm, with notches and values.</summary>
    internal static class VRWristHud
    {
        static Transform root;
        /// <summary>Inside of the left wrist (bar plane: x along the bars, y up). VRHudLayout puts food and the hotbar here.</summary>
        public static Transform Root => root;
        static Transform[] fills;
        static GameObject eitrRow;
        static Material bgMat;

        const float BarLength = 0.09f, BarHeight = 0.009f, Gap = 0.004f;
        static readonly Color[] Colors = { new Color(0.85f, 0.15f, 0.12f), new Color(0.95f, 0.8f, 0.2f), new Color(0.35f, 0.45f, 1f) };

        public static void Update(Player p, VRManager vr)
        {
            bool show = Plugin.WristHud.Value && p != null && !p.IsDead() && vr.LeftHand.gameObject.activeInHierarchy;
            if (root == null) { if (!show) return; Build(vr.LeftHand); }
            if (show) ApplyPose(IsShieldInLeftHand(p));
            if (show && !FacingHead(root, vr, ref leftFacing)) show = false;   // looking at its back: hide
            root.gameObject.SetActive(show);
            if (!show) return;

            float maxHp = p.GetMaxHealth(), maxSt = p.GetMaxStamina(), maxEi = p.GetMaxEitr();
            Set(0, p.GetHealthPercentage(), p.GetHealth(), maxHp);
            Set(1, p.GetStaminaPercentage(), p.GetStaminaPercentage() * maxSt, maxSt);
            bool hasEitr = maxEi > 0.01f;
            eitrRow.SetActive(hasEitr);
            if (hasEitr) Set(2, p.GetEitrPercentage(), p.GetEitr(), maxEi);
        }

        // ---- notches (one every 25 points, thicker every 100) and numbers inside the bars

        const float NotchStep = 25f;
        static readonly System.Collections.Generic.List<Transform>[] notches = new System.Collections.Generic.List<Transform>[3];
        static readonly float[] notchMax = new float[3];
        static readonly TMPro.TextMeshPro[] labels = new TMPro.TextMeshPro[3];
        static readonly int[] labelValue = { -1, -1, -1 }, labelMax = { -1, -1, -1 };
        static Material notchMat, notchMajorMat;
        static Transform[] rows;

        static void UpdateNotches(int i, float max)
        {
            if (!Plugin.WristBarNotches.Value || rows == null || Mathf.Approximately(max, notchMax[i])) return;
            notchMax[i] = max;
            if (notches[i] == null) notches[i] = new System.Collections.Generic.List<Transform>();
            var list = notches[i];
            int count = max > NotchStep ? Mathf.Min(60, Mathf.FloorToInt((max - 0.01f) / NotchStep)) : 0;
            while (list.Count < count) list.Add(Quad(rows[i], "Notch", notchMat, Vector3.zero, Vector3.one));
            float y = (1 - i) * (BarHeight + Gap);
            for (int k = 0; k < list.Count; k++)
            {
                bool on = k < count;
                list[k].gameObject.SetActive(on);
                if (!on) continue;
                float v = (k + 1) * NotchStep;
                bool major = Mathf.Approximately(v % 100f, 0f);
                list[k].localPosition = new Vector3(-BarLength * 0.5f + BarLength * v / max, y, -0.0008f);
                list[k].localScale = new Vector3(major ? 0.0012f : 0.0006f, BarHeight * (major ? 1f : 0.6f), 1f);
                list[k].GetComponent<MeshRenderer>().sharedMaterial = major ? notchMajorMat : notchMat;
            }
        }

        static void UpdateLabel(int i, float value, float max)
        {
            if (!Plugin.WristBarNumbers.Value || rows == null) { if (labels[i] != null) labels[i].gameObject.SetActive(false); return; }
            if (labels[i] == null)
            {
                var hud = Hud.instance;
                if (hud == null || hud.m_gpName == null || hud.m_gpName.font == null) return;   // borrow the game's font
                var go = new GameObject("Value");
                go.transform.SetParent(rows[i], false);
                go.transform.localPosition = new Vector3(0f, (1 - i) * (BarHeight + Gap), -0.0012f);
                var t = go.AddComponent<TMPro.TextMeshPro>();
                t.font = hud.m_gpName.font;
                t.alignment = TMPro.TextAlignmentOptions.Center;
                t.enableAutoSizing = true;
                t.fontSizeMin = 0.01f; t.fontSizeMax = 1f;
                t.rectTransform.sizeDelta = new Vector2(BarLength * 0.9f, BarHeight * 0.95f);
                t.color = Color.white;
                t.outlineWidth = 0.25f; t.outlineColor = new Color32(0, 0, 0, 200);
                // Draw after the coloured fills (queue 3101) and notches, so the numbers are always on top.
                t.fontMaterial.renderQueue = 3200;
                labels[i] = t;
            }
            labels[i].gameObject.SetActive(true);
            int v = Mathf.CeilToInt(value), m = Mathf.CeilToInt(max);
            if (v != labelValue[i] || m != labelMax[i]) { labelValue[i] = v; labelMax[i] = m; labels[i].text = v + " / " + m; }
        }

        static bool leftFacing;
        static bool? posePalm;

        static readonly HarmonyLib.AccessTools.FieldRef<Humanoid, ItemDrop.ItemData> LeftItem =
            HarmonyLib.AccessTools.FieldRefAccess<Humanoid, ItemDrop.ItemData>("m_leftItem");

        static bool IsShieldInLeftHand(Player p)
        {
            var it = p != null ? LeftItem(p) : null;
            return it != null && it.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Shield;
        }

        /// <summary>
        /// Hand space = controller aim pose in Unity axes: +Z = pointing direction (towards the fingers),
        /// +Y = top of the controller (thumb side), +X = palm side, -X = back of the LEFT hand (watch side).
        /// Quads/TMP/canvases are read from their -Z side, with +Y = text up and +X = text right.
        /// </summary>
        static void ApplyPose(bool palm)
        {
            if (!Plugin.WristHudWatch.Value)
            {
                // Pre-0.8 placement: further up the forearm, text up towards the fingers.
                root.localPosition = new Vector3(0f, 0.035f, -0.19f);
                root.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                return;
            }
            if (posePalm == palm) return;
            posePalm = palm;
            if (!palm)
            {
                // Like a watch: on the BACK of the wrist (hand -X), readable side facing out of it. Read in the
                // usual pose: palm down, forearm across the chest, fingers pointing right - then the thumb (+Y)
                // points towards you, so text up = away from you = hand -Y, text right = towards the hand (+Z).
                // Object -Z (readable side) = hand -X  ->  object +Z = hand +X.
                // (Tested and rejected: thumb side +Y; back of wrist with the readable side facing the palm.)
                root.localPosition = new Vector3(-0.04f, 0f, -0.15f);
                root.localRotation = Quaternion.LookRotation(Vector3.right, Vector3.down);
            }
            else
            {
                // Shield on the left arm covers the back of the wrist: move to the PALM side (hand +X), readable
                // side facing out of the palm. Read palm up, forearm across the chest, fingers pointing right:
                // the thumb (+Y) then points away from you = text up, text right = towards the hand (+Z).
                root.localPosition = new Vector3(0.04f, 0f, -0.15f);
                root.localRotation = Quaternion.LookRotation(Vector3.left, Vector3.up);
            }
        }


        /// <summary>
        /// Only show a watch HUD while you are actually checking it, like a real watch: wrist close to your eyes,
        /// you look (roughly) at it, and its readable side (local -Z) is turned towards you. Slightly looser
        /// limits to stay visible than to appear, so it doesn't flicker at the edges.
        /// Only in the watch layout (WristHudWatch); otherwise always true.
        /// </summary>
        public static bool FacingHead(Transform watch, VRManager vr, ref bool state)
        {
            if (!Plugin.WristHudWatch.Value || watch == null || vr == null || vr.Head == null) return state = true;
            Vector3 toWatch = watch.position - vr.Head.position;
            float dist = toWatch.magnitude;
            Vector3 toHead = -toWatch / Mathf.Max(dist, 0.001f);
            float facing = Vector3.Dot(-watch.forward, toHead);           // 1 = face-on, 0 = edge-on
            float gaze = Vector3.Angle(vr.Head.forward, toWatch);         // degrees off your view centre
            bool on = state ? (dist < 0.65f && gaze < 45f && facing > 0.3f)
                            : (dist < 0.55f && gaze < 35f && facing > 0.5f);
            return state = on;
        }

        public static void Hide() { if (root != null) root.gameObject.SetActive(false); }

        static void Set(int i, float pct, float value, float max)
        {
            UpdateNotches(i, max);
            UpdateLabel(i, value, max);
            pct = Mathf.Clamp01(pct);
            var f = fills[i];
            f.localScale = new Vector3(BarLength * pct, BarHeight, 1f);
            f.localPosition = new Vector3(-BarLength * 0.5f + BarLength * pct * 0.5f, f.localPosition.y, -0.0005f);
        }

        static void Build(Transform leftHand)
        {
            var sh = Shader.Find("Hidden/Internal-Colored");
            bgMat = new Material(sh);
            bgMat.SetColor("_Color", new Color(0f, 0f, 0f, 0.6f));
            bgMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            bgMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            bgMat.SetInt("_Cull", (int)CullMode.Off);
            bgMat.SetInt("_ZWrite", 0);
            bgMat.renderQueue = 3100;

            root = new GameObject("VRWristHud").transform;
            root.SetParent(leftHand, false);
            // Hand space = controller aim pose in Unity axes: +Z = pointing direction (towards the fingers),
            // +Y = top of the controller (thumb side), +X = palm side, -X = back of the LEFT hand (watch side).
            // Quads/TMP/canvases are read from their -Z side, with +Y = text up and +X = text right.
            posePalm = null;
            ApplyPose(false);

            notchMat = new Material(sh);
            notchMat.SetColor("_Color", new Color(0f, 0f, 0f, 0.55f));
            notchMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            notchMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            notchMat.SetInt("_Cull", (int)CullMode.Off);
            notchMat.SetInt("_ZWrite", 0);
            notchMat.renderQueue = 3102;
            notchMajorMat = new Material(notchMat);
            notchMajorMat.SetColor("_Color", new Color(0f, 0f, 0f, 0.85f));
            rows = new Transform[3];
            fills = new Transform[3];
            for (int i = 0; i < 3; i++)
            {
                float y = (1 - i) * (BarHeight + Gap);
                var row = new GameObject("Row" + i).transform;
                row.SetParent(root, false);
                row.localPosition = Vector3.zero;
                rows[i] = row;
                Quad(row, "Bg", bgMat, new Vector3(0f, y, 0f), new Vector3(BarLength + 0.003f, BarHeight + 0.003f, 1f));
                var m = new Material(sh);
                m.SetColor("_Color", Colors[i]);
                m.SetInt("_Cull", (int)CullMode.Off);
                m.renderQueue = 3101;
                fills[i] = Quad(row, "Fill", m, new Vector3(0f, y, -0.0005f), new Vector3(BarLength, BarHeight, 1f));
                if (i == 2) eitrRow = row.gameObject;
            }
        }

        static Transform Quad(Transform parent, string name, Material m, Vector3 pos, Vector3 scale)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            q.name = name;
            q.transform.SetParent(parent, false);
            q.transform.localPosition = pos;
            q.transform.localScale = scale;
            var r = q.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return q.transform;
        }
    }
}
