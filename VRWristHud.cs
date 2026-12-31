using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// Health / stamina / eitr on the left wrist, with notches and values. Round (WristHudRound): health is the left half
    /// of a ring and stamina the right half, both filling from the bottom up; eitr is a thinner ring inside it.
    /// Otherwise three straight bars.
    /// </summary>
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

        // ---- round layout
        /// <summary>Read once when the watch is built, so the parts never mix layouts (changing it needs a restart).</summary>
        static bool round;
        /// <summary>How much further down the round watch reaches than the straight bars (for what sits below it).</summary>
        public static float ExtraHeight => Plugin.WristHudRound.Value ? 0.036f : 0f;
        const int ArcSegments = 48;
        // Per value: outer/inner radius, and the angle (degrees, 0 = right, 90 = top) where it is empty and where it is full.
        static readonly float[] ArcOuter = { 0.042f, 0.042f, 0.0315f }, ArcInner = { 0.034f, 0.034f, 0.027f };
        static readonly float[] ArcEmpty = { 267f, -87f, 267f }, ArcFull = { 93f, 87f, -87f };
        static readonly Color[] ArcTextColors = { new Color(1f, 0.7f, 0.66f), new Color(1f, 0.93f, 0.55f), new Color(0.75f, 0.83f, 1f) };
        static readonly Mesh[] arcMeshes = new Mesh[3];
        static readonly float[] arcPct = new float[3];
        static readonly Vector3[] arcVerts = new Vector3[(ArcSegments + 1) * 2];

        /// <summary>Flat arc in the XY plane, readable from -Z like the quads.</summary>
        internal static Mesh ArcMesh(float outer, float inner, float fromDeg, float toDeg)
        {
            var mesh = new Mesh();
            SetArc(mesh, outer, inner, fromDeg, toDeg);
            var tris = new int[ArcSegments * 6];
            for (int i = 0; i < ArcSegments; i++)
            {
                int o = i * 6, v = i * 2;   // vertex pairs: outer, inner
                tris[o] = v; tris[o + 1] = v + 1; tris[o + 2] = v + 2;
                tris[o + 3] = v + 2; tris[o + 4] = v + 1; tris[o + 5] = v + 3;
            }
            mesh.triangles = tris;
            // Fixed bounds: the arc changes length all the time.
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(outer * 2f, outer * 2f, 0.002f));
            return mesh;
        }

        static void SetArc(Mesh mesh, float outer, float inner, float fromDeg, float toDeg)
        {
            for (int i = 0; i <= ArcSegments; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, (float)i / ArcSegments) * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                arcVerts[i * 2] = dir * outer;
                arcVerts[i * 2 + 1] = dir * inner;
            }
            mesh.vertices = arcVerts;
        }

        internal static Transform MeshObject(Transform parent, string name, Mesh mesh, Material m, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        /// <summary>Stack the values (and the ammo counter below them) in the middle of the ring, as large as fits.</summary>
        static void PlaceRoundLabels(bool hasEitr, bool hasAmmo)
        {
            int lines = 2 + (hasEitr ? 1 : 0) + (hasAmmo ? 1 : 0);
            // The eitr ring leaves less room inside. TMP font size 0.1 = 1 cm.
            float font = lines == 4 ? 0.065f : hasEitr ? 0.085f : 0.1f;
            float step = lines == 4 ? 0.0095f : hasEitr ? 0.0125f : 0.0145f;
            float y = (lines - 1) * 0.5f * step;
            for (int i = 0; i < 3; i++)
            {
                if (i == 2 && !hasEitr) continue;
                if (labels[i] != null)
                {
                    labels[i].transform.localPosition = new Vector3(0f, y, -0.0012f);
                    labels[i].fontSize = font;
                }
                y -= step;
            }
            if (hasAmmo) PlaceAmmo(y, font);
        }

        // ---- ammo counter: icon + how many you carry of the arrows/bolts you have selected (equipped)

        static Transform ammoRow;
        static SpriteRenderer ammoIcon;
        static TMPro.TextMeshPro ammoText;
        static Player ammoPlayer;
        static ItemDrop.ItemData ammoItem;
        static int ammoShown = -1;

        static bool UpdateAmmo(Player p)
        {
            int count = 0;
            if (Plugin.WristAmmo.Value)
            {
                if (ammoPlayer != p) { ammoPlayer = p; ammoItem = null; }
                var inv = p.GetInventory();
                var selected = p.GetAmmoItem();
                if (selected != null) ammoItem = selected;
                // Deselected. (If the stack is gone instead, it was used up: keep counting the other stacks, because
                // the game only selects the next one when you shoot again.)
                else if (ammoItem != null && inv.ContainsItem(ammoItem)) ammoItem = null;
                if (ammoItem != null)
                    foreach (var it in inv.GetAllItems())
                        if (it.m_shared.m_name == ammoItem.m_shared.m_name) count += it.m_stack;
            }
            if (count > 0 && ammoRow == null) BuildAmmo();
            if (ammoRow == null) return false;
            if (ammoRow.gameObject.activeSelf != count > 0) ammoRow.gameObject.SetActive(count > 0);
            if (count == 0) return false;
            if (count != ammoShown) { ammoShown = count; ammoText.text = count.ToString(); }
            var icon = ammoItem.GetIcon();
            if (ammoIcon.sprite != icon) ammoIcon.sprite = icon;
            return true;
        }

        static void BuildAmmo()
        {
            var hud = Hud.instance;
            if (GameText(hud) == null) return;   // borrow the game's font
            ammoShown = -1;
            ammoRow = new GameObject("Ammo").transform;
            ammoRow.SetParent(root, false);
            var ic = new GameObject("Icon");
            ic.transform.SetParent(ammoRow, false);
            ammoIcon = ic.AddComponent<SpriteRenderer>();
            ammoIcon.material.renderQueue = 3200;   // over the dark watch face
            ammoText = MakeText(ammoRow, hud, Color.white);
            ammoText.alignment = TMPro.TextAlignmentOptions.Left;
        }

        static void PlaceAmmo(float y, float font)
        {
            float size = font * 0.13f;   // icon a bit taller than the text
            ammoRow.localPosition = new Vector3(0f, y, -0.0012f);
            ammoText.fontSize = font;
            // The text box is centred on its position and the text starts at its left edge.
            ammoText.transform.localPosition = new Vector3(ammoText.rectTransform.sizeDelta.x * 0.5f - size * 0.1f, 0f, 0f);
            ammoIcon.transform.localPosition = new Vector3(-size * 0.75f, 0f, 0f);
            if (ammoIcon.sprite == null) return;
            var b = ammoIcon.sprite.bounds.size;
            ammoIcon.transform.localScale = Vector3.one * (size / Mathf.Max(b.x, b.y, 0.0001f));
        }

        /// <summary>The game text whose look our numbers copy: the timer under a status effect (else the forsaken power's name).</summary>
        static TMPro.TMP_Text GameText(Hud hud)
        {
            if (hud == null) return null;
            var time = hud.m_statusEffectTemplate != null ? hud.m_statusEffectTemplate.Find("TimeText") : null;
            var t = time != null ? time.GetComponent<TMPro.TMP_Text>() : null;
            if (t != null && t.font != null) return t;
            return hud.m_gpName != null && hud.m_gpName.font != null ? hud.m_gpName : null;
        }

        /// <summary>Same font and outline style as the status effect timers, with a white base so our own text colours come out right.</summary>
        internal static void UseGameFont(TMPro.TMP_Text t, Hud hud)
        {
            var from = GameText(hud);
            if (from == null) return;
            t.font = from.font;
            t.fontSharedMaterial = from.fontSharedMaterial;
            t.fontStyle = from.fontStyle;
            t.fontMaterial.SetColor("_FaceColor", Color.white);   // fontMaterial = our own copy
        }

        /// <summary>
        /// Text with a fixed font size. TMP's auto-sizing works in steps of 0.05, which at wrist scale is the
        /// difference between far too small and twice that.
        /// </summary>
        static TMPro.TextMeshPro MakeText(Transform parent, Hud hud, Color color)
        {
            var go = new GameObject("Value");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TMPro.TextMeshPro>();
            UseGameFont(t, hud);
            t.enableAutoSizing = false;
            t.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            t.overflowMode = TMPro.TextOverflowModes.Overflow;
            t.alignment = TMPro.TextAlignmentOptions.Center;
            t.rectTransform.sizeDelta = new Vector2(0.06f, 0.012f);
            t.fontSize = 0.08f;
            t.color = color;
            t.fontMaterial.renderQueue = 3200;
            return t;
        }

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
            bool hasAmmo = UpdateAmmo(p);
            if (round) PlaceRoundLabels(hasEitr, hasAmmo);
            else if (hasAmmo) PlaceAmmo(BarHeight + Gap + 0.014f, 0.08f);   // above the bars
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
                float length = BarHeight;
                if (round)
                {
                    float deg = Mathf.Lerp(ArcEmpty[i], ArcFull[i], v / max), rad = deg * Mathf.Deg2Rad;
                    float mid = (ArcOuter[i] + ArcInner[i]) * 0.5f;
                    length = ArcOuter[i] - ArcInner[i];
                    list[k].localPosition = new Vector3(Mathf.Cos(rad) * mid, Mathf.Sin(rad) * mid, -0.0008f);
                    list[k].localRotation = Quaternion.Euler(0f, 0f, deg - 90f);   // across the ring
                }
                else list[k].localPosition = new Vector3(-BarLength * 0.5f + BarLength * v / max, y, -0.0008f);
                list[k].localScale = new Vector3(major ? 0.0012f : 0.0006f, length * (major ? 1f : 0.6f), 1f);
                list[k].GetComponent<MeshRenderer>().sharedMaterial = major ? notchMajorMat : notchMat;
            }
        }

        static void UpdateLabel(int i, float value, float max)
        {
            if (!Plugin.WristBarNumbers.Value || rows == null) { if (labels[i] != null) labels[i].gameObject.SetActive(false); return; }
            if (labels[i] == null)
            {
                var hud = Hud.instance;
                if (GameText(hud) == null) return;   // borrow the game's font
                if (round) { labels[i] = MakeText(rows[i], hud, ArcTextColors[i]); labelValue[i] = -1; }   // coloured: no bar behind it
                else
                {
                    var go = new GameObject("Value");
                    go.transform.SetParent(rows[i], false);
                    go.transform.localPosition = new Vector3(0f, (1 - i) * (BarHeight + Gap), -0.0012f);
                    var t = go.AddComponent<TMPro.TextMeshPro>();
                    UseGameFont(t, hud);
                    t.alignment = TMPro.TextAlignmentOptions.Center;
                    t.enableAutoSizing = true;
                    t.fontSizeMin = 0.01f; t.fontSizeMax = 1f;
                    t.rectTransform.sizeDelta = new Vector2(BarLength * 0.9f, BarHeight * 0.95f);
                    t.color = Color.white;
                    // Draw after the coloured fills (queue 3101) and notches, so the numbers are always on top.
                    t.fontMaterial.renderQueue = 3200;
                    labels[i] = t;
                    labelValue[i] = -1;
                }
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
            if (round)
            {
                if (Mathf.Abs(pct - arcPct[i]) < 0.001f) return;
                arcPct[i] = pct;
                SetArc(arcMeshes[i], ArcOuter[i], ArcInner[i], ArcEmpty[i], Mathf.Lerp(ArcEmpty[i], ArcFull[i], pct));
                return;
            }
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
            round = Plugin.WristHudRound.Value;
            if (round) MeshObject(root, "Face", ArcMesh(ArcOuter[0] + 0.0015f, 0f, 0f, 360f), bgMat, Vector3.zero);
            for (int i = 0; i < 3; i++)
            {
                float y = (1 - i) * (BarHeight + Gap);
                var row = new GameObject("Row" + i).transform;
                row.SetParent(root, false);
                row.localPosition = Vector3.zero;
                rows[i] = row;
                if (!round) Quad(row, "Bg", bgMat, new Vector3(0f, y, 0f), new Vector3(BarLength + 0.003f, BarHeight + 0.003f, 1f));
                var m = new Material(sh);
                m.SetColor("_Color", Colors[i]);
                m.SetInt("_Cull", (int)CullMode.Off);
                m.renderQueue = 3101;
                if (round)
                {
                    arcMeshes[i] = ArcMesh(ArcOuter[i], ArcInner[i], ArcEmpty[i], ArcFull[i]);
                    arcPct[i] = 1f;
                    fills[i] = MeshObject(row, "Fill", arcMeshes[i], m, new Vector3(0f, 0f, -0.0005f));
                }
                else fills[i] = Quad(row, "Fill", m, new Vector3(0f, y, -0.0005f), new Vector3(BarLength, BarHeight, 1f));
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
