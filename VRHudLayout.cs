using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ValheimVR
{
    /// <summary>
    /// VR-friendly HUD: moves pieces of Valheim's flat HUD onto your arms and hides the rest of the clutter.
    ///  - Left wrist (under the health/stamina/eitr bars): food icons and the hotbar.
    ///  - Right wrist: the round minimap (VRWristMap).
    ///  - Hidden from the floating panel: health panel, stamina/eitr/adrenaline bars (shown on the wrist instead).
    /// The game's own UI objects are re-parented onto small world-space canvases, so they keep updating normally.
    /// </summary>
    internal static class VRHudLayout
    {
        class Moved
        {
            public RectTransform rt;
            public Object owner;        // when the owner (Hud/Minimap) is destroyed, our moved copy must go too
            public Canvas canvas;
            public float widthMeters;
        }
        static readonly Dictionary<string, Moved> moved = new Dictionary<string, Moved>();
        static readonly List<CanvasGroup> hiddenGroups = new List<CanvasGroup>();
        static Hud hiddenFor;
        static Transform rightRoot;

        public static void Update(Player p, VRManager vr)
        {
            Cleanup();
            var hud = Hud.instance;
            if (hud == null || p == null) return;

            if (Plugin.VRHud.Value)
            {
                var left = VRWristHud.Root;   // built by VRWristHud (inside of the left wrist)
                if (left != null)
                {
                    // Eaten foods are shown on the right-wrist watch (VRWristButtons); hide the flat food bar.
                    if (Plugin.WristFood.Value && hud.m_foodBarRoot != null) Hide(hud.m_foodBarRoot.gameObject);
                    var bar = FindHotbar(hud);
                    if (bar != null)
                    {
                        if (Plugin.WristHotbar.Value) Move("hotbar", (RectTransform)bar.transform, hud, left, new Vector3(0f, -0.065f - VRWristHud.ExtraHeight, 0f), 0.16f);
                        else Hide(bar.gameObject);   // hotbar off: not on the wrist, not on the panel
                    }
                    if (Plugin.WristStatusEffects.Value)
                    {
                        MoveStatusEffects(hud, left);
                        MaintainStatusEffects(left, vr);
                    }
                    else
                    {
                        // Restore the vanilla list to the flat HUD if the wrist version is off.
                        Moved se;
                        if (moved.TryGetValue("statuseffects", out se) && se.rt != null && hud != null)
                        {
                            se.rt.SetParent(hud.transform, false);
                            Plugin.Log.LogDebug("HUD: status effects returned to the flat HUD.");
                        }
                    }
                }
                if (!Plugin.WristMinimap.Value && Minimap.instance != null && Minimap.instance.m_smallRoot != null)
                    Hide(Minimap.instance.m_smallRoot);   // small minimap off entirely (the full map still opens with the map button)
                if (Plugin.WristMinimap.Value && Minimap.instance != null && Minimap.instance.m_smallRoot != null)
                {
                    // Watch layout: part of the right watch, left of the power button. Old layout: inside of the wrist.
                    bool watch = Plugin.WristHudWatch.Value;
                    if (watch) { if (rightTop == null) BuildRightTop(vr.RightHand); }
                    else if (rightRoot == null) BuildRightRoot(vr.RightHand);
                    var parent = watch ? rightTop : rightRoot;
                    var pos = watch ? Plugin.WristMinimapOffset.Value : Vector3.zero;
                    float size = Mathf.Clamp(Plugin.WristMinimapSize.Value, 0.03f, 0.3f);
                    Move("minimap", (RectTransform)Minimap.instance.m_smallRoot.transform, Minimap.instance, parent, pos, size * VRWristMap.FrameToMap);
                    Moved mm;
                    if (moved.TryGetValue("minimap", out mm)) VRWristMap.Update(Minimap.instance, mm.canvas.transform, parent, pos, size);
                }
                if (Plugin.ShipHudInView.Value && hud.m_shipHudRoot != null)
                {
                    var ship = Ship.GetLocalShip();
                    if (ship != null)
                    {
                        var mast = FindMast(ship.transform);
                        if (mast != null)
                        {
                            EnsureShipHudAnchor(ship, mast, vr.Head);
                            // 0.65 m is ~2.8x the old 0.23 m mast test size.
                            Move("shiphud", (RectTransform)hud.m_shipHudRoot.transform, hud, shipHudAnchor, ShipHudOffset, 0.65f);
                            ConfigureShipHud(hud.m_shipHudRoot.transform);
                            if (hud.m_shipControlsRoot != null && !hud.m_shipControlsRoot.transform.IsChildOf(hud.m_shipHudRoot.transform))
                            {
                                Move("shipcontrols", (RectTransform)hud.m_shipControlsRoot.transform, hud, shipHudAnchor, new Vector3(-0.12f, 0f, 0f), 0.30f);
                                Moved mc;
                                if (moved.TryGetValue("shipcontrols", out mc) && mc.canvas != null)
                                    mc.canvas.gameObject.SetActive(hud.m_shipHudRoot.activeSelf);
                            }
                            MaintainShipWidgetVisibility();
                        }
                    }
                    else if (shipHudAnchor != null)
                    {
                        // Do NOT destroy this anchor. VRHud_shiphud (and therefore Valheim's live m_shipHudRoot)
                        // is parented below it. Destroying the anchor destroys vanilla HUD objects that Hud.UpdateShipHud
                        // still references, producing NullReferenceExceptions. Valheim itself controls ShipHud visibility.
                        shipHudShip = null;
                        Moved mc;
                        if (moved.TryGetValue("shipcontrols", out mc) && mc.canvas != null) mc.canvas.gameObject.SetActive(false);
                        Moved sh;
                        if (moved.TryGetValue("shiphud", out sh) && sh.canvas != null) sh.canvas.gameObject.SetActive(false);
                    }
                }
                bool rightButtons = Plugin.WristPowerButton.Value || Plugin.WristQuickUse.Value;
                if (rightButtons && rightTop == null) BuildRightTop(vr.RightHand);
                if (rightTop != null)
                {
                    // Looking at the back of the right watch: hide it (and its buttons can't be pressed).
                    bool rightShow = vr.RightHand.gameObject.activeInHierarchy && VRWristHud.FacingHead(rightTop, vr, ref rightFacing);
                    if (rightTop.gameObject.activeSelf != rightShow) rightTop.gameObject.SetActive(rightShow);
                    if (Plugin.WristPowerButton.Value && hud.m_gpRoot != null) Move("power", hud.m_gpRoot, hud, rightTop, Vector3.zero, 0.07f);
                    if (rightButtons) VRWristButtons.Update(p, hud, vr, rightTop, Plugin.WristPowerButton.Value ? hud.m_gpRoot : null);
                }
                HideFlatBars(hud);
            }
            if (rightRoot != null)
            {
                rightRoot.gameObject.SetActive(vr.RightHand.gameObject.activeInHierarchy);
                FadeWhenNotLookedAt(rightRoot, vr);
            }
        }

        static int lastStatusChildCount = -1;
        static bool statusDiagnosed;
        static readonly List<TMPro.TextMeshProUGUI> statusTexts = new List<TMPro.TextMeshProUGUI>();

        /// <summary>
        /// Valheim spawns/removes status-effect entries at runtime; each entry = icon image + name/time texts.
        ///  - Force new entries onto layer 0 (entries spawned after the move keep the prefab's UI layer (5),
        ///    which the eye cameras do not render -> invisible icons).
        ///  - The texts (name/time) are only shown while you look at the wrist; the icons stay visible.
        ///  - The first time entries appear, dump their composition to the log for diagnosis.
        /// </summary>
        static void MaintainStatusEffects(Transform leftWrist, VRManager vr)
        {
            Moved m;
            if (!moved.TryGetValue("statuseffects", out m) || m.rt == null) { lastStatusChildCount = -1; return; }

            if (m.rt.childCount != lastStatusChildCount)
            {
                lastStatusChildCount = m.rt.childCount;
                SetLayer(m.rt, 0);
                statusTexts.Clear();
                m.rt.GetComponentsInChildren(true, statusTexts);
                if (!statusDiagnosed && m.rt.childCount > 0)
                {
                    statusDiagnosed = true;
                    DumpStatusEntries(m.rt);
                }
            }

            bool look = LookingAtLeftWrist(leftWrist, vr);
            for (int i = 0; i < statusTexts.Count; i++)
            {
                var t = statusTexts[i];
                if (t == null) continue;
                if (t.enabled != look) t.enabled = look;   // not SetActive: that's the per-effect TimeText on/off
            }
        }

        static bool LookingAtLeftWrist(Transform wrist, VRManager vr)
        {
            if (wrist == null || vr == null || vr.Head == null) return false;
            Vector3 toWrist = wrist.position - vr.Head.position;
            float dist = toWrist.magnitude;
            float angle = Vector3.Angle(vr.Head.forward, toWrist);
            // Hysteresis: easier to stay visible than to become visible (stops flicker at the threshold).
            bool current = statusTextsVisible;
            float maxDist = current ? 0.55f : 0.45f;
            float maxAngle = current ? 30f : 25f;
            // Must be raised towards your face AND gazed at. Twisting the wrist alone
            // (arm down, e.g. holding a shield) does not count.
            bool raised = dist < maxDist;
            bool gazed = angle < maxAngle;
            bool look = raised && gazed;
            if (look != current)
            {
                statusTextsVisible = look;
                // Brief debounce so a quick glance past the wrist doesn't blink the text.
                statusTextsChangeAt = Time.unscaledTime;
            }
            return statusTextsVisible && Time.unscaledTime - statusTextsChangeAt > (look ? 0.05f : 0.15f);
        }
        static bool statusTextsVisible;
        static float statusTextsChangeAt;

        static void DumpStatusEntries(RectTransform root)
        {
            int n = 0;
            foreach (Transform entry in root)
            {
                if (n++ >= 3) break;
                var sb = new System.Text.StringBuilder();
                sb.Append("[StatusEffects] entry '").Append(entry.name).Append("' layer=").Append(entry.gameObject.layer)
                  .Append(" active=").Append(entry.gameObject.activeSelf).Append('\n');
                foreach (var img in entry.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                    sb.Append("  Image '").Append(img.name).Append("' layer=").Append(img.gameObject.layer)
                      .Append(" active=").Append(img.gameObject.activeSelf).Append(" enabled=").Append(img.enabled)
                      .Append(" sprite=").Append(img.sprite != null ? img.sprite.name : "NULL")
                      .Append(" color=").Append(img.color).Append('\n');
                foreach (var txt in entry.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                    sb.Append("  Text '").Append(txt.name).Append("' layer=").Append(txt.gameObject.layer)
                      .Append(" active=").Append(txt.gameObject.activeSelf).Append(" enabled=").Append(txt.enabled)
                      .Append(" text='").Append(txt.text).Append("'\n");
                Plugin.Log.LogDebug(sb.ToString());
            }
            Plugin.Log.LogDebug("[StatusEffects] " + root.childCount + " entries on the wrist, layer forced to 0.");
        }

        static readonly List<TMPro.TextMeshProUGUI> statusTextScratch = new List<TMPro.TextMeshProUGUI>();

        /// <summary>
        /// Replace the game's flat status-effect list (bottom-left corner of the screen, unreadable in VR) with a
        /// version on the left wrist canvas: under the wrist bars/food/hotbar, facing up out of the forearm like
        /// the bars are. Icons keep updating normally (the game spawns/removes them in this root every frame).
        /// </summary>
        static void MoveStatusEffects(Hud hud, Transform leftWrist)
        {
            if (hud.m_statusEffectListRoot == null) return;
            var rt = (RectTransform)hud.m_statusEffectListRoot.transform;
            // Below the bars + food + hotbar. Positive local y runs towards the hand (deeper down the forearm).
            float y = -(Plugin.WristHotbar.Value ? 0.1f : 0.025f) - VRWristHud.ExtraHeight;   // right under the bars (eaten foods are on the right wrist)
            Move("statuseffects", rt, hud, leftWrist, new Vector3(0f, y, 0f), 0.14f);
            // The game lays these icons out for a corner-of-screen list; on the wrist they stack tightly.
            rt.anchoredPosition = Vector2.zero;
        }

        static readonly List<RectTransform> wrEntries = new List<RectTransform>();

        /// <summary>
        /// FULL REPLACEMENT of Hud.UpdateStatusEffects (Harmony prefix returning false: vanilla never runs).
        /// Even after the list was moved to the wrist, vanilla kept throwing NullReferenceException every
        /// frame: it positions the list via screen-space math that no longer resolves on a world-space
        /// canvas, and dies before finishing the icon layout - so no icons and frozen TimeTexts.
        /// This is a faithful port of the vanilla method (rebuild entries only when the effect count
        /// changes; update icon/name/time/cooldown in place every frame) with one change: entries stack
        /// vertically from the top centre of the wrist canvas instead of marching left off the screen.
        /// </summary>
        static bool ReplaceUpdateStatusEffects(Hud __instance, List<StatusEffect> statusEffects)
        {
            try
            {
                var root = __instance.m_statusEffectListRoot;
                var template = __instance.m_statusEffectTemplate;
                var live = wrEntries;   // Hud.m_statusEffects is private; we track our own clones (equivalent)
                if (root == null || template == null) return true;   // no template -> let vanilla try (menu)

                if (statusEffects == null) return false;
                statusEffects.RemoveAll(x => x.m_hidden);
                int visible = statusEffects.Count;

                // Rebuild only when the number of live entries no longer matches (same trick as vanilla).
                bool stale = false;
                foreach (var e in live) if (e == null || e.parent != root.transform) { stale = true; break; }
                int expectedChildren = live.Count + (template.transform.parent == root.transform ? 1 : 0);
                if (root.transform.childCount != expectedChildren) stale = true;   // leftover vanilla entries
                if (stale || live.Count != visible)
                {
                    foreach (var e in live) if (e != null) Object.Destroy(e.gameObject);
                    // Also remove entries vanilla spawned before we took over (otherwise the first effect shows twice).
                    foreach (Transform c in root.transform)
                        if (c != template.transform && !live.Contains((RectTransform)c)) Object.Destroy(c.gameObject);
                    live.Clear();   // live IS wrEntries - add each clone once or the count never matches
                    for (int i = 0; i < visible; i++)
                    {
                        var e = Object.Instantiate(template, root);
                        e.gameObject.SetActive(true);
                        var ert = (RectTransform)e.transform;
                        // Wrist layout: rows of up to WristStatusPerRow, each row centred, rows going down.
                        ert.anchorMin = ert.anchorMax = new Vector2(0.5f, 1f);
                        ert.pivot = new Vector2(0.5f, 1f);
                        int perRow = Mathf.Max(1, Plugin.WristStatusPerRow.Value);
                        int row = i / perRow, col = i % perRow;
                        int inRow = Mathf.Min(perRow, visible - row * perRow);
                        float step = __instance.m_statusEffectSpacing;
                        ert.anchoredPosition = new Vector2((col - (inRow - 1) * 0.5f) * step, -(row * step));
                        ert.localRotation = Quaternion.identity;
                        ert.localScale = Vector3.one;
                        // The template's images use Valheim's lit GUI shader (Custom/LitGui), which renders nothing
                        // on our world-space wrist canvas: use the default UI material instead.
                        foreach (var g in ert.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                            if (g.material != null && g.material.shader != null && g.material.shader.name == "Custom/LitGui")
                                g.material = null;
                        live.Add(ert);
                    }
                    Plugin.Log.LogDebug("[StatusEffects] rebuilt " + visible + " entries on the wrist.");
                }

                // Per-frame content update - identical to vanilla.
                for (int i = 0; i < visible && i < live.Count; i++)
                {
                    var rt = live[i];
                    if (rt == null) continue;
                    var se = statusEffects[i];

                    var iconTr = rt.Find("Icon");
                    var icon = iconTr != null ? iconTr.GetComponent<UnityEngine.UI.Image>()
                                              : rt.GetComponentInChildren<UnityEngine.UI.Image>(true);
                    if (icon != null)
                    {
                        if (se.m_icon != null) icon.sprite = se.m_icon;
                        if (se.m_flashIcon)
                            icon.color = Mathf.Sin(Time.time * 10f) > 0f ? new Color(1f, 0.55f, 0.55f) : Color.white;
                        else
                            icon.color = Color.white;
                    }
                    var cooldown = rt.Find("Cooldown");
                    if (cooldown != null) cooldown.gameObject.SetActive(se.m_cooldownIcon);
                    var nameTr = rt.Find("Name");
                    var nameText = nameTr != null ? nameTr.GetComponent<TMPro.TextMeshProUGUI>()
                                                  : rt.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
                    if (nameText != null) nameText.text = Localization.instance.Localize(se.m_name);

                    var timeTr = rt.Find("TimeText");
                    if (timeTr == null)
                    {
                        // Fall back: a TMP text that is not the name text.
                        foreach (var t in rt.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true))
                            if (t != nameText) { timeTr = t.transform; break; }
                    }
                    if (timeTr != null)
                    {
                        var tt = timeTr.GetComponent<TMPro.TextMeshProUGUI>();
                        if (tt != null)
                        {
                            string iconText = se.GetIconText();   // "" for effects with no timer (fire shelter, wet...)
                            if (!string.IsNullOrEmpty(iconText)) { tt.gameObject.SetActive(true); tt.text = iconText; }
                            else tt.gameObject.SetActive(false);
                        }
                    }
                    if (se.m_isNew)
                    {
                        se.m_isNew = false;
                        var anim = rt.GetComponentInChildren<Animator>(true);
                        if (anim != null) anim.SetTrigger("flash");
                    }
                }

                // Track icon/name texts for the look-only text visibility (icons always visible).
                statusTexts.Clear();
                if (wrEntries.Count > 0)
                {
                    // GetComponentsInChildren(list) clears the list on every call: collect per entry.
                    foreach (var e in wrEntries)
                    {
                        if (e == null) continue;
                        e.GetComponentsInChildren(true, statusTextScratch);
                        statusTexts.AddRange(statusTextScratch);
                    }
                }

                return false;   // never run vanilla
            }
            catch (System.Exception ex)
            {
                if (!loggedStatusError) { loggedStatusError = true; Plugin.Log.LogError("Status effect replacement failed: " + ex); }
                return true;    // on failure fall back to vanilla (better than nothing)
            }
        }
        static bool loggedStatusError;


        [HarmonyPatch(typeof(Hud), "UpdateStatusEffects")]
        static class StatusEffectsPatch
        {
            static bool Prefix(Hud __instance, List<StatusEffect> statusEffects)
            {
                if (!Plugin.WristStatusEffects.Value || !Plugin.VRHud.Value) return true;
                Moved m;
                if (!moved.TryGetValue("statuseffects", out m) || m.rt == null) return true;   // not moved yet
                if (Hud.instance != __instance) return true;
                return ReplaceUpdateStatusEffects(__instance, statusEffects);
            }
        }

        /// <summary>
        /// The forsaken power's icon. While the power is cooling down Valheim gives it a colour with zero alpha, a code for
        /// its own GUI shader (Custom/LitGui) to draw it greyed out. On the wrist that means no icon at all, so use the
        /// normal UI material and dim the icon ourselves.
        /// </summary>
        [HarmonyPatch(typeof(Hud), "UpdateGuardianPower")]
        static class PowerIconPatch
        {
            static void Postfix(Hud __instance, Player player)
            {
                Moved m;
                if (!moved.TryGetValue("power", out m) || m.rt != __instance.m_gpRoot) return;   // still on the flat HUD
                var icon = __instance.m_gpIcon;
                if (icon == null || player == null) return;
                StatusEffect se; float cooldown;
                player.GetGuardianPowerHUD(out se, out cooldown);
                if (se == null) return;
                if (icon.material != icon.defaultMaterial) icon.material = null;
                icon.color = cooldown > 0f ? new Color(0.45f, 0.45f, 0.45f, 1f) : Color.white;
            }
        }

        static CanvasGroup rightFade;

        /// <summary>The wrist minimap only shows while you look at it (wrist turned towards your face).</summary>
        static void FadeWhenNotLookedAt(Transform root, VRManager vr)
        {
            if (rightFade == null || rightFade.transform != root)
                rightFade = root.GetComponent<CanvasGroup>() ?? root.gameObject.AddComponent<CanvasGroup>();
            bool look = true;
            if (Plugin.MinimapOnlyWhenLooking.Value)
            {
                Vector3 toWrist = root.position - vr.Head.position;
                bool inView = toWrist.magnitude < 0.8f && Vector3.Angle(vr.Head.forward, toWrist) < 35f;
                bool facing = Vector3.Dot(-root.forward, -toWrist) > 0f || Vector3.Dot(root.forward, -toWrist) > 0.2f;   // canvas front faces -Z
                look = inView && facing;
            }
            rightFade.alpha = Mathf.MoveTowards(rightFade.alpha, look ? 1f : 0f, Time.deltaTime * 6f);
            rightFade.blocksRaycasts = false;
        }

        static void Hide(GameObject go)
        {
            var g = go.GetComponent<CanvasGroup>() ?? go.AddComponent<CanvasGroup>();
            g.alpha = 0f; g.blocksRaycasts = false;
        }

        static HotkeyBar FindHotbar(Hud hud)
        {
            foreach (var b in hud.GetComponentsInChildren<HotkeyBar>(true)) return b;
            Moved m;
            if (moved.TryGetValue("hotbar", out m) && m.rt != null) return m.rt.GetComponent<HotkeyBar>();
            return null;
        }

        /// <summary>Put a HUD element on its own world-space canvas under `parent` (once), and keep it centred there.</summary>
        static void Move(string key, RectTransform rt, Object owner, Transform parent, Vector3 localPos, float widthMeters)
        {
            if (rt == null) return;
            Moved m;
            if (!moved.TryGetValue(key, out m) || m.rt != rt)
            {
                var go = new GameObject("VRHud_" + key, typeof(RectTransform));
                go.layer = 0;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localPos;
                go.transform.localRotation = Quaternion.identity;
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingOrder = 10;
                rt.SetParent(go.transform, false);
                SetLayer(rt, 0);
                m = new Moved { rt = rt, owner = owner, canvas = canvas, widthMeters = widthMeters };
                moved[key] = m;
                Plugin.Log.LogDebug("HUD: moved '" + rt.name + "' to " + parent.name + ".");
            }
            // Valheim's layout code may move it again: keep it centred on our canvas.
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
            var size = rt.rect.size;
            if (size.x < 1f) size = new Vector2(400f, 400f);
            var crt = (RectTransform)m.canvas.transform;
            crt.sizeDelta = size;
            float s = m.widthMeters / size.x;
            crt.localScale = new Vector3(s, s, s);
        }

        static void HideFlatBars(Hud hud)
        {
            if (hiddenFor != hud) { hiddenGroups.Clear(); hiddenFor = hud; }
            if (hiddenGroups.Count == 0)
                foreach (var t in new Component[] { hud.m_healthPanel, hud.m_staminaBar2Root, hud.m_eitrBarRoot, hud.m_adrenalineBarRoot })
                {
                    if (t == null) continue;
                    var g = t.GetComponent<CanvasGroup>() ?? t.gameObject.AddComponent<CanvasGroup>();
                    hiddenGroups.Add(g);
                }
            foreach (var g in hiddenGroups) if (g != null) { g.alpha = 0f; g.blocksRaycasts = false; }
        }

        /// <summary>Remove moved elements whose owner (the HUD or minimap) was destroyed, e.g. after logging out.</summary>
        static void Cleanup()
        {
            List<string> dead = null;
            foreach (var kv in moved)
            {
                var m = kv.Value;
                if (m.owner != null && m.rt != null && m.canvas != null) continue;
                if (m.canvas != null) Object.Destroy(m.canvas.gameObject);   // also destroys the moved element
                (dead ?? (dead = new List<string>())).Add(kv.Key);
            }
            if (dead != null) foreach (var k in dead) moved.Remove(k);
        }

        static Transform rightTop;
        static bool rightFacing;
        static Transform shipHudAnchor;
        static Ship shipHudShip, shipHudLoggedFor;
        static Transform configuredShipHud;

        static Transform FindMast(Transform root)
        {
            if (root == null) return null;
            Transform best = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n == "mast" || n.Contains("mast")) { best = t; if (n == "mast") break; }
            }
            return best;
        }

        static void EnsureShipHudAnchor(Ship ship, Transform mast, Transform head)
        {
            if (shipHudAnchor == null)
            {
                shipHudAnchor = new GameObject("VRShipMastHudAnchor").transform;
                UnityEngine.Object.DontDestroyOnLoad(shipHudAnchor.gameObject);
            }

            if (shipHudShip != ship)
            {
                // Reuse the anchor, but never parent it to the ship: its child canvas owns the reparented
                // vanilla ShipHud root, so an anchor dying with the ship would also destroy Valheim's HUD
                // objects - Hud.UpdateStamina then threw NullReferenceExceptions every frame, which aborted
                // Hud.Update before UpdateEvent and left the "The forest is moving" banner stuck on screen.
                // The anchor is a persistent root instead; placement below is done in world terms anyway.
                shipHudShip = ship;
                Plugin.Log.LogDebug("Ship HUD attached to " + ship.name + " at mast '" + mast.name + "' (persistent anchor)." +
                                    " Mast scale " + mast.lossyScale.ToString("F2") + ", up " + mast.up.ToString("F2") + ".");
            }
            // Horizontally: out from the mast towards you. Vertically: centred ShipHudHeight from eye height (never
            // below 0.9 m above the deck/ship origin).
            Vector3 mastPos = mast.position;
            Vector3 radial = head.position - mastPos; radial.y = 0f;
            if (radial.sqrMagnitude < 0.0001f) radial = -ship.transform.forward;
            radial.Normalize();
            float y = Mathf.Max(head.position.y + Plugin.ShipHudHeight.Value, ship.transform.position.y + 0.9f);
            shipHudAnchor.position = new Vector3(mastPos.x, y, mastPos.z) + radial * Mathf.Clamp(Plugin.ShipHudDistance.Value, 0.05f, 2f);
            Vector3 toHead = head.position - shipHudAnchor.position; toHead.y = 0f;
            if (toHead.sqrMagnitude > 0.0001f) shipHudAnchor.rotation = Quaternion.LookRotation(-toHead.normalized, Vector3.up);

            // Same apparent size on every ship: beyond ShipHudSizeDistance (e.g. at the longship's helm, far behind
            // the mast) the whole display (wind + rudder, with their spacing) grows with distance. Closer = unchanged.
            float dist = Vector3.Distance(head.position, shipHudAnchor.position);
            float refDist = Plugin.ShipHudSizeDistance.Value;
            float grow = refDist > 0.1f ? Mathf.Clamp(dist / refDist, 1f, 4f) : 1f;
            shipHudAnchor.localScale = Vector3.one * grow;
            if (shipHudLoggedFor != ship && dist > 0.5f)
            {
                shipHudLoggedFor = ship;
                Plugin.Log.LogDebug("Ship HUD: " + ship.name + ", you're " + dist.ToString("F1") + " m from the mast display, size x" + grow.ToString("F2") + ".");
            }
        }

        // The standard ShipHud contains several indicators. For VR we want steering/rudder + wind direction,
        // but not the sail/power indicator. Names vary by Valheim version, so use conservative name matching.
        static readonly List<CanvasGroup> hiddenShipWidgets = new List<CanvasGroup>();

        static void ConfigureShipHud(Transform root)
        {
            if (root == null || configuredShipHud == root) return;
            configuredShipHud = root;
            hiddenShipWidgets.Clear();

            // Do not change active state: Hud.UpdateShipHud owns these objects and toggles them every frame.
            // CanvasGroup hides only the visual sail/power widgets while leaving vanilla references intact.
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n == "PowerIcon" || n == "SailRotation" || n == "FullSail" || n == "HalfSail")
                {
                    var cg = t.GetComponent<CanvasGroup>() ?? t.gameObject.AddComponent<CanvasGroup>();
                    cg.alpha = 0f;
                    cg.blocksRaycasts = false;
                    cg.interactable = false;
                    hiddenShipWidgets.Add(cg);
                }
            }

            // Log the steering branch without modifying it. Leaving it active/inactive is entirely up to Hud.UpdateShipHud.
            Transform steering = null;
            Transform rudderIcon = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (steering == null && t.name == "Rudder" && t.Find("Controls") != null) steering = t;
                if (t.name == "RudderIcon") rudderIcon = t;
            }
            Plugin.Log.LogDebug("Ship mast HUD V5: sail/power visually hidden; rudder branch=" +
                (steering != null ? steering.name : "NOT FOUND") + ", RudderIcon=" +
                (rudderIcon != null ? "FOUND" : "NOT FOUND") + ".");
        }

        static void MaintainShipWidgetVisibility()
        {
            // Valheim may modify CanvasGroups/layout while updating the HUD, so keep only alpha pinned.
            foreach (var cg in hiddenShipWidgets)
                if (cg != null) { cg.alpha = 0f; cg.blocksRaycasts = false; cg.interactable = false; }
        }

        /// <summary>
        /// Hud.UpdateShipHud puts m_shipControlsRoot (rudder + speed icons) at the SCREEN-pixel position of
        /// Ship.m_controlGuiPos every frame. On our world-space mast canvas that throws the rudder metres away,
        /// which is why only the wind indicator showed. Runs right after it and puts the controls back,
        /// directly below the wind indicator.
        /// </summary>
        internal static void PlaceShipControls(Hud hud)
        {
            if (hud == null || !Plugin.VRHud.Value || !Plugin.ShipHudInView.Value) return;
            if (hud.m_shipHudRoot == null || hud.m_shipControlsRoot == null) return;
            Moved m;
            if (!moved.TryGetValue("shiphud", out m) || m.rt == null || m.rt.gameObject != hud.m_shipHudRoot) return;

            var root = (RectTransform)hud.m_shipHudRoot.transform;
            var ct = (RectTransform)hud.m_shipControlsRoot.transform;

            if (!ct.IsChildOf(root))
            {
                // Has its own canvas (see Update): just keep it centred there.
                Moved mc;
                if (moved.TryGetValue("shipcontrols", out mc) && mc.rt == ct)
                {
                    ct.anchoredPosition = Vector2.zero;
                    ct.localPosition = Vector3.zero;
                    ct.localRotation = Quaternion.identity;
                }
                return;
            }

            ct.localScale = Vector3.one * Mathf.Clamp(Plugin.ShipRudderScale.Value, 0.3f, 5f);

            // Everything below is in the ship HUD root's local (canvas pixel) space.
            Vector3 ctLocal = root.InverseTransformPoint(ct.position);
            Bounds cb = RectTransformUtility.CalculateRelativeRectTransformBounds(root, ct);
            Vector3 centreOffset = cb.size.sqrMagnitude > 1f ? cb.center - ctLocal : Vector3.zero;
            float ctrlHeight = cb.size.y > 1f ? cb.size.y : 150f;

            Vector3 target;
            if (hud.m_shipWindIndicatorRoot != null)
            {
                Bounds wb = RectTransformUtility.CalculateRelativeRectTransformBounds(root, hud.m_shipWindIndicatorRoot);
                float windHeight = wb.size.y > 1f ? wb.size.y : 150f;
                Vector3 wc = wb.size.sqrMagnitude > 1f ? wb.center : root.InverseTransformPoint(hud.m_shipWindIndicatorRoot.position);
                // Wind on top, rudder/steering directly below it.
                target = new Vector3(wc.x, wc.y - windHeight * 0.5f - 30f - ctrlHeight * 0.5f + Plugin.ShipRudderRaise.Value, 0f);
            }
            else target = Vector3.zero;

            Vector3 local = target - centreOffset;
            local.z = 0f;
            ct.position = root.TransformPoint(local);
            ct.rotation = root.rotation;

            // Centre what you actually SEE (wind + rudder) on the mast anchor, at eye height. Valheim lays these out
            // near the bottom of its flat-screen ship HUD rect, so centring the rect left them hanging far below the
            // anchor - and the longship's distance scaling grew that offset until they sat at deck level.
            Bounds vis = RectTransformUtility.CalculateRelativeRectTransformBounds(root, ct);
            if (hud.m_shipWindIndicatorRoot != null)
            {
                var wb2 = RectTransformUtility.CalculateRelativeRectTransformBounds(root, hud.m_shipWindIndicatorRoot);
                if (wb2.size.sqrMagnitude > 1f) { if (vis.size.sqrMagnitude > 1f) vis.Encapsulate(wb2); else vis = wb2; }
            }
            if (m.canvas != null && vis.size.sqrMagnitude > 1f)
            {
                var crt = m.canvas.transform;
                float px = crt.localScale.x;   // metres per HUD pixel (before the anchor's distance scaling)
                crt.localPosition = ShipHudOffset - new Vector3(vis.center.x, vis.center.y, 0f) * px;
                if (!loggedShipCentre)
                {
                    loggedShipCentre = true;
                    Plugin.Log.LogDebug("Ship HUD: visible wind+rudder centred on the anchor (were " + (vis.center * px).ToString("F2") +
                                       " m from the HUD rect centre, size " + (vis.size * px).ToString("F2") + " m).");
                }
            }

            if (!loggedShipControls)
            {
                loggedShipControls = true;
                Plugin.Log.LogDebug("Ship rudder controls placed on the mast HUD at " + local + " (controls size " + cb.size + ").");
            }
        }
        static bool loggedShipControls, loggedShipCentre;
        static readonly Vector3 ShipHudOffset = Vector3.zero;   // centred on the mast (in front of it, towards you)

        [HarmonyPatch(typeof(Hud), "UpdateShipHud")]
        static class ShipControlsPatch
        {
            static void Postfix(Hud __instance)
            {
                try { PlaceShipControls(__instance); }
                catch (System.Exception ex)
                {
                    if (!loggedShipError) { loggedShipError = true; Plugin.Log.LogError("Ship rudder placement failed: " + ex); }
                }
            }
            static bool loggedShipError;
        }

        static void BuildRightTop(Transform rightHand)
        {
            rightTop = new GameObject("VRWristRightTop").transform;
            rightTop.SetParent(rightHand, false);
            if (Plugin.WristHudWatch.Value)
            {
                // Watch on the BACK of the right wrist (hand +X for the right hand), readable side facing out.
                // Read palm down, forearm across the chest, fingers pointing left: thumb (+Y) points towards
                // you, so text up = hand -Y and text right = towards the elbow (hand -Z). The buttons run in a
                // row along local +x (power nearest the hand). Mirror of VRWristHud's left watch.
                rightTop.localPosition = new Vector3(0.04f, 0f, -0.13f);
                rightTop.localRotation = Quaternion.LookRotation(Vector3.left, Vector3.down);
            }
            else
            {
                rightTop.localPosition = new Vector3(0f, 0.04f, -0.17f);
                rightTop.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
        }

        static void BuildRightRoot(Transform rightHand)
        {
            rightRoot = new GameObject("VRWristRight").transform;
            rightRoot.SetParent(rightHand, false);
            // Inside of the right wrist (mirror of the left one), facing up-inward.
            rightRoot.localPosition = new Vector3(-0.04f, 0.0f, -0.18f);
            rightRoot.localRotation = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(-30f, 0f, 0f);
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }
    }
}
