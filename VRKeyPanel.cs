using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ValheimVR
{
    /// <summary>
    /// The mod's own keyboard: a world-space panel in front of you, used with the menu laser (VRUI.Point asks it first).
    /// It does its own hit test instead of going through Unity's EventSystem, so the text field keeps its focus.
    /// Text handling is in VRKeyboard.
    /// </summary>
    internal static class VRKeyPanel
    {
        class Key { public Image image; public TextMeshProUGUI label; public Rect rect; public string normal, shifted, action; }

        const float Unit = 80f, Gap = 6f, Pad = 14f;   // canvas units
        const int Columns = 12;
        static readonly string[] Normal = { "1234567890-=", "qwertyuiop[]", "asdfghjkl;'\\", "zxcvbnm,./`" };
        static readonly string[] Shifted = { "!@#$%^&*()_+", "QWERTYUIOP{}", "ASDFGHJKL:\"|", "ZXCVBNM<>?~" };

        static readonly Color KeyColor = new Color(0.20f, 0.22f, 0.26f, 1f), HoverColor = new Color(0.35f, 0.50f, 0.70f, 1f),
                              ActiveColor = new Color(0.55f, 0.42f, 0.15f, 1f);

        static GameObject root;
        static readonly List<Key> keys = new List<Key>();
        static Key hover;
        static Vector2 size;
        static int shift;   // 0 off, 1 next letter, 2 locked

        public static bool Visible => root != null && root.activeSelf;

        public static void Show(TMP_FontAsset font)
        {
            var vr = VRManager.Instance;
            if (vr == null || vr.Rig == null) return;
            if (root == null) Build(vr.Rig);
            foreach (var k in keys) if (font != null && k.label.font != font) { k.label.font = font; OnTop(k.label); }

            Vector3 offset = Plugin.KeyboardOffset.Value;
            if (offset.sqrMagnitude < 0.04f) offset = new Vector3(0f, -0.55f, 0.75f);
            Vector3 head = vr.Head.localPosition;
            Vector3 pos = head + Quaternion.Euler(0f, vr.Head.localEulerAngles.y, 0f) * offset;
            root.transform.localPosition = pos;
            root.transform.localRotation = Quaternion.LookRotation(pos - head, Vector3.up);   // tilted towards your head
            root.transform.localScale = Vector3.one * (Plugin.KeyboardWidth.Value / size.x);
            shift = 0; hover = null;
            Refresh();
            root.SetActive(true);
        }

        public static void Hide() { if (root != null) root.SetActive(false); }

        /// <summary>Laser on the keyboard? pressed = the trigger went down this frame.</summary>
        public static bool Point(Vector3 origin, Vector3 dir, bool pressed, bool left, out Vector3 point, out Quaternion rotation)
        {
            point = Vector3.zero; rotation = Quaternion.identity;
            if (!Visible) return false;
            var t = root.transform;
            float dist;
            bool hit = new Plane(-t.forward, t.position).Raycast(new Ray(origin, dir), out dist) && dist > 0f && dist < 5f;
            Vector2 p = Vector2.zero;
            if (hit)
            {
                point = origin + dir * dist; rotation = t.rotation;
                p = t.InverseTransformPoint(point);
                hit = Mathf.Abs(p.x) <= size.x * 0.5f && Mathf.Abs(p.y) <= size.y * 0.5f;
            }
            Key now = null;
            if (hit) foreach (var k in keys) if (k.rect.Contains(p)) { now = k; break; }
            if (now != hover) { hover = now; Refresh(); if (now != null) VRInput.Haptic(left, 0.01f, 150f, 0.15f); }
            if (pressed && now != null) { VRInput.Haptic(left, 0.02f, 200f, 0.4f); Press(now); }
            return hit;
        }

        static void Press(Key k)
        {
            if (k.action == "shift") { shift = (shift + 1) % 3; Refresh(); return; }
            if (k.action != null) { VRKeyboard.PanelAction(k.action); return; }
            VRKeyboard.PanelType(shift > 0 ? k.shifted : k.normal);
            if (shift == 1) { shift = 0; Refresh(); }
        }

        static void Refresh()
        {
            foreach (var k in keys)
            {
                k.image.color = k == hover ? HoverColor : k.action == "shift" && shift > 0 ? ActiveColor : KeyColor;
                string text = k.action == "shift" ? (shift == 2 ? "SHIFT LOCK" : "Shift") : k.action != null ? k.normal : shift > 0 ? k.shifted : k.normal;
                if (k.label.text != text) k.label.text = text;
            }
        }

        // ------------------------------------------------------------------ building

        static Material imageMat;

        static void Build(Transform rig)
        {
            keys.Clear();
            size = new Vector2(Columns * Unit + 2f * Pad, 5f * Unit + 2f * Pad);
            imageMat = new Material(Shader.Find("UI/Default"));
            imageMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);   // never hidden behind the world

            root = new GameObject("VRKeyboard", typeof(RectTransform));
            root.transform.SetParent(rig, false);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 100;   // over the menu panel
            ((RectTransform)root.transform).sizeDelta = size;
            MakeImage("Background", new Rect(-size * 0.5f, size), new Color(0.05f, 0.06f, 0.08f, 0.96f));

            for (int row = 0; row < 4; row++)
            {
                int first = Columns - Normal[row].Length;   // the last row starts after Shift
                for (int i = 0; i < Normal[row].Length; i++)
                    Add(row, first + i, 1f, Normal[row][i].ToString(), Shifted[row][i].ToString(), null);
            }
            Add(3, 0, 1f, "Shift", null, "shift");
            Add(4, 0, 1.5f, "Close", null, "close");
            Add(4, 1.5f, 1f, "<", null, "left");
            Add(4, 2.5f, 1f, ">", null, "right");
            Add(4, 3.5f, 4.5f, "Space", null, "space");
            Add(4, 8f, 2f, "Backspace", null, "backspace");
            Add(4, 10f, 2f, "Done", null, "done");
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = VRCinema.OverlayLayer;
        }

        static Image MakeImage(string name, Rect r, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(root.transform, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = r.size; rt.anchoredPosition = r.center;
            var img = go.AddComponent<Image>();
            img.material = imageMat; img.color = color; img.raycastTarget = false;
            return img;
        }

        static void Add(int row, float col, float width, string normal, string shifted, string action)
        {
            var r = new Rect(-size.x * 0.5f + Pad + col * Unit, size.y * 0.5f - Pad - (row + 1) * Unit, width * Unit, Unit);
            var k = new Key { rect = r, normal = normal, shifted = shifted, action = action };
            k.image = MakeImage("Key " + normal, new Rect(r.x + Gap * 0.5f, r.y + Gap * 0.5f, r.width - Gap, r.height - Gap), KeyColor);

            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(k.image.transform, false);
            k.label = go.AddComponent<TextMeshProUGUI>();
            k.label.rectTransform.sizeDelta = new Vector2(r.width - Gap - 8f, r.height - Gap - 8f);
            k.label.alignment = TextAlignmentOptions.Center;
            k.label.enableAutoSizing = true; k.label.fontSizeMin = 8f; k.label.fontSizeMax = action != null ? 26f : 42f;
            k.label.richText = false;   // "<" is a key, not a tag
            k.label.color = Color.white; k.label.raycastTarget = false;
            k.label.text = normal;
            OnTop(k.label);
            keys.Add(k);
        }

        static void OnTop(TextMeshProUGUI label)
        {
            if (label.font != null) label.fontMaterial.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        }
    }
}
