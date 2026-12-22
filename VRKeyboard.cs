using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Valve.VR;

namespace ValheimVR
{
    /// <summary>
    /// Keyboard for Valheim's text fields: our own laser keyboard (VRKeyPanel), or SteamVR's (config SteamVRKeyboard).
    ///  - TextInput dialog (portal tags, signs, pet names): opened by the TextInput.Show patch, committed with TextInput.OnEnter().
    ///  - Any other selected text field (character/world names, chat, console...): opened when it gets selected.
    /// SteamVR reports every key press as a VREvent_KeyboardCharInput (printable characters, Backspace, Delete,
    /// arrow keys as escape sequences...). We keep our own text + cursor and apply each key, mirroring it live
    /// into the game's text box. Done commits; closing the keyboard cancels.
    /// SteamVR 2.19.7 stopped sending those key events (only Done), which is why our own keyboard is the default.
    /// </summary>
    internal static class VRKeyboard
    {
        static Component target;          // TMP_InputField or UnityEngine.UI.InputField
        static GameObject handled;        // field we already opened the keyboard for (until it loses selection)
        static bool open;
        static bool panel;                // the open keyboard is our own, not SteamVR's
        static bool forTextInput;
        static float openedAt;

        // Our copy of the text being edited
        static readonly StringBuilder buf = new StringBuilder();
        static int caret, maxLen;
        static bool multiLine, gotInput;
        static bool sawKeyEvent, sawEmptyKeyEvent;   // diagnostics
        static readonly HashSet<string> loggedUnknown = new HashSet<string>();

        /// <summary>Called by VRManager every frame: polls OpenVR events and watches the UI selection.</summary>
        public static void PumpEvents()
        {
            var ev = new VREvent_t();
            uint size = (uint)Marshal.SizeOf(typeof(VREvent_t));
            while (OpenVR.System.PollNextEvent(ref ev, size))
            {
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_KeyboardCharInput: OnKey(ev.data.keyboard); break;
                    case EVREventType.VREvent_KeyboardDone: if (!panel) OnDone(); break;
                    case EVREventType.VREvent_KeyboardClosed:
                    case EVREventType.VREvent_KeyboardClosed_Global:
                        // A close right after opening belongs to clearing a leftover keyboard, not to the user cancelling.
                        if (open && !panel && Time.unscaledTime - openedAt > 0.3f) OnCancel();
                        break;
                    case EVREventType.VREvent_Quit:
                        Plugin.Log.LogInfo("SteamVR asked the game to quit.");
                        OpenVR.System.AcknowledgeQuit_Exiting();
                        Application.Quit();
                        break;
                }
            }

            // Dialog closed while the keyboard was open (e.g. Escape): close the keyboard too, or it keeps the controllers.
            if (open)
            {
                bool gone = forTextInput ? !TextDialogOpen
                                         : (target == null || !((Behaviour)target).isActiveAndEnabled);
                if (gone) Close();
            }

            if (Plugin.UseVRKeyboard.Value) WatchSelection();
        }

        /// <summary>The sign/portal/pet name dialog is up. Not TextInput.IsVisible(): that is only updated in its own
        /// Update, so in the frame it opens it can still say false, which closed the keyboard right away.</summary>
        static bool TextDialogOpen
        {
            get { var ti = TextInput.instance; return ti != null && ti.m_panel != null && ti.m_panel.activeSelf; }
        }

        // ------------------------------------------------------------------ opening

        /// <summary>Valheim's TextInput dialog (portals, signs, pet renaming). Called from the TextInput.Show patch.</summary>
        public static void OpenForTextInput(TextInput instance, string topic, string text, int charLimit)
        {
            if (instance == null) return;
            string desc = Localization.instance != null ? Localization.instance.Localize(topic) : topic;
            bool multi = instance.m_inputField != null && instance.m_inputField.multiLine;
            if (!Open(instance.m_inputField, text, charLimit, multi, false, desc)) return;
            handled = instance.m_inputField != null ? instance.m_inputField.gameObject : null;
            forTextInput = true;
            Plugin.Log.LogDebug((panel ? "Keyboard" : "SteamVR keyboard") + " opened for TextInput ('" + desc + "').");
        }

        public static void OnTextInputHidden()
        {
            if (open && forTextInput) Close();
        }

        static void WatchSelection()
        {
            if ((open && !panel) || TextDialogOpen) return;   // the TextInput dialog is handled by OpenForTextInput
            var es = EventSystem.current;
            var sel = es != null ? es.currentSelectedGameObject : null;
            if (sel != handled) handled = null;
            if (sel == null || sel == handled) return;

            Component field = null; string text = null; int limit = 0; bool multi = false, password = false;
            var tmp = sel.GetComponent<TMP_InputField>() ?? sel.GetComponentInParent<TMP_InputField>();
            if (tmp != null && tmp.isActiveAndEnabled && tmp.interactable && !tmp.readOnly)
            {
                field = tmp; text = tmp.text; limit = tmp.characterLimit; multi = tmp.multiLine;
                password = tmp.contentType == TMP_InputField.ContentType.Password;
            }
            else
            {
                var ui = sel.GetComponent<UnityEngine.UI.InputField>() ?? sel.GetComponentInParent<UnityEngine.UI.InputField>();
                if (ui != null && ui.isActiveAndEnabled && ui.interactable && !ui.readOnly)
                {
                    field = ui; text = ui.text; limit = ui.characterLimit; multi = ui.multiLine;
                    password = ui.contentType == UnityEngine.UI.InputField.ContentType.Password;
                }
            }
            if (field == null) return;
            handled = sel;
            if (open && field == target) return;
            if (Open(field, text, limit, multi, password, "Valheim"))
            {
                forTextInput = false;
                Plugin.Log.LogDebug((panel ? "Keyboard" : "SteamVR keyboard") + " opened for '" + sel.name + "'.");
            }
        }

        static bool Open(Component field, string text, int limit, bool multi, bool password, string desc)
        {
            if (string.IsNullOrEmpty(desc)) desc = "Valheim";
            var mode = password ? EGamepadTextInputMode.k_EGamepadTextInputModePassword : EGamepadTextInputMode.k_EGamepadTextInputModeNormal;
            var line = multi ? EGamepadTextInputLineMode.k_EGamepadTextInputLineModeMultipleLines : EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine;
            uint max = limit > 0 ? (uint)limit : 256u;
            if (!Plugin.SteamVRKeyboard.Value)
            {
                var label = field is TMP_InputField f && f.textComponent != null ? f.textComponent.font : TMP_Settings.defaultFontAsset;
                VRKeyPanel.Show(label);
                if (!VRKeyPanel.Visible) return false;
                Begin(field, text, (int)max, multi);
                panel = true;
                return true;
            }
            var err = OpenVR.Overlay.ShowKeyboard((int)mode, (int)line, 0u, desc, max, text ?? "", 0);
            if (err == EVROverlayError.KeyboardAlreadyInUse)
            {
                // A keyboard left over from before: clear it and try once more.
                OpenVR.Overlay.HideKeyboard();
                err = OpenVR.Overlay.ShowKeyboard((int)mode, (int)line, 0u, desc, max, text ?? "", 0);
            }
            if (err != EVROverlayError.None)
            {
                Plugin.Log.LogWarning("SteamVR keyboard failed to open: " + err);
                return false;
            }
            Begin(field, text, (int)max, multi);
            return true;
        }

        static void Begin(Component field, string text, int max, bool multi)
        {
            target = field;
            open = true;
            panel = false;
            openedAt = Time.unscaledTime;
            buf.Length = 0; buf.Append(text ?? "");
            caret = buf.Length;
            maxLen = max;
            multiLine = multi;
            gotInput = false;
            sawKeyEvent = sawEmptyKeyEvent = false;
        }

        // ------------------------------------------------------------------ our own keyboard

        /// <summary>Take over anything typed on a real keyboard in between.</summary>
        static void SyncFromField()
        {
            string t = FieldText();
            if (t == buf.ToString()) return;
            buf.Length = 0; buf.Append(t);
            caret = buf.Length;
        }

        public static void PanelType(string s)
        {
            if (!open || !panel) return;
            SyncFromField();
            foreach (char c in s) Insert(c);
            gotInput = true;
            Preview();
        }

        public static void PanelAction(string action)
        {
            if (!open || !panel) return;
            SyncFromField();
            switch (action)
            {
                case "space": PanelType(" "); return;
                case "backspace": if (caret > 0) { buf.Remove(caret - 1, 1); caret--; } gotInput = true; break;
                case "left": if (caret > 0) caret--; break;
                case "right": if (caret < buf.Length) caret++; break;
                case "done":
                    var field = forTextInput ? null : target as Behaviour;
                    OnDone();
                    // Field still there (not a dialog that closed): deselect it, so selecting it again reopens the keyboard.
                    if (field != null && field.isActiveAndEnabled && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                    return;
                case "close":
                    bool dialog = forTextInput;
                    OnCancel();
                    // Deselect, so selecting the field again brings the keyboard back.
                    if (!dialog && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                    return;
            }
            Preview();
        }

        // ------------------------------------------------------------------ SteamVR's own text

        /// <summary>SteamVR's keyboard buffer; "" if it has none.</summary>
        static string ReadSteamText()
        {
            const int size = 1024;
            var bytes = new byte[size];
            var p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(bytes, 0, p, size);   // zeroed, so an untouched buffer reads as empty
                OpenVR.Overlay.GetKeyboardText(p, size);
                Marshal.Copy(p, bytes, 0, size);
            }
            finally { Marshal.FreeHGlobal(p); }
            int n = System.Array.IndexOf(bytes, (byte)0);
            string t = Encoding.UTF8.GetString(bytes, 0, n < 0 ? size : n);
            return t.Length > maxLen ? t.Substring(0, maxLen) : t;
        }

        static string FieldText()
        {
            if (target is TMP_InputField tmp && tmp != null) return tmp.text ?? "";
            if (target is UnityEngine.UI.InputField ui && ui != null) return ui.text ?? "";
            return "";
        }

        /// <summary>The text to commit on Done. Logs only where it came from, never the text (it can be a password).</summary>
        static string FinalText()
        {
            if (panel) return buf.ToString();
            string t = ReadSteamText(), source, result;
            if (gotInput) { source = "key events"; result = buf.ToString(); }
            else if (t.Length > 0) { source = "SteamVR text"; result = t; }
            else { source = "text box"; result = FieldText(); }   // unchanged, or typed on a real keyboard
            Plugin.Log.LogDebug("SteamVR keyboard done; text from: " + source + ", empty: " + (result.Length == 0) +
                ", key events: " + sawKeyEvent + " (without text: " + sawEmptyKeyEvent + "), SteamVR has text: " + (t.Length > 0) + ".");
            return result;
        }

        // ------------------------------------------------------------------ keys

        static void OnKey(VREvent_Keyboard_t k)
        {
            if (!open || panel) return;
            var bytes = new[] { k.cNewInput0, k.cNewInput1, k.cNewInput2, k.cNewInput3, k.cNewInput4, k.cNewInput5, k.cNewInput6, k.cNewInput7 };
            int n = System.Array.IndexOf(bytes, (byte)0);
            if (n < 0) n = bytes.Length;
            sawKeyEvent = true;
            string s = Encoding.UTF8.GetString(bytes, 0, n);
            if (n == 0)
            {
                sawEmptyKeyEvent = true;
                return;
            }
            gotInput = true;

            if (s[0] == '\u001b') { Escape(s, bytes, n); Preview(); return; }   // arrow keys etc.

            foreach (char c in s)
            {
                switch (c)
                {
                    case '\b':                                       // Backspace
                    case '\u007f':                                   // (some keyboards send DEL for Backspace)
                        if (caret > 0) { buf.Remove(caret - 1, 1); caret--; }
                        break;
                    case '\r':
                    case '\n':
                        if (multiLine) Insert('\n');                 // single line: the Done key finishes
                        break;
                    case '\t':
                        break;
                    default:
                        if (char.IsControl(c)) LogUnknown(bytes, n);
                        else Insert(c);
                        break;
                }
            }
            Preview();
        }

        static void Insert(char c)
        {
            if (buf.Length >= maxLen) return;
            buf.Insert(caret, c);
            caret++;
        }

        /// <summary>VT100-style sequences: ESC [ D/C (left/right), H/F or 1~/4~ (home/end), 3~ (delete).</summary>
        static void Escape(string s, byte[] bytes, int n)
        {
            switch (s)
            {
                case "\u001b[D": case "\u001bOD": if (caret > 0) caret--; break;
                case "\u001b[C": case "\u001bOC": if (caret < buf.Length) caret++; break;
                case "\u001b[H": case "\u001bOH": case "\u001b[1~": caret = 0; break;
                case "\u001b[F": case "\u001bOF": case "\u001b[4~": caret = buf.Length; break;
                case "\u001b[3~": if (caret < buf.Length) buf.Remove(caret, 1); break;
                case "\u001b[A": case "\u001b[B": break;   // up/down: nothing to do in a single line
                default: LogUnknown(bytes, n); break;
            }
        }

        static void LogUnknown(byte[] bytes, int n)
        {
            var hex = System.BitConverter.ToString(bytes, 0, n).Replace("-", " ");
            if (loggedUnknown.Add(hex)) Plugin.Log.LogDebug("SteamVR keyboard: unhandled key bytes " + hex + " (please report).");
        }

        /// <summary>Show the text and cursor in the game's text box while typing. Our own keyboard also raises the
        /// change events (like real typing), e.g. for search boxes.</summary>
        static void Preview()
        {
            string text = buf.ToString();
            if (target is TMP_InputField tmp && tmp != null)
            {
                if (panel) tmp.text = text; else tmp.SetTextWithoutNotify(text);
                tmp.stringPosition = caret;
                tmp.selectionAnchorPosition = tmp.selectionFocusPosition = caret;
            }
            else if (target is UnityEngine.UI.InputField ui && ui != null)
            {
                if (panel) ui.text = text; else ui.SetTextWithoutNotify(text);
                ui.caretPosition = caret;
            }
        }

        // ------------------------------------------------------------------ finishing

        static void OnDone()
        {
            if (!open) return;
            open = false;
            string text = FinalText();
            VRKeyPanel.Hide();

            if (forTextInput)
            {
                forTextInput = false;
                var ti = TextInput.instance;
                if (ti != null)
                {
                    if (ti.m_inputField != null) ti.m_inputField.text = text;
                    ti.OnEnter();
                }
                target = null;
                return;
            }

            if (target is TMP_InputField tmp && tmp != null)
            {
                tmp.text = text;
                tmp.onEndEdit?.Invoke(text);
                tmp.onSubmit?.Invoke(text);
            }
            else if (target is UnityEngine.UI.InputField ui && ui != null)
            {
                ui.text = text;
                ui.onEndEdit?.Invoke(text);
            }
            target = null;
        }

        static void OnCancel()
        {
            if (!open) return;
            open = false;
            VRKeyPanel.Hide();
            if (forTextInput)
            {
                forTextInput = false;
                var ti = TextInput.instance;
                if (ti != null) ti.OnCancel();
            }
            target = null;
        }

        static void Close()
        {
            if (panel) VRKeyPanel.Hide(); else OpenVR.Overlay.HideKeyboard();
            open = false;
            forTextInput = false;
            target = null;
        }
    }
}
