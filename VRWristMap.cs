using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ValheimVR
{
    /// <summary>
    /// Makes Valheim's small minimap (moved onto the wrist by VRHudLayout) round. Vanilla layout: a 200x200 frame with a
    /// 188x188 map in it, the wind arrow in the bottom-left corner and the biome name along the top.
    /// The map is drawn as a disc instead of masked: a UI Mask makes a copy of the map material, which would miss the
    /// position and zoom the game keeps setting on the original.
    /// </summary>
    internal static class VRWristMap
    {
        /// <summary>Width of the whole vanilla minimap relative to the map picture inside it.</summary>
        public const float FrameToMap = 200f / 188f;

        static Minimap setUpFor;
        static Transform rim;

        static Transform canvasT;
        static float diameter, nearZoom;

        /// <summary>The map's canvas while the map is shown on the wrist, else null (touch target of VRWristButtons).</summary>
        public static Transform TouchTarget =>
            Plugin.WristMinimap.Value && setUpFor != null && setUpFor == Minimap.instance && setUpFor.m_smallRoot.activeSelf ? canvasT : null;
        public static float Radius => diameter * 0.5f;

        /// <summary>Switch between the game's normal minimap zoom and zoomed out.</summary>
        public static void ToggleZoom()
        {
            var map = Minimap.instance;
            if (map == null || setUpFor != map) return;
            float far = nearZoom * Mathf.Clamp(Plugin.WristMinimapZoomOut.Value, 1.5f, 20f);
            map.SmallZoom = map.SmallZoom > Mathf.Sqrt(nearZoom * far) ? nearZoom : far;
        }

        public static void Update(Minimap map, Transform canvas, Transform parent, Vector3 pos, float size)
        {
            if (setUpFor != map) { setUpFor = map; nearZoom = map.SmallZoom; SetUp(map); }
            canvasT = canvas;
            diameter = size;
            canvas.localPosition = pos;

            if (rim == null)
            {
                var m = new Material(Shader.Find("Hidden/Internal-Colored"));
                m.SetColor("_Color", new Color(0.16f, 0.12f, 0.08f, 1f));
                m.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                m.renderQueue = 3100;
                rim = VRWristHud.MeshObject(parent, "VRWristMapRim", VRWristHud.ArcMesh(0.53f, 0.495f, 0f, 360f), m, pos);
            }
            rim.localPosition = pos;
            rim.localScale = new Vector3(size, size, 1f);
            // The game turns the small map off in no-map worlds and while the large map is open.
            bool on = map.m_smallRoot.activeSelf;
            if (rim.gameObject.activeSelf != on) rim.gameObject.SetActive(on);
            if (!on) return;

            var rect = map.m_mapImageSmall.rectTransform.rect;
            float radius = rect.width * 0.5f;
            // Out of the (cut off) corner, onto the rim.
            if (map.m_windMarker != null) map.m_windMarker.anchoredPosition = new Vector2(-1f, -1f) * (radius * 0.7071f);
            if (map.m_biomeNameSmall != null) map.m_biomeNameSmall.rectTransform.anchoredPosition = new Vector2(0f, -radius - 24f);
            ClipPins(map.m_pinRootSmall, radius);
            ClipPins(map.m_pinNameRootSmall, radius);
        }

        static void SetUp(Minimap map)
        {
            // The minimap may have been hidden earlier (WristMinimap was off).
            var group = map.m_smallRoot.GetComponent<CanvasGroup>();
            if (group != null) group.alpha = 1f;

            // Hide the square frame and the (invisible) click area.
            foreach (var g in map.m_smallRoot.GetComponents<Graphic>()) g.enabled = false;
            foreach (Transform c in map.m_smallRoot.transform)
                if (c.name == "MapClick") foreach (var g in c.GetComponents<Graphic>()) g.enabled = false;

            foreach (var img in map.m_smallRoot.GetComponentsInChildren<Image>(true)) FixMaterial(img);
            if (map.m_mapImageSmall.GetComponent<DiscMesh>() == null) map.m_mapImageSmall.gameObject.AddComponent<DiscMesh>();

            var biome = map.m_biomeNameSmall;
            if (biome != null)
            {
                biome.rectTransform.anchorMin = biome.rectTransform.anchorMax = biome.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                biome.alignment = TMPro.TextAlignmentOptions.Center;
            }
            Plugin.Log.LogDebug("Wrist minimap set up (map material: " + map.m_mapImageSmall.material.shader.name + ").");
        }

        /// <summary>Valheim's lit GUI shader draws nothing on a world-space canvas (see the status effects).</summary>
        static void FixMaterial(Image img)
        {
            if (img.material != null && img.material.shader != null && img.material.shader.name == "Custom/LitGui") img.material = null;
        }

        /// <summary>The game shows every pin inside the square map: hide the ones in the cut-off corners.</summary>
        static void ClipPins(RectTransform root, float radius)
        {
            if (root == null) return;
            Vector2 centre = root.rect.center;
            for (int i = 0; i < root.childCount; i++)
            {
                var pin = root.GetChild(i);
                CanvasGroup g;
                if (!pin.TryGetComponent(out g))
                {
                    // New pin: spawned with the prefab's UI layer, which the headset cameras don't draw.
                    g = pin.gameObject.AddComponent<CanvasGroup>();
                    g.blocksRaycasts = false;
                    foreach (var t in pin.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
                    foreach (var img in pin.GetComponentsInChildren<Image>(true)) FixMaterial(img);
                }
                float alpha = ((Vector2)pin.localPosition - centre).sqrMagnitude < radius * radius ? 1f : 0f;
                if (g.alpha != alpha) g.alpha = alpha;
            }
        }

        /// <summary>
        /// The game turns the arrows by setting their WORLD rotation, which only works on a flat screen. Use the same
        /// angle relative to the map instead. Only right after the game set it (parents have moved by the next frame).
        /// </summary>
        static void MakeLocal(Minimap map, RectTransform marker)
        {
            if (setUpFor == map && marker != null) marker.localRotation = marker.rotation;
        }

        [HarmonyPatch(typeof(Minimap), "UpdatePlayerMarker")]
        static class PlayerMarkerPatch
        {
            static void Postfix(Minimap __instance)
            {
                MakeLocal(__instance, __instance.m_smallMarker);
                if (__instance.m_smallShipMarker != null && __instance.m_smallShipMarker.gameObject.activeSelf)
                    MakeLocal(__instance, __instance.m_smallShipMarker);
            }
        }

        [HarmonyPatch(typeof(Minimap), "UpdateWindMarker")]
        static class WindMarkerPatch
        {
            static void Postfix(Minimap __instance) { MakeLocal(__instance, __instance.m_windMarker); }
        }

        /// <summary>Draws a RawImage as a disc instead of a rectangle, with the same texture mapping.</summary>
        class DiscMesh : BaseMeshEffect
        {
            const int Segments = 64;

            public override void ModifyMesh(VertexHelper vh)
            {
                var raw = graphic as RawImage;
                if (!IsActive() || raw == null) return;
                Rect r = raw.rectTransform.rect, uv = raw.uvRect;
                vh.Clear();
                var v = UIVertex.simpleVert;
                v.color = raw.color;
                v.position = r.center;
                v.uv0 = uv.center;
                vh.AddVert(v);
                for (int i = 0; i <= Segments; i++)
                {
                    float a = Mathf.PI * 2f * i / Segments;
                    float x = 0.5f + Mathf.Cos(a) * 0.5f, y = 0.5f + Mathf.Sin(a) * 0.5f;
                    v.position = new Vector3(r.xMin + r.width * x, r.yMin + r.height * y, 0f);
                    v.uv0 = new Vector2(uv.xMin + uv.width * x, uv.yMin + uv.height * y);
                    vh.AddVert(v);
                    if (i > 0) vh.AddTriangle(0, i + 1, i);
                }
            }
        }
    }
}
