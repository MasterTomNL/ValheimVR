using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// Laser-pointer UI.
    ///  - Every screen-space Canvas is redirected to a private UI camera that renders into a RenderTexture.
    ///  - That texture is shown on a floating panel in front of you.
    ///  - A laser from the controller hits the panel; the hit point drives a virtual Input System mouse,
    ///    so Valheim's own UI (buttons, sliders, inventory drag, scroll lists) works unchanged.
    /// </summary>
    internal class VRUI : MonoBehaviour
    {
        public static VRUI Instance { get; private set; }
        public RenderTexture Texture { get; private set; }

        /// <summary>A menu/inventory/map has the cursor (or we're in the main menu): laser on, combat buttons off.</summary>
        public bool UiMode { get; private set; }

        Camera uiCam;
        Transform panel;
        Material panelMat;
        LineRenderer laser;
        Transform dot;
        Mouse vmouse;
        bool laserLeft;
        bool lastUiMode;
        bool panelPlaced;
        int uiLayerMask = 1 << 5;   // "UI"
        float scanTimer;
        bool loggedModule;
        bool wasClicking;
        readonly HashSet<int> convertedCanvases = new HashSet<int>();

        void Awake()
        {
            Instance = this;
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (a, b) => sceneChanged = true;
        }

        void Start()
        {
            var camGo = new GameObject("VRUICamera");
            DontDestroyOnLoad(camGo);
            camGo.transform.position = new Vector3(0f, -5000f, 0f);   // out of the way of the world
            uiCam = camGo.AddComponent<Camera>();
            uiCam.clearFlags = CameraClearFlags.SolidColor;
            uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            uiCam.cullingMask = uiLayerMask;
            uiCam.nearClipPlane = 0.01f;
            uiCam.farClipPlane = 10f;
            uiCam.depth = -100f;
            uiCam.stereoTargetEye = StereoTargetEyeMask.None;
            EnsureTexture();

            // Panel: a quad (faces -Z, i.e. visible when you look along +Z at it), always drawn on top.
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.name = "VRUIPanel";
            panel = q.transform;
            panelMat = new Material(Shader.Find("UI/Default"));
            panelMat.mainTexture = Texture;
            panelMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            panelMat.renderQueue = 4000;
            var mr = q.GetComponent<MeshRenderer>();
            mr.material = panelMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            panel.gameObject.SetActive(false);

            // Laser + hit dot
            var lg = new GameObject("VRLaser");
            laser = lg.AddComponent<LineRenderer>();
            laser.useWorldSpace = true;
            laser.positionCount = 2;
            laser.startWidth = 0.004f; laser.endWidth = 0.002f;
            laser.shadowCastingMode = ShadowCastingMode.Off;
            laser.receiveShadows = false;
            var laserMat = new Material(Shader.Find("UI/Default"));
            laserMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            laserMat.renderQueue = 4001;
            laser.material = laserMat;
            laser.startColor = new Color(0.6f, 0.85f, 1f, 0.9f);
            laser.endColor = new Color(0.6f, 0.85f, 1f, 0.3f);
            laser.sortingOrder = 200;   // over our keyboard (sorting order 100)
            lg.SetActive(false);

            var d = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(d.GetComponent<Collider>());
            d.name = "VRLaserDot";
            dot = d.transform;
            dot.localScale = Vector3.one * 0.012f;
            var dotMat = new Material(laserMat) { renderQueue = 4002 };
            dotMat.color = Color.white;
            d.GetComponent<MeshRenderer>().material = dotMat;
            d.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            d.GetComponent<MeshRenderer>().sortingOrder = 201;
            d.SetActive(false);

            foreach (var go in new[] { q, lg, d }) { DontDestroyOnLoad(go); go.layer = VRCinema.OverlayLayer; }

            try
            {
                vmouse = InputSystem.AddDevice<Mouse>("ValheimVRMouse");
                Plugin.Log.LogInfo("Virtual mouse added for the laser pointer.");
            }
            catch (System.Exception e) { Plugin.Log.LogError("Could not add virtual mouse: " + e.Message); }
        }

        void EnsureTexture()
        {
            int w = Mathf.Max(Screen.width, 640), h = Mathf.Max(Screen.height, 360);
            if (Texture != null && Texture.width == w && Texture.height == h) return;
            if (Texture != null) { uiCam.targetTexture = null; Texture.Release(); Destroy(Texture); }
            Texture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            Texture.Create();
            uiCam.targetTexture = Texture;
            if (panelMat != null) panelMat.mainTexture = Texture;
        }

        void Update()
        {
            if (uiCam == null) return;
            EnsureTexture();
            scanTimer -= Time.unscaledDeltaTime;
            if (scanTimer <= 0f) { scanTimer = 0.5f; ConvertCanvases(); }
        }

        /// <summary>Move every root screen-space canvas onto our UI camera.</summary>
        void ConvertCanvases()
        {
#pragma warning disable CS0618 // FindObjectsOfType is deprecated in Unity 6 but still works and is simplest here
            var canvases = FindObjectsOfType<Canvas>();
#pragma warning restore CS0618
            foreach (var c in canvases)
            {
                if (!c.isRootCanvas) continue;
                bool overlay = c.renderMode == RenderMode.ScreenSpaceOverlay;
                bool otherCam = c.renderMode == RenderMode.ScreenSpaceCamera && c.worldCamera != uiCam;
                if (!overlay && !otherCam) continue;
                if (convertedCanvases.Add(c.GetInstanceID()))
                    Plugin.Log.LogInfo("UI canvas -> VR panel: '" + c.name + "' (was " + c.renderMode + ", layer " + c.gameObject.layer + ")");
                c.renderMode = RenderMode.ScreenSpaceCamera;
                c.worldCamera = uiCam;
                c.planeDistance = 1f;
                // Canvases on the Default layer (e.g. cutscene subtitles) would be invisible to the UI camera,
                // which must not draw Default (that's the world). Move them to the UI layer.
                if (c.gameObject.layer == 0) SetLayerRecursive(c.transform, 5);
                int bit = 1 << c.gameObject.layer;
                if ((uiLayerMask & bit) == 0) { uiLayerMask |= bit; uiCam.cullingMask = uiLayerMask; }
            }
        }

        static void SetLayerRecursive(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayerRecursive(t.GetChild(i), layer);
        }

        /// <summary>Called by VRManager every frame after the rig has been positioned.</summary>
        public void Tick()
        {
            var vr = VRManager.Instance;
            if (panel == null || vr == null) return;

            UiMode = !VRManager.InGame || ZCursor.LockState != CursorLockMode.Locked || VRKeyPanel.Visible;

            panel.gameObject.SetActive(true);
            float aspect = Texture != null ? (float)Texture.height / Texture.width : 9f / 16f;
            // Bigger panel while a menu/inventory/map is open (menus are dense: more width = bigger text).
            bool cinema = VRCinema.Active;
            bool map = UiMode && VRManager.InGame && Minimap.IsOpen();
            float width = cinema ? Plugin.CinemaWidth.Value : map ? Plugin.UiMapWidth.Value : UiMode ? Plugin.UiMenuWidth.Value : Plugin.UiWidth.Value;
            // Your own arrow on the large map: Valheim sizes it for a flat screen, too small to spot in the headset.
            if (map && Minimap.instance != null && Minimap.instance.m_largeMarker != null)
                Minimap.instance.m_largeMarker.localScale = Vector3.one * Plugin.MapPlayerIconScale.Value;
            panel.localScale = new Vector3(width, width * aspect, 1f);

            // The panel lives in rig (tracking) space and lazily follows your head:
            //  - snaps in front of you on first use / scene change,
            //  - re-centres when a menu opens,
            //  - glides back in front of you when you look further away than the follow angle.
            float headYaw = vr.Head.localEulerAngles.y;
            if (vr.Head.localPosition.sqrMagnitude < 0.0001f) { panel.gameObject.SetActive(false); return; }   // no head pose yet
            bool snap = !panelPlaced || sceneChanged;
            float follow = UiMode ? Plugin.MenuFollowAngle.Value : Plugin.HudFollowAngle.Value;
            if (snap || (UiMode && !lastUiMode) || Mathf.Abs(Mathf.DeltaAngle(targetYaw, headYaw)) > follow)
            {
                targetYaw = headYaw;
                targetCenter = vr.Head.localPosition;
            }
            if (snap) { currentYaw = targetYaw; currentCenter = targetCenter; panelPlaced = true; sceneChanged = false; }
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 5f);
            currentYaw = Mathf.LerpAngle(currentYaw, targetYaw, k);
            currentCenter = Vector3.Lerp(currentCenter, targetCenter, k);

            // Inventory open: Valheim lays it out for a flat screen (inventory top-left, crafting right), which
            // on a 2.4 m panel ends up small, high and off to the side. Pull the panel closer and slide it so
            // the bounding box of the open inventory windows sits straight in front of your eyes.
            bool inv = UiMode && VRManager.InGame && InventoryGui.instance != null && InventoryGui.IsVisible();
            // Main menu > Start game (world list): Valheim puts the window at the far left edge, far from the campfire
            // and your character in the middle. Slide it right until it ends just left of the centre, so the window,
            // the campfire and the character are all in front of you. The camera stays on the campfire.
            Rect r = default(Rect);
            bool menuWin = !inv && UiMode && !VRManager.InGame && !cinema && MenuContentRect(out r);
            bool centre = inv || menuWin;
            Vector2 wantOffset = Vector2.zero;
            if (inv) { CompactInventory(); CentreSplitDialog(); }
            if (inv ? InventoryContentRect(out r) : menuWin)
            {
                float targetX = inv ? 0.5f : 0.5f - r.width * 0.5f - Plugin.MenuWindowGap.Value;
                wantOffset = new Vector2((r.center.x - targetX) * width, (r.center.y - 0.5f) * width * aspect);
                if (menuWin) windowPivotX = (r.center.x - 0.5f) * width;
            }
            // The world list sits off to the side: turn it (around its own centre) to face your head.
            float wantTilt = 0f;
            // Window centre relative to your head (sideways): panel slide (-offset) + window position on the panel.
            if (menuWin) wantTilt = Mathf.Atan2(windowPivotX - wantOffset.x, Plugin.UiDistance.Value) * Mathf.Rad2Deg;
            float wantDist = inv ? Plugin.UiInventoryDistance.Value : Plugin.UiDistance.Value;
            if (snap || (centre && !lastCentre)) { contentOffset = wantOffset; panelDist = wantDist; }
            contentOffset = Vector2.Lerp(contentOffset, wantOffset, k);
            panelDist = Mathf.Lerp(panelDist, wantDist, k);
            if (snap || (centre && !lastCentre)) menuTilt = wantTilt;
            menuTilt = Mathf.LerpAngle(menuTilt, wantTilt, k);
            lastInv = inv;
            lastCentre = centre;

            if (cinema)
            {
                // Cutscene: the panel only carries the subtitles. Lay it flat on the cinema screen, just in front
                // of it, so they sit on the bottom of the video (like the flat game) instead of at another angle.
                var cy = Quaternion.Euler(0f, VRCinema.PlacedYaw, 0f);
                panel.position = vr.Rig.TransformPoint(VRCinema.PlacedCenter + cy * new Vector3(0f, 0f, Plugin.CinemaDistance.Value - 0.05f));
                panel.rotation = vr.Rig.rotation * cy;
                lastUiMode = UiMode;
                if (UiMode) Point(vr); else HideLaser();
                return;
            }

            var yawRot = Quaternion.Euler(0f, currentYaw, 0f);
            var localPos = currentCenter + yawRot * new Vector3(-contentOffset.x, Plugin.UiHeightOffset.Value - contentOffset.y, panelDist);
            panel.position = vr.Rig.TransformPoint(localPos);
            var panelRot = yawRot;
            if (Mathf.Abs(menuTilt) > 0.01f)
            {
                // Rotate around the window's centre so it stays where it is, only turned towards you.
                var pivot = localPos + yawRot * new Vector3(windowPivotX, 0f, 0f);
                var tilt = Quaternion.Euler(0f, menuTilt, 0f);
                localPos = pivot + tilt * (localPos - pivot);
                panelRot = tilt * yawRot;
                panel.position = vr.Rig.TransformPoint(localPos);
            }
            panel.rotation = vr.Rig.rotation * panelRot;
            lastUiMode = UiMode;

            if (UiMode) Point(vr);
            else HideLaser();
        }

        // ---- Inventory compaction: pull the windows left of the screen centre (inventory, chest) and right of it
        // (crafting, tabs) together, leaving only a small gap, instead of hugging the screen edges.
        class Shifted { public Vector3 lastSet, basePos; }
        readonly Dictionary<Transform, Shifted> shifted = new Dictionary<Transform, Shifted>();
        readonly List<RectTransform> invParts = new List<RectTransform>();
        readonly List<Rect> invRects = new List<Rect>();
        bool loggedCompact;

        void CompactInventory()
        {
            var g = InventoryGui.instance;
            var root = g != null ? g.m_inventoryRoot : null;
            if (root == null || uiCam == null) return;
            invParts.Clear(); invRects.Clear();
            foreach (Transform c in root)
            {
                var rt = c as RectTransform;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;
                if (g.m_splitDialog != null && (rt == g.m_splitDialog.transform || g.m_splitDialog.transform.IsChildOf(rt))) continue;   // placed by CentreSplitDialog
                // Base = where the game put it. If it's still where we left it, the game hasn't touched it.
                Shifted sh;
                if (shifted.TryGetValue(rt, out sh) && rt.position == sh.lastSet) rt.position = sh.basePos;
                else { if (sh == null) { sh = new Shifted(); shifted[rt] = sh; } sh.basePos = rt.position; }
                rt.GetWorldCorners(corners);
                float xMin = 1f, xMax = 0f;
                foreach (var w in corners) { float x = uiCam.WorldToViewportPoint(w).x; xMin = Mathf.Min(xMin, x); xMax = Mathf.Max(xMax, x); }
                invParts.Add(rt);
                invRects.Add(Rect.MinMaxRect(xMin, 0f, xMax, 1f));
            }
            // Left group: entirely left of centre; right group: entirely right of it. Anything spanning the
            // centre (full-screen backgrounds, dialogs) stays put.
            float leftMax = -1f, rightMin = 2f;
            for (int i = 0; i < invRects.Count; i++)
            {
                var r = invRects[i];
                if (r.xMax <= 0.5f) leftMax = Mathf.Max(leftMax, r.xMax);
                else if (r.xMin >= 0.5f) rightMin = Mathf.Min(rightMin, r.xMin);
            }
            float shift = 0f;
            const float gap = 0.05f;   // of the screen width (0.02 overlapped slightly)
            if (leftMax >= 0f && rightMin <= 1f && rightMin - leftMax > gap) shift = (rightMin - leftMax - gap) * 0.5f;
            Vector3 camPos = uiCam.transform.position;
            float d = Vector3.Dot(root.position - camPos, uiCam.transform.forward);
            Vector3 worldPerViewport = uiCam.ViewportToWorldPoint(new Vector3(1f, 0.5f, d)) - uiCam.ViewportToWorldPoint(new Vector3(0f, 0.5f, d));
            for (int i = 0; i < invParts.Count; i++)
            {
                var r = invRects[i];
                float dx = r.xMax <= 0.5f ? shift : r.xMin >= 0.5f ? -shift : 0f;
                var rt = invParts[i];
                var sh = shifted[rt];
                rt.position = sh.basePos + worldPerViewport * dx;
                sh.lastSet = rt.position;
            }
            if (!loggedCompact && invParts.Count > 0)
            {
                loggedCompact = true;
                var sb = new System.Text.StringBuilder("Inventory compaction: shift " + shift.ToString("F3") + " of screen width; parts:");
                for (int i = 0; i < invParts.Count; i++)
                    sb.Append(' ').Append(invParts[i].name).Append('[').Append(invRects[i].xMin.ToString("F2")).Append('-').Append(invRects[i].xMax.ToString("F2")).Append(']');
                Plugin.Log.LogInfo(sb.ToString());
            }
        }

        // ---- Split dialog: Valheim puts it left of the inventory. Put its window (m_panel) where the open inventory
        // windows are centred - which the panel placement above puts straight in front of you - on top of everything.
        static readonly HarmonyLib.AccessTools.FieldRef<SplitDialog, RectTransform> SplitPanel =
            HarmonyLib.AccessTools.FieldRefAccess<SplitDialog, RectTransform>("m_panel");
        RectTransform splitOnTop;
        bool splitWasOpen;

        void CentreSplitDialog()
        {
            var g = InventoryGui.instance;
            var sd = g != null ? g.m_splitDialog : null;
            if (sd == null || !sd.gameObject.activeInHierarchy || uiCam == null) { splitWasOpen = false; return; }
            var p = SplitPanel(sd);
            if (p == null) return;

            // Draw above the inventory/crafting windows: a nested canvas with its own sorting. Unity sorts by sorting
            // LAYER first, then order, so take the sorting layer of the canvas above it (a default-layer canvas with a
            // high order still drew behind) and a higher order than every canvas above it. A nested canvas also needs
            // its own raycaster for the laser's clicks to reach its slider and buttons.
            var c = p.GetComponent<Canvas>() ?? p.gameObject.AddComponent<Canvas>();
            if (p.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null) p.gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            if (splitOnTop != p || !splitWasOpen)
            {
                // Once per opening: above EVERY canvas of the inventory screen (the crafting window may have its own).
                Transform top = p;
                foreach (var a in p.GetComponentsInParent<Canvas>(true)) if (a != c) top = a.transform;   // outermost canvas
                int layerId = 0, layerVal = int.MinValue, order = 0;
                foreach (var a in top.GetComponentsInChildren<Canvas>(true))
                {
                    if (a == c) continue;
                    int v = SortingLayer.GetLayerValueFromID(a.sortingLayerID);
                    if (v > layerVal) { layerVal = v; layerId = a.sortingLayerID; order = a.sortingOrder; }
                    else if (v == layerVal) order = Mathf.Max(order, a.sortingOrder);
                }
                c.overrideSorting = true;
                c.sortingLayerID = layerId;
                c.sortingOrder = order + 100;
            }
            splitWasOpen = true;
            if (splitOnTop != p)
            {
                splitOnTop = p;
                int layerId = c.sortingLayerID;
                var sb = new System.Text.StringBuilder("Split dialog: centred in view, sorting layer '" + SortingLayer.IDToName(layerId) + "' order " + c.sortingOrder + "; path:");
                for (Transform t = p; t != null; t = t.parent)
                {
                    var tc = t.GetComponent<Canvas>();
                    sb.Append(' ').Append(t.name).Append("[sib ").Append(t.GetSiblingIndex());
                    if (tc != null) sb.Append(", canvas layer '").Append(tc.sortingLayerName).Append("' order ").Append(tc.sortingOrder).Append(tc.overrideSorting ? " override" : "").Append(", ").Append(tc.renderMode);
                    sb.Append(']');
                }
                Plugin.Log.LogInfo(sb.ToString());
            }

            Rect content, win;
            if (!InventoryContentRect(out content) || !ViewportRect(p, out win)) return;
            // Move by the viewport difference (computed from where it is now, so re-running every frame doesn't drift
            // and it still follows if the game moves it).
            Vector3 camPos = uiCam.transform.position;
            float d = Vector3.Dot(p.position - camPos, uiCam.transform.forward);
            Vector3 from = uiCam.ViewportToWorldPoint(new Vector3(win.center.x, win.center.y, d));
            Vector3 to = uiCam.ViewportToWorldPoint(new Vector3(content.center.x, content.center.y, d));
            p.position += to - from;
        }

        Vector2 contentOffset;
        float panelDist = 1.5f;
        bool lastInv, lastCentre;
        float menuTilt, windowPivotX;
        bool loggedMenuRect;

        /// <summary>Viewport rect of the open main-menu window that should be centred (world list), if any.</summary>
        bool MenuContentRect(out Rect rect)
        {
            rect = default(Rect);
            var fs = FejdStartup.instance;
            if (fs == null || fs.m_startGamePanel == null || !fs.m_startGamePanel.activeInHierarchy) { loggedMenuRect = false; return false; }
            if (!WindowRect(fs.m_startGamePanel.transform, 0, out rect)) return false;
            if (!loggedMenuRect) { loggedMenuRect = true; Plugin.Log.LogInfo("Start game window (viewport) " + rect + ": moving it next to the campfire."); }
            return rect.width < 0.75f;
        }

        /// <summary>The root's rect if it isn't full-screen, else the union of its non-full-screen children (2 levels deep).</summary>
        bool WindowRect(Transform root, int depth, out Rect rect)
        {
            rect = default(Rect);
            if (ViewportRect(root as RectTransform, out rect) && rect.width < 0.9f) return rect.width > 0.02f && rect.height > 0.02f;
            if (depth >= 2) return false;
            bool any = false;
            foreach (Transform c in root)
            {
                Rect cr;
                if (!c.gameObject.activeInHierarchy || !WindowRect(c, depth + 1, out cr)) continue;
                rect = any ? Rect.MinMaxRect(Mathf.Min(rect.xMin, cr.xMin), Mathf.Min(rect.yMin, cr.yMin), Mathf.Max(rect.xMax, cr.xMax), Mathf.Max(rect.yMax, cr.yMax)) : cr;
                any = true;
            }
            return any;
        }

        bool ViewportRect(RectTransform rt, out Rect rect)
        {
            rect = default(Rect);
            if (rt == null || uiCam == null) return false;
            rt.GetWorldCorners(corners);
            float xMin = 1f, yMin = 1f, xMax = 0f, yMax = 0f;
            foreach (var c in corners)
            {
                var v = uiCam.WorldToViewportPoint(c);
                xMin = Mathf.Min(xMin, v.x); xMax = Mathf.Max(xMax, v.x);
                yMin = Mathf.Min(yMin, v.y); yMax = Mathf.Max(yMax, v.y);
            }
            xMin = Mathf.Clamp01(xMin); xMax = Mathf.Clamp01(xMax); yMin = Mathf.Clamp01(yMin); yMax = Mathf.Clamp01(yMax);
            if (xMax <= xMin || yMax <= yMin) return false;
            rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return true;
        }
        static readonly Vector3[] corners = new Vector3[4];

        /// <summary>Viewport-space (0..1, y up) bounds of the visible inventory windows (player, crafting, container).</summary>
        bool InventoryContentRect(out Rect rect)
        {
            rect = default(Rect);
            var g = InventoryGui.instance;
            float xMin = 1f, yMin = 1f, xMax = 0f, yMax = 0f;
            bool any = false;
            foreach (var rt in new RectTransform[] { g.m_player, g.m_crafting, g.m_container })
            {
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;
                rt.GetWorldCorners(corners);
                foreach (var c in corners)
                {
                    var v = uiCam.WorldToViewportPoint(c);
                    xMin = Mathf.Min(xMin, v.x); xMax = Mathf.Max(xMax, v.x);
                    yMin = Mathf.Min(yMin, v.y); yMax = Mathf.Max(yMax, v.y);
                }
                any = true;
            }
            if (!any || xMax <= xMin || yMax <= yMin) return false;
            xMin = Mathf.Clamp01(xMin); xMax = Mathf.Clamp01(xMax); yMin = Mathf.Clamp01(yMin); yMax = Mathf.Clamp01(yMax);
            rect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return true;
        }

        float targetYaw, currentYaw;
        Vector3 targetCenter, currentCenter;
        bool sceneChanged;

        void Point(VRManager vr)
        {
            // Pull a trigger to choose which hand is the pointer.
            if (VRInput.ActionDown("block")) laserLeft = true;
            else if (VRInput.ActionDown("attack")) laserLeft = false;
            var hand = laserLeft ? vr.LeftHand : vr.RightHand;
            if (!hand.gameObject.activeInHierarchy) { HideLaser(); return; }

            Vector3 origin = hand.position, dir = hand.forward;
            var plane = new Plane(-panel.forward, panel.position);   // quad's visible face points to -Z
            var ray = new Ray(origin, dir);
            float dist;
            bool hit = plane.Raycast(ray, out dist) && dist > 0f && dist < 10f;
            Vector2 uv = Vector2.zero;
            if (hit)
            {
                Vector3 local = panel.InverseTransformPoint(ray.GetPoint(dist));
                uv = new Vector2(local.x + 0.5f, local.y + 0.5f);
                hit = uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
            }

            laser.gameObject.SetActive(true);
            laser.SetPosition(0, origin);
            laser.SetPosition(1, hit ? ray.GetPoint(dist) : origin + dir * 1.5f);
            dot.gameObject.SetActive(hit);
            if (hit)
            {
                dot.position = ray.GetPoint(dist) - panel.forward * 0.002f;
                dot.rotation = panel.rotation;
            }

            bool click = VRInput.Action(laserLeft ? "block" : "attack");
            // Right-click (equip/use items in the inventory): right trackpad press or right A.
            // Not the grip: Index "grab" fires from just holding the controller, and a right-click also
            // toggles Valheim's build menu (its BuildMenu control is bound to the right mouse button).
            bool rightClick = VRInput.Action("secondary_attack") || VRInput.Action("jump");
            // Buttons still held from before the menu opened (e.g. the press that opened it) don't count until released.
            if (!uiEntered) { uiEntered = true; holdLeft = click; holdRight = rightClick; }
            if (holdLeft) { if (click) click = false; else holdLeft = false; }
            if (holdRight) { if (rightClick) rightClick = false; else holdRight = false; }
            // Our keyboard is in front of the panel: it gets the laser first, and the game's mouse stays still.
            if (VRKeyPanel.Visible && !mouseLeftDown && !mouseRightDown && VRKeyPanel.Point(origin, dir, click && !wasClicking, laserLeft, out var keyPoint, out var keyRot))
            {
                if (click) holdLeft = true;   // one key per press; dragging off the keyboard doesn't click what's behind it
                laser.SetPosition(1, keyPoint);
                dot.gameObject.SetActive(true);
                dot.position = keyPoint - keyRot * Vector3.forward * 0.002f;
                dot.rotation = keyRot;
                wasClicking = wasPressed = false;
                smoothValid = false;
                return;
            }
            if (click && !wasClicking && hit)
            {
                VRInput.Haptic(laserLeft, 0.02f, 200f, 0.4f);
                bool buildMenu = Hud.IsPieceSelectionVisible();
                if (loggedClicks < 5 || (buildMenu && loggedBuildClicks < 15))
                {
                    if (buildMenu) loggedBuildClicks++; else loggedClicks++;
                    LogUiHit(new Vector2(uv.x * Screen.width, uv.y * Screen.height));
                }
            }
            wasClicking = click;

            if (vmouse == null) return;
            if (hit)
            {
                // Stabilised pointer: smooth out hand tremor, and pin the position while the trigger is pressed.
                // Pulling the trigger jerks the controller; without this the press turned into a tiny drag
                // (e.g. on the build menu's scrolling piece list) and Unity cancelled the click.
                var raw = new Vector2(uv.x * Screen.width, uv.y * Screen.height);
                smoothPos = smoothValid ? Vector2.Lerp(smoothPos, raw, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 30f)) : raw;
                smoothValid = true;
                // ...except on sliders/scrollbars: there the drag IS the point (the pin made small drags do nothing).
                if (click && !pinned && !wasPressed && !OverDraggable(smoothPos)) { pinned = true; pinPos = smoothPos; }
                if (pinned && (!click || Vector2.Distance(raw, pinPos) > Screen.width * 0.03f)) pinned = false;   // a real drag (slider, scroll) unpins
                lastPointerPos = pinned ? pinPos : smoothPos;
            }
            else smoothValid = false;
            wasPressed = click;
            var es = EventSystem.current;
            if (es != null && es.pixelDragThreshold < 30) es.pixelDragThreshold = 30;
            // Don't start a click off-panel, but always deliver releases so nothing stays stuck down.
            bool left = click && (hit || mouseLeftDown), right = rightClick && (hit || mouseRightDown);
            float scroll = hit && Mathf.Abs(VRInput.Turn.y) > 0.2f ? VRInput.Turn.y * Plugin.UiScrollSpeed.Value : 0f;
            bool leftDownEdge = left && !mouseLeftDown;
            bool leftUpEdge = !left && mouseLeftDown;
            Vector2 deliveryPos = lastPointerPos;
            SendMouse(left, right, scroll);
            if (leftDownEdge) LogPointerDelivery(deliveryPos, "PointerDown queued");
            if (leftUpEdge) LogPointerDelivery(deliveryPos, "PointerUp/Click queued");

            if (!loggedModule && EventSystem.current != null && EventSystem.current.currentInputModule != null)
            {
                loggedModule = true;
                Plugin.Log.LogInfo("UI input module: " + EventSystem.current.currentInputModule.GetType().FullName);
            }
        }

        bool OverDraggable(Vector2 pos)
        {
            var es = EventSystem.current;
            if (es == null) return false;
            uiHits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = pos }, uiHits);
            if (uiHits.Count == 0 || uiHits[0].gameObject == null) return false;
            var go = uiHits[0].gameObject;
            return go.GetComponentInParent<UnityEngine.UI.Slider>() != null || go.GetComponentInParent<UnityEngine.UI.Scrollbar>() != null;
        }

        Vector2 lastPointerPos, smoothPos, pinPos;
        bool smoothValid, pinned, wasPressed;
        int loggedBuildClicks;
        bool mouseLeftDown, mouseRightDown;

        void SendMouse(bool left, bool right, float scroll)
        {
            var state = new MouseState { position = lastPointerPos, delta = Vector2.zero, scroll = new Vector2(0f, scroll) }
                .WithButton(MouseButton.Left, left)
                .WithButton(MouseButton.Right, right);
            InputSystem.QueueStateEvent(vmouse, state);
            if (Mouse.current != vmouse) vmouse.MakeCurrent();
            mouseLeftDown = left; mouseRightDown = right;
        }

        int loggedClicks;
        int loggedDeliveryClicks;
        readonly List<RaycastResult> uiHits = new List<RaycastResult>();

        // Diagnostic only: explicitly probe Unity's event-handler chain for the object under the VR pointer.
        // We do NOT execute the handlers here; this reports whether PointerDown/PointerClick receivers exist.
        void LogPointerDelivery(Vector2 pos, string phase)
        {
            if (loggedDeliveryClicks >= 20) return;
            var es = EventSystem.current;
            if (es == null)
            {
                Plugin.Log.LogInfo("UI delivery " + phase + " at " + pos + ": no EventSystem");
                return;
            }

            uiHits.Clear();
            var ped = new PointerEventData(es) { position = pos };
            es.RaycastAll(ped, uiHits);
            if (uiHits.Count == 0)
            {
                Plugin.Log.LogInfo("UI delivery " + phase + " at " + pos + ": no raycast target");
                return;
            }

            var hit = uiHits[0].gameObject;
            var downHandler = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hit);
            var clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
            var selectable = hit.GetComponentInParent<UnityEngine.UI.Selectable>();
            string module = es.currentInputModule != null ? es.currentInputModule.GetType().FullName : "null";
            string mouse = Mouse.current != null ? Mouse.current.name : "null";
            string leftState = vmouse != null ? vmouse.leftButton.ReadValue().ToString("F1") : "no-vmouse";

            Plugin.Log.LogInfo(
                "UI delivery " + phase + " at " + pos +
                ": hit='" + hit.name + "'" +
                ", down-handler=" + (downHandler != null ? downHandler.name : "NONE") +
                ", click-handler=" + (clickHandler != null ? clickHandler.name : "NONE") +
                ", selectable=" + (selectable != null ? selectable.name + " (interactable=" + selectable.IsInteractable() + ")" : "NONE") +
                ", module=" + module +
                ", Mouse.current=" + mouse +
                ", virtual-left=" + leftState);
            loggedDeliveryClicks++;
        }

        // Diagnostics for the first few clicks: what's under the laser according to Unity's EventSystem.
        void LogUiHit(Vector2 pos)
        {
            var es = EventSystem.current;
            if (es == null) { Plugin.Log.LogInfo("Laser click at " + pos + ": no EventSystem"); return; }
            uiHits.Clear();
            es.RaycastAll(new PointerEventData(es) { position = pos }, uiHits);
            Plugin.Log.LogInfo("Laser click at " + pos + " (screen " + Screen.width + "x" + Screen.height + "): " +
                (uiHits.Count > 0 ? "hits '" + uiHits[0].gameObject.name + "'" : "nothing under pointer") +
                ", Mouse.current=" + (Mouse.current != null ? Mouse.current.name : "null"));
        }

        bool uiEntered, holdLeft, holdRight;

        void HideLaser()
        {
            uiEntered = false;
            if (vmouse != null && (mouseLeftDown || mouseRightDown)) SendMouse(false, false, 0f);
            if (laser != null) laser.gameObject.SetActive(false);
            if (dot != null) dot.gameObject.SetActive(false);
            wasClicking = false;
        }
    }
}
