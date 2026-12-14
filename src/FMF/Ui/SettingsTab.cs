using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using FMF.Logic;
using RestraintHub;
using RestraintHub.Logic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Settings tab (UI plan 2026-11-27, the "Settings" mockup; it takes over the phone app's Config): every installed mod's
    /// BepInEx settings, grouped FMF (FMF's own, the restraint keys &amp; rules) / restraint mods / other mods, each with a control
    /// for its type - on / off, a choice (&lt; &gt;), a number range (- / +, <see cref="SettingSteps"/>), a key ("press a key"), Default.
    /// Values go straight into the config entry (BepInEx clamps, saves the file and tells the mod). Free text and numbers without
    /// a range: a text field, read as BepInEx reads the file. The search field finds settings in every mod.
    /// </summary>
    internal sealed class SettingsTab
    {
        private const float RailW = 320f, RowW = 1460f;
        private sealed class Mod { public string Name, File, Group; public ConfigFile Config; }

        private RectTransform _rail, _rows;
        private ScrollRect _rowScroll;
        private TextMeshProUGUI _title, _file, _status;
        private List<Mod> _mods = new List<Mod>();
        private static string _selected; // remembered while the game runs
        private static string _search = "";
        private Mod _capturingMod;
        private TMP_InputField _searchField;
        private ConfigEntryBase _capturing; // waiting for a key
        public string Status = "-";

        /// <summary>A key setting is being captured: FMF's screen leaves Q / E alone.</summary>
        public static bool Capturing { get; private set; }

        private static int _capturedFrame = -1;

        /// <summary>Capturing, or the key of this frame was just captured: other key handlers (Q / E, the panel key U) skip this
        /// frame whatever order the scripts run in.</summary>
        public static bool KeysTaken => Capturing || _capturedFrame == Time.frameCount;

        public void Build(RectTransform body)
        {
            _mods = FindMods();
            _searchField = UiKit.TextField(body, "Search", _search, "Search all settings", 16, v => { _search = v.Trim(); _rowScroll.verticalNormalizedPosition = 1f; Redraw(); }, null);
            UiKit.Place(_searchField.GetComponent<RectTransform>(), 16, 16, RailW - 32, 42);
            var railArea = UiKit.Place(UiKit.Rect(body, "RailArea"), 0, 66, RailW, 810);
            _rail = UiKit.ScrollArea(railArea, out _);
            var railLayout = _rail.gameObject.AddComponent<VerticalLayoutGroup>();
            railLayout.childControlHeight = false;
            railLayout.childForceExpandHeight = false;
            railLayout.childControlWidth = true;
            railLayout.spacing = 2;
            var sep = UiKit.Place(UiKit.Rect(body, "RailEdge"), RailW - 1, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            _title = UiKit.Label(body, "Title", "", 30, UiKit.Text);
            UiKit.Place(_title.rectTransform, RailW + 30, 18, 700, 44);
            _file = UiKit.Label(body, "File", "", 15, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_file.rectTransform, RailW + 30 + 700, 18, RowW - 700, 44);
            _status = UiKit.Label(body, "Status", "", 16, UiKit.Warn);
            UiKit.Place(_status.rectTransform, RailW + 30, 62, RowW, 28);
            var area = UiKit.Place(UiKit.Rect(body, "RowsArea"), RailW + 20, 96, RowW + 20, 780);
            _rows = UiKit.ScrollArea(area, out _rowScroll);
            var layout = _rows.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            layout.childControlWidth = false;
            layout.spacing = 8;

            if (_mods.All(m => m.Name != _selected)) _selected = _mods.FirstOrDefault()?.Name;
            Redraw();
        }

        // --- the mods ------------------------------------------------------------------------------------------------------------

        private static List<Mod> FindMods()
        {
            var restraint = RestraintAssemblies();
            var list = new List<Mod>();
            foreach (var info in IL2CPPChainloader.Instance.Plugins.Values)
            {
                try
                {
                    if (!(info?.Instance is BasePlugin plugin) || plugin.Config == null || plugin.Config.Count == 0) continue;
                    string guid = info.Metadata.GUID;
                    string group = guid == Plugin.PluginGuid || guid == Hub.Guid ? "FMF" : restraint.Contains(plugin.GetType().Assembly) ? "Restraint mods" : "Other mods";
                    string name = guid == Plugin.PluginGuid ? "FMF" : guid == Hub.Guid ? "Restraint keys & rules" : info.Metadata.Name;
                    list.Add(new Mod { Name = name, Group = group, Config = plugin.Config, File = System.IO.Path.GetFileName(plugin.Config.ConfigFilePath) });
                }
                catch (Exception e) { Plugin.Logger.LogWarning("settings: a plugin was skipped (" + e.Message + ")"); }
            }
            string[] order = { "FMF", "Restraint mods", "Other mods" };
            return list.OrderBy(m => Array.IndexOf(order, m.Group)).ThenBy(m => m.Group == "FMF" ? (m.Name == "FMF" ? 0 : 1) : 0)
                       .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The hub and every mod that registered an item with it (by the assembly of its callbacks), as the phone app.</summary>
        private static HashSet<Assembly> RestraintAssemblies()
        {
            var set = new HashSet<Assembly> { typeof(Hub).Assembly };
            void Add(Delegate d) { if (d?.Method?.DeclaringType != null) set.Add(d.Method.DeclaringType.Assembly); }
            foreach (var w in Hub.All) { Add(w.IsWorn); Add(w.PutOn); Add(w.TakeOff); }
            foreach (var p in Hub.Places) { Add(p.Show); Add(p.FindSpot); }
            return set;
        }

        private static IEnumerable<ConfigEntryBase> Entries(ConfigFile config)
        {
            var list = new List<ConfigEntryBase>();
            foreach (var key in config.Keys) list.Add(config[key]);
            return list.OrderBy(e => e.Definition.Section, StringComparer.Ordinal).ThenBy(e => e.Definition.Key, StringComparer.Ordinal);
        }

        private static bool Changed(ConfigEntryBase e)
        {
            try { return !Equals(e.BoxedValue, e.DefaultValue); }
            catch { return false; }
        }

        /// <summary>A key setting: a text entry in a "Keys" section (the hub's and the restraint mods' key lists).</summary>
        private static bool IsKey(ConfigEntryBase e) =>
            e.SettingType == typeof(string) && e.Definition.Section.Equals("Keys", StringComparison.OrdinalIgnoreCase);

        // --- changing ------------------------------------------------------------------------------------------------------------

        private void Set(Mod mod, ConfigEntryBase e, object value)
        {
            try
            {
                e.BoxedValue = value; // clamps to its range, saves the file, raises SettingChanged
                Plugin.Logger.LogInfo("[SFM-ACCEPT] settings: " + mod.Name + " " + e.Definition.Section + "." + e.Definition.Key + " = " + e.GetSerializedValue());
                Say(e.Definition.Key + ": " + Shown(e) + (ConfigNotes.AppliesLater(e.Description?.Description) ? " (may need a restart)" : ""));
            }
            catch (Exception ex) { Plugin.Fail("setting " + e.Definition, ex); Say("Could not change " + e.Definition.Key + "."); }
            Redraw();
        }

        private void Cycle(Mod mod, ConfigEntryBase e, int dir)
        {
            var options = Options(e);
            if (options == null || options.Length == 0) return;
            int i = Array.IndexOf(options, e.BoxedValue?.ToString());
            int next = ((i < 0 ? 0 : i + dir) % options.Length + options.Length) % options.Length;
            Set(mod, e, e.SettingType.IsEnum ? Enum.Parse(e.SettingType, options[next]) : options[next]);
        }

        private void StepNumber(Mod mod, ConfigEntryBase e, int dir)
        {
            if (!Range(e, out double min, out double max)) return;
            bool whole = e.SettingType == typeof(int);
            double v = Convert.ToDouble(e.BoxedValue, CultureInfo.InvariantCulture);
            double next = SettingSteps.Next(v, min, max, whole, dir);
            Set(mod, e, Convert.ChangeType(next, e.SettingType, CultureInfo.InvariantCulture));
        }

        private void StartCapture(Mod mod, ConfigEntryBase e)
        {
            _capturing = e;
            _capturingMod = mod;
            Capturing = true;
            Say("Press the key for " + e.Definition.Key + " (Backspace cancels; Esc closes the menu).");
            Redraw();
        }

        private void StopCapture()
        {
            _capturing = null;
            Capturing = false;
        }

        private void Say(string text)
        {
            if (_status != null) _status.text = text ?? "";
        }

        public void Close()
        {
            StopCapture();
        }

        public void Tick()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (_capturing == null)
            {
                // Page Up / Page Down (and Home / End) scroll the settings: long lists, and the bridge has no mouse wheel.
                if (_rowScroll != null && !UiKit.Typing)
                {
                    float page = _rows.rect.height > 780f ? 700f / (_rows.rect.height - 780f) : 1f;
                    if (kb.pageDownKey.wasPressedThisFrame) _rowScroll.verticalNormalizedPosition = Mathf.Clamp01(_rowScroll.verticalNormalizedPosition - page);
                    if (kb.pageUpKey.wasPressedThisFrame) _rowScroll.verticalNormalizedPosition = Mathf.Clamp01(_rowScroll.verticalNormalizedPosition + page);
                    if (kb.endKey.wasPressedThisFrame) _rowScroll.verticalNormalizedPosition = 0f;
                    if (kb.homeKey.wasPressedThisFrame) _rowScroll.verticalNormalizedPosition = 1f;
                }
                return;
            }
            if (kb.backspaceKey.wasPressedThisFrame) { StopCapture(); _capturedFrame = Time.frameCount; Say("Cancelled."); Redraw(); return; }
            KeyControl pressed = null;
            var all = kb.allKeys;
            for (int i = 0; i < all.Count; i++)
            {
                var k = all[i];
                if (k != null && k.wasPressedThisFrame && k.keyCode != Key.Escape && k.keyCode != Key.Backspace && !IsModifier(k.keyCode)) { pressed = k; break; }
            }
            if (pressed == null) return;
            var e = _capturing;
            var mod = _capturingMod;
            StopCapture();
            _capturedFrame = Time.frameCount;
            if (mod != null) Set(mod, e, pressed.keyCode.ToString()); // a letter is its character, others an Input System key name
        }

        private static bool IsModifier(Key k) =>
            k == Key.LeftShift || k == Key.RightShift || k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt
            || k == Key.LeftMeta || k == Key.RightMeta;

        // --- drawing ---------------------------------------------------------------------------------------------------------------

        private void Redraw()
        {
            UiKit.Clear(_rail);
            string group = null;
            foreach (var m in _mods)
            {
                if (m.Group != group)
                {
                    group = m.Group;
                    var head = UiKit.Label(_rail, "Group " + group, group.ToUpperInvariant(), 14, UiKit.Muted);
                    head.rectTransform.sizeDelta = new Vector2(RailW, 34);
                    head.margin = new Vector4(22, 8, 0, 0);
                }
                var mod = m;
                bool on = m.Name == _selected && _search.Length == 0;
                var b = UiKit.RailButton(_rail, "Mod " + m.Name, on, () => { StopCapture(); _selected = mod.Name; _search = ""; _searchField?.SetTextWithoutNotify(""); _rowScroll.verticalNormalizedPosition = 1f; Say(""); Redraw(); });
                b.GetComponent<RectTransform>().sizeDelta = new Vector2(RailW, 38);
                var label = UiKit.Label(b.transform, "Name", m.Name, 17, UiKit.Text);
                UiKit.Stretch(label.rectTransform, 22, 0, 90, 0);
                int changed = Entries(m.Config).Count(Changed);
                var count = UiKit.Label(b.transform, "Changed", changed > 0 ? changed + " changed" : "", 13, on ? UiKit.Text : UiKit.Muted, TextAlignmentOptions.MidlineRight);
                UiKit.Stretch(count.rectTransform, RailW - 110, 0, 16, 0);
            }

            UiKit.Clear(_rows);
            if (_search.Length > 0) { DrawSearch(); return; }
            var sel = _mods.FirstOrDefault(m => m.Name == _selected);
            if (sel == null)
            {
                _title.text = "No settings";
                _file.text = "";
                Status = "no mods";
                return;
            }
            _title.text = sel.Name;
            _file.text = sel.File + " · saved at once · * may need a restart";
            if (sel.Name == "FMF") { KeptRow(); PicturesRow(); }
            string section = null;
            int n = 0;
            foreach (var e in Entries(sel.Config))
            {
                if (e.Definition.Section != section)
                {
                    section = e.Definition.Section;
                    var head = UiKit.Label(_rows, "Section " + section, section.ToUpperInvariant(), 15, UiKit.Muted);
                    head.rectTransform.sizeDelta = new Vector2(RowW, 34);
                    head.alignment = TextAlignmentOptions.BottomLeft;
                }
                try { Row(sel, e); n++; }
                catch (Exception ex) { Plugin.Fail("settings row " + e.Definition, ex); }
            }
            Status = sel.Name + ": " + n + " settings" + (_capturing != null ? ", capturing " + _capturing.Definition.Key : "");
        }

        private bool _forgetArmed;

        /// <summary>FMF's page: the Cosplay Loader items of this save kept for a later load (missing or changed packs), and a way to drop them.</summary>
        private void KeptRow()
        {
            var kept = Clothing.ClLegacy.Kept;
            var head = UiKit.Label(_rows, "Section Kept", "THIS SAVE", 15, UiKit.Muted);
            head.rectTransform.sizeDelta = new Vector2(RowW, 34);
            head.alignment = TextAlignmentOptions.BottomLeft;
            var row = UiKit.Rect(_rows, "Kept");
            row.sizeDelta = new Vector2(RowW, 92);
            UiKit.Fill(row, new Color(0.16f, 0.20f, 0.30f, 0.4f));
            var name = UiKit.Label(row, "Name", "Cosplay Loader items kept for later: " + kept.Count, 19, kept.Count > 0 ? UiKit.Warn : UiKit.Text);
            UiKit.Place(name.rectTransform, 18, 8, RowW - 480, 30);
            string where = string.Join(", ", kept.BySeries().Select(s => ((ExposureUnnoticed2.Master.Cosplay.CosplayType)s.Series) + " " + s.Count));
            var d = UiKit.Label(row, "Desc", kept.Count == 0 ? "Nothing waiting: every Cosplay Loader item of this save was carried over (or it had none)."
                : "Their packs are missing or changed (" + where + "). They stay in the save and are carried over on a load once the right packs are in BepInEx/plugins/ModCosplays.", 14, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(d.rectTransform, 18, 40, RowW - 480, 48);
            d.enableWordWrapping = true;
            if (kept.Count == 0) return;
            var b = UiKit.TextButton(row, "Forget", _forgetArmed ? "Click again: forget them" : "Forget them", 16, UiKit.KeyBack, UiKit.Text, () =>
            {
                if (!_forgetArmed) { _forgetArmed = true; Say("They are gone from this save once it is saved next. Click again to forget them."); Redraw(); return; }
                _forgetArmed = false;
                int n = kept.Count;
                kept.Clear();
                Plugin.Logger.LogInfo("[SFM-ACCEPT] migration: " + n + " kept Cosplay Loader ids forgotten (gone with the next save)");
                Say(n + " kept items forgotten - gone from this save when it is saved next.");
                Redraw();
            }, out _);
            UiKit.Place(b.GetComponent<RectTransform>(), RowW - 440, 24, 340, 44);
            UiKit.Frame(b.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
        }

        /// <summary>FMF's page: make every item picture again (the game's clothes are pictured once, in her pose and shape of that
        /// moment; pack pictures are redrawn when their files change anyway).</summary>
        private void PicturesRow()
        {
            var head = UiKit.Label(_rows, "Section Pictures", "ITEM PICTURES", 15, UiKit.Muted);
            head.rectTransform.sizeDelta = new Vector2(RowW, 34);
            head.alignment = TextAlignmentOptions.BottomLeft;
            var row = UiKit.Rect(_rows, "Pictures");
            row.sizeDelta = new Vector2(RowW, 92);
            UiKit.Fill(row, new Color(0.16f, 0.20f, 0.30f, 0.4f));
            var name = UiKit.Label(row, "Name", "Redraw item pictures", 19, UiKit.Text);
            UiKit.Place(name.rectTransform, 18, 8, RowW - 480, 30);
            var d = UiKit.Label(row, "Desc", "The Wardrobe's pictures are drawn once and kept in BepInEx/cache/FMF/icons. Redraw them after her body or a pack changed; they are drawn again as the Wardrobe shows them.", 14, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(d.rectTransform, 18, 40, RowW - 480, 48);
            d.enableWordWrapping = true;
            var b = UiKit.TextButton(row, "Redraw", "Redraw pictures", 16, UiKit.KeyBack, UiKit.Text, () =>
            {
                int n = Icons.ForgetAll();
                Say(n + " pictures removed - the Wardrobe draws them again as it shows them.");
            }, out _);
            UiKit.Place(b.GetComponent<RectTransform>(), RowW - 440, 24, 340, 44);
            UiKit.Frame(b.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
        }

        /// <summary>Every mod's settings whose mod, section, key or description has all the search's words, grouped by mod.</summary>
        private void DrawSearch()
        {
            var words = _search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool Match(Mod m, ConfigEntryBase e)
            {
                string hay = m.Name + " " + e.Definition.Section + " " + e.Definition.Key + " " + (e.Description?.Description ?? "");
                return words.All(w => hay.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            int n = 0;
            foreach (var m in _mods)
            {
                var hits = Entries(m.Config).Where(e => Match(m, e)).ToList();
                if (hits.Count == 0) continue;
                var head = UiKit.Label(_rows, "Mod " + m.Name, m.Name.ToUpperInvariant(), 15, UiKit.Muted);
                head.rectTransform.sizeDelta = new Vector2(RowW, 34);
                head.alignment = TextAlignmentOptions.BottomLeft;
                foreach (var e in hits)
                {
                    try { Row(m, e); n++; }
                    catch (Exception ex) { Plugin.Fail("settings row " + e.Definition, ex); }
                }
            }
            _title.text = "Search: " + _search;
            _file.text = n == 0 ? "no setting matches" : n + (n == 1 ? " setting" : " settings") + " · saved at once · * may need a restart";
            Status = "search '" + _search + "': " + n + " settings";
        }

        /// <summary>A free-text setting's field: BepInEx reads the text as it reads the file (a number, a key list ...).</summary>
        private void SetText(Mod mod, ConfigEntryBase e, string text)
        {
            if (text == e.GetSerializedValue()) return;
            try
            {
                string before = e.GetSerializedValue();
                e.SetSerializedValue(text);
                if (e.GetSerializedValue() == before) // BepInEx keeps the old value when it can't read the text (it only logs)
                {
                    Say(e.Definition.Key + ": \"" + text + "\" is not a value it takes - still " + before + ".");
                    Redraw();
                    return;
                }
                Plugin.Logger.LogInfo("[SFM-ACCEPT] settings: " + mod.Name + " " + e.Definition.Section + "." + e.Definition.Key + " = " + e.GetSerializedValue());
                Say(e.Definition.Key + ": " + e.GetSerializedValue() + (e.GetSerializedValue() != text.Trim() ? " (read as)" : "") + (ConfigNotes.AppliesLater(e.Description?.Description) ? " (may need a restart)" : ""));
            }
            catch (Exception ex) { Say(e.Definition.Key + ": \"" + text + "\" is not a value it takes (" + ex.Message + ")."); }
            Redraw();
        }

        private void Row(Mod mod, ConfigEntryBase e)
        {
            string desc = e.Description?.Description ?? "";
            var row = UiKit.Rect(_rows, "Setting " + e.Definition.Section + "." + e.Definition.Key);
            row.sizeDelta = new Vector2(RowW, 92);
            UiKit.Fill(row, new Color(0.16f, 0.20f, 0.30f, 0.4f));
            bool changed = Changed(e);
            var name = UiKit.Label(row, "Name", e.Definition.Key + (ConfigNotes.AppliesLater(desc) ? "  *" : "") + (changed ? "   · changed" : ""), 19, UiKit.Text);
            UiKit.Place(name.rectTransform, 18, 8, RowW - 480, 30);
            var d = UiKit.Label(row, "Desc", desc.Replace("\n", " "), 14, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(d.rectTransform, 18, 40, RowW - 480, 48);
            d.enableWordWrapping = true;
            d.overflowMode = TextOverflowModes.Ellipsis;

            const float cx = RowW - 440f;
            var t = e.SettingType;
            if (t == typeof(bool))
            {
                bool v = (bool)e.BoxedValue;
                var b = UiKit.TextButton(row, "Toggle", v ? "On" : "Off", 17, v ? UiKit.SelectFill : UiKit.KeyBack, UiKit.Text, () => Set(mod, e, !v), out _);
                UiKit.Place(b.GetComponent<RectTransform>(), cx + 160, 24, 120, 44);
            }
            else if (Options(e) != null)
            {
                Arrow(row, "Prev", "<", cx, () => Cycle(mod, e, -1));
                Value(row, Shown(e), cx + 52, 236);
                Arrow(row, "Next", ">", cx + 292, () => Cycle(mod, e, 1));
            }
            else if (Range(e, out _, out _))
            {
                Arrow(row, "Minus", "-", cx, () => StepNumber(mod, e, -1));
                Value(row, Shown(e), cx + 52, 236);
                Arrow(row, "Plus", "+", cx + 292, () => StepNumber(mod, e, 1));
            }
            else if (IsKey(e))
            {
                bool capturing = ReferenceEquals(_capturing, e);
                var b = UiKit.TextButton(row, "Key", capturing ? "Press a key..." : e.GetSerializedValue(), 17, capturing ? UiKit.Select : UiKit.KeyBack, UiKit.Text, () => StartCapture(mod, e), out _);
                UiKit.Place(b.GetComponent<RectTransform>(), cx, 24, 340, 44);
                UiKit.Frame(b.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            }
            else
            {
                var field = UiKit.TextField(row, "Text", e.GetSerializedValue(), "", 16, null, v => SetText(mod, e, v));
                UiKit.Place(field.GetComponent<RectTransform>(), cx, 24, 340, 44);
            }
            if (changed)
            {
                var def = UiKit.TextButton(row, "Default", "Default", 14, UiKit.KeyBack, UiKit.Muted, () => Set(mod, e, e.DefaultValue), out _);
                UiKit.Place(def.GetComponent<RectTransform>(), RowW - 88, 26, 76, 40);
                UiKit.Frame(def.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            }
        }

        private static void Arrow(RectTransform row, string name, string text, float x, Action click)
        {
            var b = UiKit.TextButton(row, name, text, 22, UiKit.KeyBack, UiKit.Text, click, out _);
            UiKit.Place(b.GetComponent<RectTransform>(), x, 24, 44, 44);
        }

        private static void Value(RectTransform row, string text, float x, float w)
        {
            var v = UiKit.Label(row, "Value", text, 17, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(v.rectTransform, x, 24, w, 44);
            v.overflowMode = TextOverflowModes.Ellipsis;
        }

        private static string Shown(ConfigEntryBase e)
        {
            object v = e.BoxedValue;
            if (v is float f) return f.ToString("0.###", CultureInfo.InvariantCulture);
            if (v is double db) return db.ToString("0.###", CultureInfo.InvariantCulture);
            if (v is bool b) return b ? "On" : "Off";
            return e.GetSerializedValue();
        }

        private static string[] Options(ConfigEntryBase e)
        {
            var t = e.SettingType;
            if (t.IsEnum && t.GetCustomAttribute<FlagsAttribute>() == null) return Enum.GetNames(t);
            if (e.Description?.AcceptableValues is AcceptableValueList<string> list) return list.AcceptableValues;
            return null;
        }

        private static bool Range(ConfigEntryBase e, out double min, out double max)
        {
            min = max = 0;
            switch (e.Description?.AcceptableValues)
            {
                case AcceptableValueRange<float> f: min = f.MinValue; max = f.MaxValue; return true;
                case AcceptableValueRange<int> i: min = i.MinValue; max = i.MaxValue; return true;
                case AcceptableValueRange<double> d: min = d.MinValue; max = d.MaxValue; return true;
                default: return false;
            }
        }
    }
}
