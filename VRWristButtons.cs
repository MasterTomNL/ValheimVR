using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ValheimVR
{
    /// <summary>
    /// Touch buttons on top of the right forearm, like a watch strap: elder power (nearest the hand), then the
    /// next food to eat, then a potion/mead. Bring your left index finger (shown as a fingertip near the
    /// buttons) onto one to press it. The targeted button grows a little so you know which one you'll hit.
    /// </summary>
    internal static class VRWristButtons
    {
        class Button
        {
            public string name;
            public Transform t;
            public System.Func<bool> enabled;
            public System.Action press;
        }
        static readonly List<Button> buttons = new List<Button>();
        static Transform root;
        static bool armed = true;
        static Button pressed;             // the last button pressed
        const float SlotScale = 0.0004f;   // 100 px canvas -> 4 cm

        // Quick-use slots (our own small UI: icon + count)
        static Image foodIcon, potionIcon;
        static TextMeshProUGUI foodCount, potionCount;
        static Transform foodT, potionT;
        static ItemDrop.ItemData foodItem, potionItem;
        static float refresh;

        // Touch reticle on the left hand

        public const float Spacing = 0.05f;   // along the forearm

        /// <summary>Called by VRHudLayout with the top-of-right-wrist anchor (local +y = towards the hand).</summary>
        public static void Update(Player p, Hud hud, VRManager vr, Transform wristTop, RectTransform powerUi)
        {
            if (root != wristTop) Build(wristTop, hud);

            if (Plugin.WristQuickUse.Value) RefreshItems(p);
            foodT.gameObject.SetActive(Plugin.WristQuickUse.Value && foodItem != null);
            potionT.gameObject.SetActive(Plugin.WristQuickUse.Value && potionItem != null);

            buttons[0].t = powerUi != null ? powerUi.parent : null;   // the game's power UI, moved onto its own canvas
            buttons[0].enabled = () => Plugin.WristPowerButton.Value && powerUi != null && powerUi.gameObject.activeInHierarchy;

            UpdateEaten(p);
            buttons[1].t = VRWristMap.TouchTarget;
            Touch(vr);
        }

        /// <summary>Distance from a point to a button: its centre, or for the map the nearest spot on a disc inside its edge.</summary>
        static float TouchDistance(Button b, Vector3 point)
        {
            Vector3 d = point - b.t.position;
            if (b.name != "map") return d.magnitude;
            float depth = Vector3.Dot(d, b.t.forward);
            float beside = (d - b.t.forward * depth).magnitude - Mathf.Max(0f, VRWristMap.Radius - 0.025f);
            return new Vector2(Mathf.Max(0f, beside), depth).magnitude;
        }

        class Eaten { public Transform t; public Image icon; public TextMeshProUGUI time; }
        static readonly List<Eaten> eaten = new List<Eaten>();

        /// <summary>Foods you have eaten: icon (flashing once you can eat it again) + time left as m:ss.</summary>
        static void UpdateEaten(Player p)
        {
            var foods = Plugin.WristFood.Value && p != null ? p.GetFoods() : null;
            for (int k = 0; k < eaten.Count; k++)
            {
                var e = eaten[k];
                bool on = foods != null && k < foods.Count && foods[k].m_item != null;
                if (e.t.gameObject.activeSelf != on) e.t.gameObject.SetActive(on);
                if (!on) continue;
                var f = foods[k];
                e.icon.sprite = f.m_item.GetIcon();
                e.icon.color = f.CanEatAgain() && Mathf.Sin(Time.time * 10f) > 0f ? new Color(1f, 0.55f, 0.55f) : Color.white;
                int secs = Mathf.Max(0, Mathf.CeilToInt(f.m_time));
                e.time.text = (secs / 60) + ":" + (secs % 60).ToString("00");
            }
        }

        static void Build(Transform wristTop, Hud hud)
        {
            root = wristTop;
            buttons.Clear();
            buttons.Add(new Button { name = "power", press = () => VRInput.PowerPressFrame = Time.frameCount + 1 });
            buttons.Add(new Button { name = "map", enabled = () => true, press = VRWristMap.ToggleZoom });
            // Watch layout: a row along the arm (local +x, away from the hand). Old layout: down the forearm (-y).
            Vector3 step = Plugin.WristHudWatch.Value ? new Vector3(0.058f, 0f, 0f) : new Vector3(0f, -Spacing, 0f);
            foodT = MakeSlot(wristTop, "VRQuickFood", step, hud, out foodIcon, out foodCount);
            potionT = MakeSlot(wristTop, "VRQuickPotion", 2f * step - (Plugin.WristHudWatch.Value ? new Vector3(0.008f, 0f, 0f) : Vector3.zero), hud, out potionIcon, out potionCount);
            // Eaten foods (up to 3): a row of smaller icons with their time left, under the food/potion buttons.
            eaten.Clear();
            for (int k = 0; k < 3; k++)
            {
                Vector3 pos = Plugin.WristHudWatch.Value ? new Vector3(0.083f + (k - 1) * 0.032f, -0.045f, 0f)
                                                         : new Vector3(0.045f, -Spacing * (k + 1), 0f);
                Image ic; TextMeshProUGUI tx;
                var t = MakeSlot(wristTop, "VREatenFood" + k, pos, hud, out ic, out tx);
                t.localScale = Vector3.one * (SlotScale * 0.75f);
                tx.alignment = TextAlignmentOptions.Bottom;
                tx.fontSize = 28f;
                eaten.Add(new Eaten { t = t, icon = ic, time = tx });
            }
            buttons.Add(new Button { name = "food", t = foodT, enabled = () => foodItem != null, press = () => Use(foodItem, true) });
            buttons.Add(new Button { name = "potion", t = potionT, enabled = () => potionItem != null, press = () => Use(potionItem, false) });
        }

        static Transform MakeSlot(Transform parent, string name, Vector3 localPos, Hud hud, out Image icon, out TextMeshProUGUI count)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 0;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 10;
            var crt = (RectTransform)go.transform;
            crt.sizeDelta = new Vector2(100f, 100f);
            crt.localScale = Vector3.one * SlotScale;

            var bg = new GameObject("Bg", typeof(RectTransform)).AddComponent<Image>();
            bg.transform.SetParent(go.transform, false);
            bg.rectTransform.sizeDelta = new Vector2(100f, 100f);
            bg.color = new Color(0f, 0f, 0f, 0.55f);

            icon = new GameObject("Icon", typeof(RectTransform)).AddComponent<Image>();
            icon.transform.SetParent(go.transform, false);
            icon.rectTransform.sizeDelta = new Vector2(84f, 84f);
            icon.preserveAspect = true;

            count = new GameObject("Count", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            count.transform.SetParent(go.transform, false);
            count.rectTransform.sizeDelta = new Vector2(96f, 96f);
            VRWristHud.UseGameFont(count, hud);
            count.fontSize = 30f;
            count.alignment = TextAlignmentOptions.BottomRight;
            count.color = Color.white;
            return go.transform;
        }

        /// <summary>Pick the next food you can eat and the first potion/mead in your inventory (twice a second).</summary>
        static void RefreshItems(Player p)
        {
            refresh -= Time.unscaledDeltaTime;
            if (refresh > 0f) return;
            refresh = 0.5f;
            ItemDrop.ItemData food = null, anyFood = null, potion = null;
            var inv = p.GetInventory();
            if (inv != null)
                foreach (var it in inv.GetAllItemsInGridOrder())
                {
                    if (it == null || it.m_shared.m_itemType != ItemDrop.ItemData.ItemType.Consumable) continue;
                    var s = it.m_shared;
                    bool isFood = s.m_food > 0f || s.m_foodStamina > 0f || s.m_foodEitr > 0f;
                    if (isFood)
                    {
                        if (anyFood == null) anyFood = it;
                        if (food == null && p.CanEat(it, false)) food = it;
                    }
                    else if (potion == null && s.m_consumeStatusEffect != null) potion = it;
                }
            foodItem = food ?? anyFood;   // nothing edible right now: still show your food (pressing explains why)
            potionItem = potion;
            SetSlot(foodIcon, foodCount, foodItem, food != null);
            SetSlot(potionIcon, potionCount, potionItem, true);
        }

        static void SetSlot(Image icon, TextMeshProUGUI count, ItemDrop.ItemData item, bool usable)
        {
            if (item == null) return;
            icon.sprite = item.GetIcon();
            icon.color = usable ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            count.text = item.m_stack > 1 ? item.m_stack.ToString() : "";
        }

        static void Use(ItemDrop.ItemData item, bool food)
        {
            var p = Player.m_localPlayer;
            if (p == null || item == null) return;
            if (food && !p.CanEat(item, true)) return;   // shows the game's "not hungry for this" message
            p.UseItem(p.GetInventory(), item, true);
            refresh = 0f;
        }

        static void Touch(VRManager vr)
        {
            var tip = vr.LeftHand;
            bool handOk = tip.gameObject.activeInHierarchy && vr.RightHand.gameObject.activeInHierarchy;
            Button best = null; float bestD = 0.035f;
            foreach (var b in buttons)
            {
                if (b.t == null || !b.t.gameObject.activeInHierarchy || b.enabled == null || !b.enabled()) continue;   // hidden watch: not pressable
                float d = TouchDistance(b, tip.position);
                if (d < bestD) { bestD = d; best = b; }
            }
            if (!handOk) best = null;

            // Highlight the targeted button (re-applied every frame: the power button's size is reset by the HUD layout).
            foreach (var b in buttons)
            {
                if (b.t == null || b.name == "map") continue;   // the map keeps its size (its rim is separate)
                if (b.name == "power") { if (b == best) b.t.localScale *= 1.2f; }
                else b.t.localScale = Vector3.one * (SlotScale * (b == best ? 1.2f : 1f));
            }

            // Your hand can pass over the map on its way to the other buttons: that must not block them.
            if (!armed && best != null && best != pressed && pressed != null && pressed.name == "map") armed = true;
            if (best != null && armed && bestD < 0.022f)
            {
                armed = false;
                pressed = best;
                best.press();
                VRInput.Haptic(true, 0.04f, 160f, 0.6f);
                VRInput.Haptic(false, 0.04f, 160f, 0.6f);
            }
            else if (best == null) armed = true;

            // Fingertip: visible while your left hand is near the buttons.
            float near = root != null && root.gameObject.activeInHierarchy && handOk ? Vector3.Distance(tip.position, root.position) : 99f;
            ShowReticle(tip, near < 0.2f, best != null);
        }

        /// <summary>
        /// Reticle on the left hand shown while it's near the right-arm buttons: a red ring with a centre dot
        /// (like a shooting target), always facing your head, brighter and slightly larger while it's on a button.
        /// </summary>
        static void ShowReticle(Transform tip, bool show, bool targeting)
        {
            if (reticle == null)
            {
                if (!show) return;
                var go = new GameObject("VRTouchReticle");
                reticle = go.transform;
                reticle.SetParent(tip, false);
                var sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null || !sh.isSupported) sh = Shader.Find("UI/Default");
                reticleMat = new Material(sh);
                reticleMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                reticleMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                reticleMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                reticleMat.SetInt("_ZWrite", 0);
                reticleMat.renderQueue = 3000;

                var ringGo = new GameObject("Ring");
                ringGo.transform.SetParent(reticle, false);
                var mf = ringGo.AddComponent<MeshFilter>();
                mf.sharedMesh = RingMesh(ReticleRadius, ReticleRadius - ReticleWidth, 28);
                var mr = ringGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = reticleMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;

                var dotGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(dotGo.GetComponent<Collider>());
                dotGo.name = "Dot";
                dotGo.transform.SetParent(reticle, false);
                dotGo.transform.localScale = new Vector3(ReticleDot * 2f, ReticleDot * 2f, 1f);
                var dr = dotGo.GetComponent<MeshRenderer>();
                dr.sharedMaterial = reticleMat;
                dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dr.receiveShadows = false;
            }
            if (reticle.gameObject.activeSelf != show) reticle.gameObject.SetActive(show);
            if (!show) return;
            // Always readable: face the reticle towards your head, whatever the hand's orientation.
            var vr = VRManager.Instance;
            if (vr != null && vr.Head != null)
                reticle.rotation = Quaternion.LookRotation(reticle.position - vr.Head.position, Vector3.up);
            reticle.localScale = Vector3.one * (targeting ? 1.35f : 1f);
            reticleMat.color = targeting ? new Color(1f, 0.16f, 0.12f, 0.95f) : new Color(1f, 0.16f, 0.12f, 0.6f);
        }

        const float ReticleRadius = 0.017f, ReticleWidth = 0.0045f, ReticleDot = 0.003f;

        /// <summary>Flat ring in the XY plane (the reticle's local Z faces the viewer).</summary>
        static Mesh RingMesh(float rOuter, float rInner, int seg)
        {
            var mesh = new Mesh();
            int n = seg + 1;
            var verts = new Vector3[n * 2];
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.PI * 2f * i / seg;
                verts[i] = new Vector3(Mathf.Cos(a) * rOuter, Mathf.Sin(a) * rOuter, 0f);
                verts[n + i] = new Vector3(Mathf.Cos(a) * rInner, Mathf.Sin(a) * rInner, 0f);
            }
            var tris = new int[seg * 6];
            for (int i = 0; i < seg; i++)
            {
                int o = i * 6, v = i;
                tris[o] = v; tris[o + 1] = n + v; tris[o + 2] = v + 1;
                tris[o + 3] = v + 1; tris[o + 4] = n + v; tris[o + 5] = n + v + 1;
            }
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            return mesh;
        }

        static Transform reticle;
        static Material reticleMat;

        public static void Hide()
        {
            if (reticle != null) reticle.gameObject.SetActive(false);
        }
    }
}
