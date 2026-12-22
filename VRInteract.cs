using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// Interaction laser: chests, workbenches, beds, furnaces, doors, items on the ground, NPCs... are picked
    /// with your right hand instead of your gaze. Player.FindHoverObject raycasts from the game camera, so the
    /// patch in Patches.cs points the game camera along your hand just for that call. When the hand points at
    /// something you can use, a beam appears and the game's hover text ("[E] Open") floats next to the target.
    /// Press right B (Use) to interact, as before.
    /// </summary>
    internal static class VRInteract
    {
        public static bool UseHandRay(Player p)
        {
            var vr = VRManager.Instance;
            return Plugin.InteractLaser.Value && vr != null && vr.Active && ReferenceEquals(p, Player.m_localPlayer) &&
                   (!VRBuild.Active || Plugin.InteractWhileBuilding.Value) && !VRBow.Drawing && vr.RightHand != null && vr.RightHand.gameObject.activeInHierarchy &&
                   VRUI.Instance != null && !VRUI.Instance.UiMode;
        }

        /// <summary>Tamed creature under the hand that can take a saddle you carry (null otherwise).</summary>
        public static Tameable SaddleTarget { get; private set; }
        static readonly HarmonyLib.AccessTools.FieldRef<Tameable, Sadle> SaddleRef = HarmonyLib.AccessTools.FieldRefAccess<Tameable, Sadle>("m_saddle");
        delegate bool HaveSaddleFn(Tameable t);
        static readonly HaveSaddleFn HaveSaddle = HarmonyLib.AccessTools.MethodDelegate<HaveSaddleFn>(HarmonyLib.AccessTools.Method(typeof(Tameable), "HaveSaddle"));

        /// <summary>
        /// Right trackpad click while pointing at a tamed, unsaddled creature (lox, ...) puts the first matching saddle
        /// from your inventory on it, through Valheim's own use-item path (Humanoid.TryUseItemOnInteractable ->
        /// Tameable.UseItem: checks it's the right saddle, attaches it, removes it from the inventory, shows the message).
        /// </summary>
        static void UpdateSaddle(Player p, GameObject hover)
        {
            SaddleTarget = null;
            var t = hover != null ? hover.GetComponentInParent<Tameable>() : null;
            if (t == null || t.m_saddleItem == null || !t.IsTamed()) return;
            bool has;
            try { has = HaveSaddle(t); } catch { has = SaddleRef(t) != null && SaddleRef(t).gameObject.activeInHierarchy; }
            if (has) return;
            ItemDrop.ItemData saddle = null;
            string want = t.m_saddleItem.m_itemData.m_shared.m_name;
            foreach (var it in p.GetInventory().GetAllItems()) if (it.m_shared.m_name == want) { saddle = it; break; }
            if (saddle == null) return;
            SaddleTarget = t;
            if (VRInput.ActionDown("secondary_attack"))
            {
                VRInput.ConsumeUntilReleased("secondary_attack");   // don't also secondary-attack once the saddle is on
                p.TryUseItemOnInteractable(saddle, hover, false);
                VRInput.Haptic(false, 0.05f, 120f, 0.6f);
                Plugin.Log.LogDebug("Saddle: used " + saddle.m_shared.m_name + " on " + t.name + ".");
            }
        }

        static LineRenderer beam;
        static Canvas textCanvas;
        static RectTransform movedText;
        static Hud textOwner;

        public static void Update(Player p, VRManager vr, bool uiMode)
        {
            CleanupText();
            bool active = p != null && UseHandRay(p);
            GameObject hover = active ? p.GetHoverObject() : null;
            bool interactable = hover != null && (hover.GetComponentInParent<Interactable>() != null || hover.GetComponentInParent<Hoverable>() != null);
            if (active) UpdateSaddle(p, hover); else SaddleTarget = null;

            Vector3 origin = active ? vr.RightHand.position : Vector3.zero;
            Vector3 end = origin;
            if (interactable)
            {
                RaycastHit hit;
                end = Physics.Raycast(origin, vr.RightHand.forward, out hit, 10f, ~0, QueryTriggerInteraction.Ignore)
                    ? hit.point : hover.transform.position;
            }
            ShowBeam(interactable, origin, end);
            PlaceHoverText(interactable, vr, end);
        }

        static void ShowBeam(bool on, Vector3 a, Vector3 b)
        {
            if (beam == null)
            {
                if (!on) return;
                var go = new GameObject("VRInteractBeam");
                Object.DontDestroyOnLoad(go);
                beam = go.AddComponent<LineRenderer>();
                beam.useWorldSpace = true;
                beam.positionCount = 2;
                beam.startWidth = 0.004f; beam.endWidth = 0.002f;
                beam.shadowCastingMode = ShadowCastingMode.Off;
                beam.receiveShadows = false;
                beam.material = new Material(Shader.Find("UI/Default"));
                beam.startColor = new Color(0.7f, 1f, 0.8f, 0.8f);
                beam.endColor = new Color(0.7f, 1f, 0.8f, 0.25f);
            }
            if (beam.gameObject.activeSelf != on) beam.gameObject.SetActive(on);
            if (!on) return;
            beam.SetPosition(0, a);
            beam.SetPosition(1, b);
        }

        /// <summary>Float the game's own hover text ("Chest [E] Open") next to what the hand points at.</summary>
        static void PlaceHoverText(bool on, VRManager vr, Vector3 at)
        {
            if (!Plugin.InteractLaser.Value) return;
            var hud = Hud.instance;
            if (hud == null || hud.m_hoverName == null) return;
            if (textCanvas == null)
            {
                var go = new GameObject("VRHoverText", typeof(RectTransform));
                Object.DontDestroyOnLoad(go);
                textCanvas = go.AddComponent<Canvas>();
                textCanvas.renderMode = RenderMode.WorldSpace;
                textCanvas.sortingOrder = 20;
            }
            if (movedText != hud.m_hoverName.rectTransform)
            {
                movedText = hud.m_hoverName.rectTransform;
                textOwner = hud;
                movedText.SetParent(textCanvas.transform, false);
                movedText.gameObject.layer = 0;
                movedText.anchorMin = movedText.anchorMax = movedText.pivot = new Vector2(0.5f, 0f);
                movedText.anchoredPosition = Vector2.zero;
                movedText.localRotation = Quaternion.identity;
                movedText.localScale = Vector3.one;
                hud.m_hoverName.alignment = TMPro.TextAlignmentOptions.Bottom;
                Plugin.Log.LogDebug("Hover text now floats next to what you point at.");
            }
            textCanvas.gameObject.SetActive(on);
            if (!on) return;

            // Just above the target, facing you, constant apparent size.
            Vector3 toEye = vr.Head.position - at;
            float dist = Mathf.Max(0.3f, toEye.magnitude);
            Vector3 pos = at + toEye.normalized * Mathf.Min(0.15f, dist * 0.3f) + Vector3.up * (0.04f * dist);
            var t = textCanvas.transform;
            t.position = pos;
            t.rotation = Quaternion.LookRotation(pos - vr.Head.position, Vector3.up);
            var rt = (RectTransform)t;
            rt.sizeDelta = new Vector2(Mathf.Max(400f, movedText.rect.width), Mathf.Max(100f, movedText.rect.height));
            float s = dist * 0.0009f;
            t.localScale = new Vector3(s, s, s);
        }

        // After logging out the Hud is destroyed; our canvas still holds its old text object.
        static void CleanupText()
        {
            if (movedText != null && (textOwner == null || Hud.instance != textOwner))
            {
                Object.Destroy(movedText.gameObject);
                movedText = null; textOwner = null;
            }
        }

        public static void Hide()
        {
            SaddleTarget = null;
            if (beam != null) beam.gameObject.SetActive(false);
            if (textCanvas != null) textCanvas.gameObject.SetActive(false);
        }
    }
}
