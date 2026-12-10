using System;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// Small uGUI builders for FMF's screens, in the look of the mockups (UI plan 2026-11-27): dark translucent panels, the game's
    /// serif font (taken from one of its own texts), blue for the selection, gold for what she wears. Positions are in the canvas's
    /// 1920 x 1080 units from the parent's top-left corner.
    /// </summary>
    internal static class UiKit
    {
        public static readonly Color Panel = new Color(0.055f, 0.075f, 0.12f, 0.985f);
        public static readonly Color Header = new Color(0.20f, 0.27f, 0.38f, 0.75f);
        public static readonly Color Card = new Color(0.11f, 0.14f, 0.21f, 1f);
        public static readonly Color CardHover = new Color(0.22f, 0.28f, 0.40f, 0.75f);
        public static readonly Color Select = new Color(0.31f, 0.62f, 0.83f, 1f);
        public static readonly Color SelectSoft = new Color(0.31f, 0.62f, 0.83f, 0.35f);
        /// <summary>The fill of the chosen entry in a list or of the open tab: dark enough for white text (buttons show their colour
        /// 1.3 times brighter - <see cref="Button"/>), with a <see cref="Select"/> bar beside it (<see cref="RailButton"/>).</summary>
        public static readonly Color SelectFill = new Color(0.13f, 0.28f, 0.43f, 1f);
        public static readonly Color Worn = new Color(0.85f, 0.70f, 0.29f, 1f);
        public static readonly Color Text = new Color(0.93f, 0.95f, 0.97f, 1f);
        public static readonly Color Muted = new Color(0.66f, 0.71f, 0.78f, 1f);
        public static readonly Color Warn = new Color(0.89f, 0.79f, 0.48f, 1f);
        public static readonly Color KeyBack = new Color(0.06f, 0.08f, 0.12f, 1f);

        public static TMP_FontAsset Font;

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.layer = 5; // UI
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Top-left anchored placement (x right, y down) in the parent's units.</summary>
        public static RectTransform Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform Stretch(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Fill(RectTransform rt, Color color, bool raycast = false)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        public static TextMeshProUGUI Label(Transform parent, string name, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
        {
            var rt = Rect(parent, name);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (Font != null) t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.enableWordWrapping = true;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        public static Button Button(Transform parent, string name, Color normal, Action click)
        {
            var rt = Rect(parent, name);
            var img = Fill(rt, normal, raycast: true);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var colors = b.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.3f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.9f, 1f);
            colors.selectedColor = Color.white;
            colors.colorMultiplier = 1.3f;
            b.colors = colors;
            if (click != null)
                b.onClick.AddListener(DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>(new Action(() =>
                {
                    try { click(); }
                    catch (Exception e) { Plugin.Fail("ui " + name, e); }
                })));
            return b;
        }

        private static readonly System.Collections.Generic.List<TMP_InputField> Fields = new System.Collections.Generic.List<TMP_InputField>();
        private static int _typedFrame = -10;

        /// <summary>
        /// A text field (TextMeshPro's input field, as Custom Missions' phone uses in this game): the frame, the text and a grey
        /// placeholder. <paramref name="changed"/> runs on every edit, <paramref name="done"/> when editing ends (Enter, a click
        /// elsewhere). While a field has the focus FMF's one-key shortcuts stand down (<see cref="KeysTaken"/>).
        /// </summary>
        public static TMP_InputField TextField(Transform parent, string name, string text, string placeholder, float size, Action<string> changed, Action<string> done)
        {
            var rt = Rect(parent, name);
            rt.gameObject.SetActive(false); // wired up before its OnEnable runs (it makes its caret then)
            var bg = Fill(rt, KeyBack, raycast: true);
            Frame(rt.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var area = Stretch(Rect(rt, "Text Area"), 12, 4, 12, 4);
            area.gameObject.AddComponent<RectMask2D>();
            var hint = Label(area, "Placeholder", placeholder ?? "", size, Muted);
            Stretch(hint.rectTransform);
            hint.enableWordWrapping = false;
            hint.fontStyle = FontStyles.Italic;
            var value = Label(area, "Text", "", size, Text);
            Stretch(value.rectTransform);
            value.enableWordWrapping = false;
            value.overflowMode = TextOverflowModes.Overflow;
            var field = rt.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = bg;
            field.textViewport = area;
            field.textComponent = value;
            field.placeholder = hint;
            if (Font != null) field.fontAsset = Font;
            field.pointSize = size;
            field.caretColor = Text;
            field.customCaretColor = true;
            field.selectionColor = SelectSoft;
            field.richText = false;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.text = text ?? "";
            if (changed != null)
                field.onValueChanged.AddListener(DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<string>>(new Action<string>(v =>
                {
                    try { changed(v); }
                    catch (Exception e) { Plugin.Fail("ui " + name, e); }
                })));
            if (done != null)
                field.onEndEdit.AddListener(DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<string>>(new Action<string>(v =>
                {
                    try { done(v); }
                    catch (Exception e) { Plugin.Fail("ui " + name, e); }
                })));
            rt.gameObject.SetActive(true);
            Fields.Add(field);
            return field;
        }

        /// <summary>Called once per frame by the screen: notes whether one of FMF's text fields has the focus.</summary>
        public static void TickTyping()
        {
            Fields.RemoveAll(f => f == null || f.gameObject == null);
            foreach (var f in Fields)
                if (f.isFocused) { _typedFrame = Time.frameCount; return; }
        }

        /// <summary>Someone is typing (a field has the focus, or just had it - the Enter that ended it), or a key
        /// setting waits for its key: one-key shortcuts (Q / E, Space, Enter, Delete, P, V, Z / X, arrows, the panel key) skip.</summary>
        public static bool KeysTaken => Typing || SettingsTab.KeysTaken;

        /// <summary>A text field has the focus, or had it within the last 10 frames: the Enter that ended the edit must not also
        /// act on the tab (observed 2026-11-27: with one frame the outfit was worn by the Enter that confirmed its new name).</summary>
        public static bool Typing => Time.frameCount - _typedFrame <= 10;

        /// <summary>A text field has the focus now or had it a frame or two ago (Escape may have ended the edit already, in the
        /// EventSystem's update, before the panel looks at Escape).</summary>
        public static bool FieldFocusedJustNow => Time.frameCount - _typedFrame <= 2 || Fields.Exists(f => f != null && f.isFocused);

        /// <summary>A button with a centred label.</summary>
        /// <summary>An entry of a list on the left (categories, mods): the chosen one gets <see cref="SelectFill"/> and a bright bar
        /// at its left edge.</summary>
        public static Button RailButton(Transform parent, string name, bool on, Action click)
        {
            var b = Button(parent, name, on ? SelectFill : new Color(0, 0, 0, 0), click);
            if (on)
            {
                var bar = Rect(b.transform, "Chosen");
                bar.anchorMin = new Vector2(0f, 0f);
                bar.anchorMax = new Vector2(0f, 1f);
                bar.pivot = new Vector2(0f, 0.5f);
                bar.anchoredPosition = Vector2.zero;
                bar.sizeDelta = new Vector2(5f, 0f);
                Fill(bar, Select);
            }
            return b;
        }

        public static Button TextButton(Transform parent, string name, string label, float size, Color bg, Color fg, Action click, out TextMeshProUGUI text)
        {
            var b = Button(parent, name, bg, click);
            text = Label(b.transform, "Label", label, size, fg, TextAlignmentOptions.Center);
            Stretch(text.rectTransform, 8, 0, 8, 0);
            return b;
        }

        /// <summary>A frame of four thin edges inside the object (Unity's Outline effect would tint a see-through fill).</summary>
        public static void Frame(GameObject go, Color color, float width = 2f)
        {
            var parent = go.transform;
            void Edge(string name, Vector2 min, Vector2 max, Vector2 offMin, Vector2 offMax)
            {
                var rt = Rect(parent, "Edge " + name);
                rt.anchorMin = min; rt.anchorMax = max; rt.offsetMin = offMin; rt.offsetMax = offMax;
                Fill(rt, color);
            }
            Edge("Top", new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -width), Vector2.zero);
            Edge("Bottom", new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, width));
            Edge("Left", new Vector2(0, 0), new Vector2(0, 1), Vector2.zero, new Vector2(width, 0));
            Edge("Right", new Vector2(1, 0), new Vector2(1, 1), new Vector2(-width, 0), Vector2.zero);
        }

        /// <summary>A key cap with its letter ("Q").</summary>
        public static RectTransform KeyCap(Transform parent, string key, float x, float y, float size = 34f)
        {
            var rt = Place(Rect(parent, "Key " + key), x, y, Math.Max(size, 14f + key.Length * 11f), size);
            Fill(rt, KeyBack);
            Frame(rt.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var t = Label(rt, "Letter", key, size * 0.45f, Text, TextAlignmentOptions.Center);
            Stretch(t.rectTransform);
            return rt;
        }

        /// <summary>A vertical scroll area: viewport with a mask and the content (pivot top) whose height follows its layout.</summary>
        public static RectTransform ScrollArea(RectTransform area, out ScrollRect scroll)
        {
            var catcher = Fill(area, new Color(0, 0, 0, 0), raycast: true); // the wheel scrolls between items too
            area.gameObject.AddComponent<RectMask2D>();
            var content = Rect(area, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = area;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60f;
            return content;
        }

        /// <summary>The id of the registered element (or one of its children) under a screen point, through the EventSystem's
        /// raycast (for the right click, which uGUI buttons ignore); null when none.</summary>
        public static string IdUnder(System.Collections.Generic.Dictionary<IntPtr, string> ids, Vector2 screen)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null) return null;
            var data = new UnityEngine.EventSystems.PointerEventData(es) { position = screen };
            var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(data, hits);
            foreach (var hit in hits)
                for (var t = hit.gameObject == null ? null : hit.gameObject.transform; t != null; t = t.parent)
                    if (ids.TryGetValue(t.gameObject.Pointer, out string id)) return id;
            return null;
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }
}
