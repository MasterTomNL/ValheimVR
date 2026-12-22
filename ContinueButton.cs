using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ValheimVR
{
    /// <summary>
    /// Adds CONTINUE to Valheim's main menu without maintaining a separate ValheimVR "last played" config.
    /// The button uses Valheim's own persisted/current character and world selections and invokes the same
    /// OnCharacterStart -> OnWorldStart flow as the normal menus.
    ///
    /// This deliberately does not parse .fch/.fwl/.db/chunk files and does not choose backup/.old saves.
    /// </summary>
    [HarmonyPatch(typeof(FejdStartup), "Start")]
    internal static class ContinueButton
    {
        static readonly MethodInfo OnCharacterStart = AccessTools.Method(typeof(FejdStartup), "OnCharacterStart");
        static readonly MethodInfo OnWorldStart = AccessTools.Method(typeof(FejdStartup), "OnWorldStart");
        static Button continueButton;

        static void Postfix(FejdStartup __instance)
        {
            try
            {
                if (__instance == null || continueButton != null) return;

                Button startGame = FindStartGameButton(__instance);
                if (startGame == null)
                {
                    Plugin.Log.LogWarning("Continue button: could not find the main-menu Start game button.");
                    return;
                }

                Transform parent = startGame.transform.parent;
                LogMenu(parent);

                GameObject clone = UnityEngine.Object.Instantiate(startGame.gameObject, parent);
                clone.name = "ValheimVR_Continue";
                int startIndex = startGame.transform.GetSiblingIndex();
                clone.transform.SetSiblingIndex(startIndex);   // clone goes first, Start game right after it

                // Valheim's menu labels are TextMeshPro. The clone is not in Localization's cache, so
                // FejdStartup.Update's ReLocalizeVisible leaves our text alone.
                foreach (var tmp in clone.GetComponentsInChildren<TMPro.TMP_Text>(true)) tmp.text = "Continue";
                foreach (var txt in clone.GetComponentsInChildren<Text>(true)) txt.text = "Continue";

                var cloneRt = clone.transform as RectTransform;
                var startRt = startGame.transform as RectTransform;
                bool laidOut = parent.GetComponent<LayoutGroup>() != null;
                if (!laidOut && cloneRt != null && startRt != null)
                {
                    // No layout group: put Continue where Start game was and push Start game and every
                    // button below it down one row.
                    float step = RowStep(parent, startRt);
                    float startY = startRt.anchoredPosition.y;
                    cloneRt.anchoredPosition = startRt.anchoredPosition;
                    for (int i = 0; i < parent.childCount; i++)
                    {
                        var c = parent.GetChild(i) as RectTransform;
                        if (c == null || c == cloneRt) continue;
                        if (c.anchoredPosition.y <= startY + 0.5f) c.anchoredPosition += Vector2.down * step;
                    }
                }
                else if (laidOut)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)parent);
                }

                continueButton = clone.GetComponent<Button>();
                continueButton.onClick = new Button.ButtonClickedEvent();
                continueButton.onClick.AddListener(() => __instance.StartCoroutine(ContinueRoutine(__instance, startGame)));
                continueButton.interactable = OnCharacterStart != null && OnWorldStart != null;
                AddToMenuButtons(__instance, continueButton, startGame);

                Plugin.Log.LogDebug("Continue button added to the main menu.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Continue button setup failed: " + ex);
            }
        }

        static IEnumerator ContinueRoutine(FejdStartup startup, Button startGame)
        {
            if (startup == null) yield break;
            continueButton.interactable = false;

            try
            {
                // Open the normal character screen so FejdStartup restores/validates its own current profile.
                startGame.onClick.Invoke();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Continue: failed opening character selection: " + ex);
                continueButton.interactable = true;
                yield break;
            }

            yield return null;
            yield return new WaitForSecondsRealtime(0.15f);

            var profiles = Traverse.Create(startup).Field("m_profiles").GetValue<System.Collections.IList>();
            int profileIndex = Traverse.Create(startup).Field("m_profileIndex").GetValue<int>();
            if (profiles == null || profileIndex < 0 || profileIndex >= profiles.Count)
            {
                Plugin.Log.LogInfo("Continue: no saved character selected; leaving the character screen open.");
                continueButton.interactable = true;
                yield break;
            }

            try
            {
                OnCharacterStart.Invoke(startup, null);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Continue: no valid current character; leaving the normal selector open. " +
                    RootMessage(ex));
                continueButton.interactable = true;
                yield break;
            }

            yield return null;
            yield return new WaitForSecondsRealtime(0.15f);

            if (Traverse.Create(startup).Field("m_world").GetValue() == null)
            {
                Plugin.Log.LogInfo("Continue: no world selected; leaving the world screen open.");
                continueButton.interactable = true;
                yield break;
            }

            try
            {
                OnWorldStart.Invoke(startup, null);
                Plugin.Log.LogInfo("Continue: started Valheim's current character/world selection.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Continue: no valid current world; leaving the normal world selector open. " +
                    RootMessage(ex));
                continueButton.interactable = true;
            }
        }

        /// <summary>The menu-list button wired to FejdStartup.OnStartGame; falls back to matching the label.</summary>
        static Button FindStartGameButton(FejdStartup startup)
        {
            var list = startup.m_menuList;
            Button[] buttons = list != null ? list.GetComponentsInChildren<Button>(true) : new Button[0];
            foreach (var b in buttons)
            {
                var ev = b.onClick;
                for (int i = 0; i < ev.GetPersistentEventCount(); i++)
                    if (ev.GetPersistentMethodName(i) == "OnStartGame") return b;
            }
            foreach (var b in buttons)
            {
                string label = Label(b);
                if (label != null && (label.Equals("Start game", StringComparison.OrdinalIgnoreCase) ||
                                      label.IndexOf("menu_start", StringComparison.OrdinalIgnoreCase) >= 0))
                    return b;
            }
            return null;
        }

        static string Label(Button b)
        {
            var tmp = b.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (tmp != null) return tmp.text != null ? tmp.text.Trim() : null;
            var txt = b.GetComponentInChildren<Text>(true);
            return txt != null && txt.text != null ? txt.text.Trim() : null;
        }

        /// <summary>Vertical distance between neighbouring menu buttons (falls back to the button height).</summary>
        static float RowStep(Transform parent, RectTransform start)
        {
            float best = float.MaxValue;
            for (int i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i) as RectTransform;
                if (c == null || c == start || c.GetComponent<Button>() == null || c.name == "ValheimVR_Continue") continue;
                float d = Mathf.Abs(c.anchoredPosition.y - start.anchoredPosition.y);
                if (d > 1f && d < best) best = d;
            }
            return best < float.MaxValue ? best : Mathf.Max(42f, start.rect.height + 8f);
        }

        /// <summary>Insert Continue before Start game in FejdStartup.m_menuButtons (keyboard/gamepad navigation).</summary>
        static void AddToMenuButtons(FejdStartup startup, Button cont, Button start)
        {
            try
            {
                var tr = Traverse.Create(startup).Field("m_menuButtons");
                var arr = tr.GetValue<Button[]>();
                if (arr == null) return;
                var list = new System.Collections.Generic.List<Button>(arr);
                int i = list.IndexOf(start);
                list.Insert(i >= 0 ? i : 0, cont);
                tr.SetValue(list.ToArray());
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Continue: could not add to menu navigation: " + ex.Message); }
        }

        /// <summary>One-time dump of the menu list so placement problems can be diagnosed from the log.</summary>
        static void LogMenu(Transform parent)
        {
            var sb = new System.Text.StringBuilder("Main menu list '" + parent.name + "' layout=" +
                (parent.GetComponent<LayoutGroup>() != null ? parent.GetComponent<LayoutGroup>().GetType().Name : "none") + ":");
            for (int i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i) as RectTransform;
                if (c == null) continue;
                var b = c.GetComponent<Button>();
                sb.Append("\n   ").Append(i).Append(' ').Append(c.name).Append(" active=").Append(c.gameObject.activeSelf)
                  .Append(" pos=").Append(c.anchoredPosition).Append(" size=").Append(c.rect.size)
                  .Append(b != null ? " label='" + Label(b) + "'" : "");
            }
            Plugin.Log.LogDebug(sb.ToString());
        }

        static string RootMessage(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex.Message;
        }
    }
}
