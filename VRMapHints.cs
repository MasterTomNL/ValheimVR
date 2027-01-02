using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ValheimVR
{
    /// <summary>
    /// The bar at the bottom of the large map: Valheim's own rows (keyboard, gamepad, gamepad mouse) name buttons that
    /// don't exist on VR controllers. They are made transparent (the game keeps switching them on and off) and one row
    /// with the controller buttons is shown in their place.
    /// </summary>
    [HarmonyPatch(typeof(Minimap), "SetMapMode")]
    static class VRMapHints
    {
        const string RowName = "ValheimVR_hints";
        static bool warned;

        static void Postfix(Minimap __instance)
        {
            if (__instance.m_mode != Minimap.MapMode.Large || VRManager.Instance == null || !VRManager.Instance.Active) return;
            var bar = __instance.m_largeRoot != null ? __instance.m_largeRoot.transform.Find("KeyHints") : null;
            if (bar == null)
            {
                if (!warned) Plugin.Log.LogWarning("Map button hints: 'KeyHints' not found, left as they are.");
                warned = true;
                return;
            }
            var row = bar.Find(RowName);
            if (row == null) row = Create(bar);
            if (row != null) row.gameObject.SetActive(PlatformPrefs.GetInt("KeyHints", 1) == 1);   // the game's "Key hints" setting
        }

        static Transform Create(Transform bar)
        {
            var sample = bar.GetComponentInChildren<TextMeshProUGUI>(true);
            if (sample == null) return null;
            foreach (Transform c in bar)
            {
                var group = c.GetComponent<CanvasGroup>() ?? c.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0f;
                group.blocksRaycasts = false;
            }

            var go = new GameObject(RowName, typeof(RectTransform));
            go.layer = bar.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(bar, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            go.AddComponent<LayoutElement>().ignoreLayout = true;

            var text = go.AddComponent<TextMeshProUGUI>();
            text.font = sample.font;
            text.fontSharedMaterial = sample.fontSharedMaterial;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true;
            text.fontSizeMin = 10f; text.fontSizeMax = 20f;
            text.raycastTarget = false;
            text.text = Localization.instance.Localize(
                Hint("Trigger x2", "$hud_addpin") + Hint("Trigger", "$hud_crossoffpin") + Hint("Right A", "$hud_removepin") + Hint("Left A", "$hud_ping") +
                Hint("Right stick", "$hud_zoom") + Hint("Left stick", "Move") + Hint("B / Left trackpad", "Close")).Trim();
            return rt;
        }

        static string Hint(string button, string what) { return "<color=orange>" + button + "</color> " + what + "     "; }
    }
}
