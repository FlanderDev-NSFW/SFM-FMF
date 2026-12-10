using System;
using System.Collections.Generic;
using System.Linq;
using RestraintHub;
using RestraintHub.Logic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Restraints tab (UI plan 2026-11-27, the "Restraints" mockup): what is equipped ("Equipped": lock or mission state, settings),
    /// the wearables to put on with whether they can go on now, and the selected one's details - its settings (- / +, the arrow
    /// keys), lock / unlock (P) and put on (right click / Enter). The rules are the hub's own, unchanged: putting on through
    /// <see cref="HubController.Choose"/> (blocking, the item's refusal), locks through <see cref="Locking.Toggle"/> (the Handcuff
    /// Key opens and takes it off), the blocking switch (V) is the hub's config. Taking off stays struggling (F) or the key, as in
    /// the hub; placeables are the Placed tab's.
    /// </summary>
    internal sealed class RestraintsTab
    {
        private const float LeftW = 1240f, RightX = 1280f;
        private readonly Dictionary<IntPtr, string> _cardIds = new Dictionary<IntPtr, string>();
        private RectTransform _worn, _grid, _settings;
        private ScrollRect _scroll;
        private TextMeshProUGUI _wornEmpty, _blocking, _name, _holds, _state, _info, _status, _lockLabel, _putLabel;
        private Preview _preview;
        private static string _selected; // remembered while the game runs, like the screen's tab
        private string _shown;
        private int _setting;
        private float _nextCheck;
        private bool _lockDown, _toggleDown;
        public string Status = "-";

        private static IEnumerable<Wearable> Wearables => Hub.All.Where(w => w.InPanel);
        private static Wearable Get(string id) => id == null ? null : Hub.All.FirstOrDefault(w => w.Id == id);

        public void Build(RectTransform body)
        {
            var onHer = UiKit.Label(body, "EquippedTitle", "Equipped", 30, UiKit.Text);
            UiKit.Place(onHer.rectTransform, 26, 18, 300, 44);
            var block = UiKit.TextButton(body, "Blocking", "", 17, UiKit.KeyBack, UiKit.Text, ToggleBlocking, out _blocking);
            UiKit.Place(block.GetComponent<RectTransform>(), LeftW - 420, 22, 440, 40);
            UiKit.Frame(block.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);

            _worn = UiKit.Place(UiKit.Rect(body, "Worn"), 20, 74, LeftW, 262);
            var wornGrid = _worn.gameObject.AddComponent<GridLayoutGroup>();
            wornGrid.cellSize = new Vector2(298, 124);
            wornGrid.spacing = new Vector2(12, 12);
            wornGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            wornGrid.constraintCount = 4;
            _wornEmpty = UiKit.Label(body, "WornEmpty", "No restraints equipped.", 19, UiKit.Muted);
            UiKit.Place(_wornEmpty.rectTransform, 26, 74, 600, 40);

            var putOn = UiKit.Label(body, "AvailableTitle", "Available", 30, UiKit.Text);
            UiKit.Place(putOn.rectTransform, 26, 350, 200, 44);
            var putNote = UiKit.Label(body, "AvailableNote", "Restraints she can wear · placeable ones are on the Placed tab", 16, UiKit.Muted);
            UiKit.Place(putNote.rectTransform, 186, 352, 700, 44);
            var area = UiKit.Place(UiKit.Rect(body, "GridArea"), 20, 402, LeftW, 474);
            _grid = UiKit.ScrollArea(area, out _scroll);
            var grid = _grid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(196, 174);
            grid.spacing = new Vector2(12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 6;
            var pad = new RectOffset();
            pad.left = 2; pad.right = 2; pad.top = 2; pad.bottom = 2;
            grid.padding = pad;
            var sep = UiKit.Place(UiKit.Rect(body, "Edge"), RightX - 10, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            var previewBox = UiKit.Place(UiKit.Rect(body, "PreviewBox"), RightX, 22, 540, 380);
            UiKit.Fill(previewBox, new Color(0.12f, 0.14f, 0.19f, 1f));
            _preview = Preview.Create(previewBox, Vector2.zero, new Vector2(536, 376));
            var left = UiKit.TextButton(previewBox, "TurnLeft", "<", 22, UiKit.KeyBack, UiKit.Text, () => _preview?.Turn(-45f), out _);
            UiKit.Place(left.GetComponent<RectTransform>(), 12, 324, 48, 44);
            var right = UiKit.TextButton(previewBox, "TurnRight", ">", 22, UiKit.KeyBack, UiKit.Text, () => _preview?.Turn(45f), out _);
            UiKit.Place(right.GetComponent<RectTransform>(), 480, 324, 48, 44);
            var live = UiKit.Label(previewBox, "Live", "Live preview", 15, UiKit.Muted);
            UiKit.Place(live.rectTransform, 14, 8, 200, 26);

            var detail = UiKit.Place(UiKit.Rect(body, "Detail"), RightX, 416, 540, 460);
            UiKit.Fill(detail, new Color(0.16f, 0.20f, 0.30f, 0.45f));
            _name = UiKit.Label(detail, "Name", "", 26, UiKit.Text);
            UiKit.Place(_name.rectTransform, 20, 14, 340, 40);
            _holds = UiKit.Label(detail, "Holds", "", 16, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_holds.rectTransform, 300, 14, 220, 40);
            _state = UiKit.Label(detail, "State", "", 17, UiKit.Text);
            UiKit.Place(_state.rectTransform, 20, 56, 500, 28);
            _settings = UiKit.Place(UiKit.Rect(detail, "Settings"), 20, 92, 500, 130);
            _info = UiKit.Label(detail, "Info", "", 16, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_info.rectTransform, 20, 228, 500, 100);
            _info.enableWordWrapping = true;
            _status = UiKit.Label(detail, "Status", "", 16, UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(_status.rectTransform, 20, 330, 500, 52);
            _status.enableWordWrapping = true;
            var lockB = UiKit.TextButton(detail, "Lock", "", 18, UiKit.KeyBack, UiKit.Text, () => Lock(_selected), out _lockLabel);
            UiKit.Place(lockB.GetComponent<RectTransform>(), 20, 392, 240, 54);
            UiKit.Frame(lockB.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var putB = UiKit.TextButton(detail, "PutOn", "", 18, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), () => PutOn(_selected), out _putLabel);
            UiKit.Place(putB.GetComponent<RectTransform>(), 276, 392, 244, 54);

            if (Get(_selected) == null) _selected = Wearables.FirstOrDefault(w => w.Worn)?.Id ?? Wearables.FirstOrDefault()?.Id;
            Redraw();
        }

        // --- actions ---------------------------------------------------------------------------------------------------------------

        private void Select(string id)
        {
            if (id != _selected) _setting = 0;
            _selected = id;
            Redraw();
        }

        /// <summary>Right click / Enter / the button: put it on through the hub (its blocking and the item's own refusal), or take it
        /// off when it is on (<see cref="TakeOff"/>).</summary>
        private void PutOn(string id)
        {
            var w = Get(id);
            if (w == null) return;
            _selected = id;
            if (w.Worn) { TakeOff(w); return; }
            var hub = HubController.Instance;
            if (hub == null) { Say("Restraints are not available right now."); return; }
            int before = ScreenMessages.Count;
            bool on = hub.Choose(w);
            Say(ScreenMessages.Since(before) ?? (on ? "Equipped: " + w.Name : "The " + w.Name + " could not be equipped."));
            Redraw();
        }

        /// <summary>Takes an equipped restraint off (RtHub_Removed by=player) - not while it is locked (the Handcuff Key opens it) or a
        /// mission holds it.</summary>
        private void TakeOff(Wearable w)
        {
            if (Missions.StruggleLocked(w)) Say("A mission holds the " + w.Name + " - it can't be taken off now.");
            else if (Locking.IsLocked(w)) Say("The " + w.Name + " is locked - only the Handcuff Key opens it (P).");
            else
            {
                int before = ScreenMessages.Count;
                Missions.TakeOff(w, "player");
                Say(ScreenMessages.Since(before) ?? (w.Worn ? "The " + w.Name + " could not be taken off." : "Taken off: " + w.Name));
            }
            Redraw();
        }

        /// <summary>P / the button: lock it, or open it with the Handcuff Key (which takes it off) - the hub's <see cref="Locking"/>.</summary>
        private void Lock(string id)
        {
            var w = Get(id);
            if (w == null) return;
            int before = ScreenMessages.Count;
            Locking.Toggle(w);
            Say(ScreenMessages.Since(before) ?? "");
            Redraw();
        }

        private void ToggleBlocking()
        {
            bool on = !RestraintHub.Plugin.BlockEachOther.Value;
            RestraintHub.Plugin.BlockEachOther.Value = on;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] restraints: blocking " + (on ? "on" : "off"));
            Say(on ? "Restraint rules on: restraints that bind the same body part can't be combined, and they restrict her actions."
                   : "Restraint rules off: restraints may overlap and don't restrict her actions.");
            Redraw();
        }

        private void Step(int by)
        {
            var w = Get(_selected);
            var s = w != null && w.Worn && w.Settings != null && _setting < w.Settings.Count ? w.Settings[_setting] : null;
            if (s == null) return;
            try
            {
                string why = s.Set(s.Get() + by);
                if (why != null) Say(why);
                Plugin.Logger.LogInfo("[SFM-ACCEPT] restraints: " + w.Id + " " + s.Name + " = " + s.Get().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception e) { Plugin.Fail("restraint setting " + w.Id + "." + s.Name, e); }
            Redraw();
        }

        private void Say(string text)
        {
            if (_status != null) _status.text = text ?? "";
            if (!string.IsNullOrEmpty(text)) Plugin.Logger.LogInfo("[SFM-ACCEPT] restraints: " + text);
        }

        public void Close()
        {
            _preview?.Destroy();
            _preview = null;
        }

        // --- per frame -------------------------------------------------------------------------------------------------------------

        public void Tick()
        {
            _preview?.Tick();
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken)
            {
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) PutOn(_selected);
                if (kb.leftArrowKey.wasPressedThisFrame) Step(-1);
                if (kb.rightArrowKey.wasPressedThisFrame) Step(1);
                if (kb.upArrowKey.wasPressedThisFrame) { _setting = Math.Max(0, _setting - 1); Redraw(); }
                if (kb.downArrowKey.wasPressedThisFrame) { _setting++; Redraw(); }
                if (Edge(RestraintHub.Plugin.LockKey.Value, ref _lockDown)) Lock(_selected);
                if (Edge(RestraintHub.Plugin.ToggleConflictsKey.Value, ref _toggleDown)) ToggleBlocking();
            }
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                string id = UiKit.IdUnder(_cardIds, mouse.position.ReadValue());
                if (id != null) PutOn(id);
            }
            // Missions, timers and the item mods change things meanwhile: redraw when what is shown would differ.
            if (Time.unscaledTime >= _nextCheck)
            {
                _nextCheck = Time.unscaledTime + 0.25f;
                if (Shape() != _shown) Redraw();
            }
        }

        private static bool Edge(string spec, ref bool wasDown)
        {
            bool down = KeyBindings.Held(spec), pressed = down && !wasDown;
            wasDown = down;
            return pressed;
        }

        // --- drawing ---------------------------------------------------------------------------------------------------------------

        /// <summary>Everything the tab shows, as text: compared every 0.25 s.</summary>
        private string Shape()
        {
            var parts = new List<string> { _selected ?? "", _setting.ToString(), RestraintHub.Plugin.BlockEachOther.Value.ToString(), Locking.HasKey().ToString() };
            foreach (var w in Wearables) parts.Add(w.Id + (w.Worn ? "+" : "-") + StateText(w) + Note(w) + SettingsText(w));
            return string.Join("|", parts);
        }

        private void Redraw()
        {
            _shown = Shape();
            bool blocking = RestraintHub.Plugin.BlockEachOther.Value;
            _blocking.text = "Restraint rules: " + (blocking ? "On" : "Off") + "   (" + KeySpec.Short(RestraintHub.Plugin.ToggleConflictsKey.Value) + ")";
            _blocking.transform.parent.GetComponent<Image>().color = blocking ? UiKit.SelectFill : UiKit.KeyBack;

            _cardIds.Clear();
            UiKit.Clear(_worn);
            var worn = Wearables.Where(w => w.Worn).ToList();
            _wornEmpty.gameObject.SetActive(worn.Count == 0);
            foreach (var w in worn) WornCard(w);
            UiKit.Clear(_grid);
            foreach (var w in Wearables) PutOnCard(w);
            if (!Wearables.Any())
            {
                var none = UiKit.Label(_grid, "None", "No restraint mods installed.", 19, UiKit.Muted);
                none.rectTransform.sizeDelta = new Vector2(400, 40);
            }
            Details();
            Status = "equipped " + worn.Count + ", selected " + (_selected ?? "none");
        }

        private void WornCard(Wearable w)
        {
            string id = w.Id;
            var b = UiKit.Button(_worn, "Worn " + id, UiKit.Card, () => Select(id));
            _cardIds[b.gameObject.Pointer] = id;
            UiKit.Frame(b.gameObject, id == _selected ? UiKit.Select : UiKit.Worn, 2f);
            var name = UiKit.Label(b.transform, "Name", w.Name, 20, UiKit.Text);
            UiKit.Place(name.rectTransform, 14, 8, 180, 34);
            var holds = UiKit.Label(b.transform, "Holds", BindsText(w), 14, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(holds.rectTransform, 150, 8, 136, 34);
            bool locked = Locking.IsLocked(w) || Missions.StruggleLocked(w);
            var state = UiKit.Label(b.transform, "State", StateText(w), 16, locked ? UiKit.Warn : UiKit.Muted);
            UiKit.Place(state.rectTransform, 14, 46, 272, 30);
            var detail = UiKit.Label(b.transform, "Detail", SettingsText(w), 15, UiKit.Muted);
            UiKit.Place(detail.rectTransform, 14, 80, 272, 30);
        }

        private void PutOnCard(Wearable w)
        {
            string id = w.Id;
            bool worn = w.Worn;
            string note = Note(w);
            bool can = !worn && note == null;
            var b = UiKit.Button(_grid, "Card " + id, UiKit.Card, () => Select(id));
            _cardIds[b.gameObject.Pointer] = id;
            UiKit.Frame(b.gameObject, id == _selected ? UiKit.Select : worn ? UiKit.Worn : new Color(0.63f, 0.75f, 0.9f, 0.18f), 2f);
            var iconBox = UiKit.Place(UiKit.Rect(b.transform, "IconBox"), 8, 8, 180, 86);
            UiKit.Fill(iconBox, new Color(1f, 1f, 1f, 0.04f));
            var glyph = UiKit.Label(iconBox, "Glyph", (w.Holds == BodyParts.None ? "no binding" : PartsText(w)).ToUpperInvariant(), 15, UiKit.Muted, TextAlignmentOptions.Center);
            UiKit.Stretch(glyph.rectTransform, 4, 0, 4, 0);
            var name = UiKit.Label(b.transform, "Name", w.Name, 17, can || worn ? UiKit.Text : UiKit.Muted);
            UiKit.Place(name.rectTransform, 10, 98, 176, 30);
            var n = UiKit.Label(b.transform, "Note", worn ? "Equipped" : note ?? "Ready to equip", 13, worn ? UiKit.Worn : can ? UiKit.Muted : UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(n.rectTransform, 10, 128, 176, 40);
            n.enableWordWrapping = true;
        }

        private void Details()
        {
            var w = Get(_selected);
            UiKit.Clear(_settings);
            if (w == null)
            {
                _name.text = "Nothing selected";
                _holds.text = _state.text = _info.text = "";
                _lockLabel.text = "Lock  (P)";
                _putLabel.text = "Equip  (right click)";
                return;
            }
            bool worn = w.Worn;
            _name.text = w.Name;
            _holds.text = BindsText(w);
            _state.text = worn ? StateText(w) : "Not equipped · " + (Note(w) ?? "ready to equip");
            _state.color = worn && (Locking.IsLocked(w) || Missions.StruggleLocked(w)) ? UiKit.Warn : UiKit.Text;

            var settings = worn && w.Settings != null ? w.Settings : null;
            if (settings != null && settings.Count > 0)
            {
                _setting = Math.Min(_setting, settings.Count - 1);
                float y = 0;
                for (int i = 0; i < settings.Count && y < 130; i++, y += 44)
                {
                    int index = i;
                    var s = settings[i];
                    var row = UiKit.Place(UiKit.Rect(_settings, "Setting " + s.Name), 0, y, 500, 40);
                    UiKit.Fill(row, i == _setting ? UiKit.SelectSoft : new Color(0, 0, 0, 0));
                    var label = UiKit.Label(row, "Name", s.Name + "  " + Value(s), 17, UiKit.Text);
                    UiKit.Place(label.rectTransform, 10, 0, 300, 40);
                    var unit = UiKit.Label(row, "Unit", s.Unit ?? "", 13, UiKit.Muted);
                    UiKit.Place(unit.rectTransform, 210, 0, 190, 40);
                    unit.enableWordWrapping = true;
                    var minus = UiKit.TextButton(row, "Minus", "-", 22, UiKit.KeyBack, UiKit.Text, () => { _setting = index; Step(-1); }, out _);
                    UiKit.Place(minus.GetComponent<RectTransform>(), 404, 2, 44, 36);
                    var plus = UiKit.TextButton(row, "Plus", "+", 22, UiKit.KeyBack, UiKit.Text, () => { _setting = index; Step(1); }, out _);
                    UiKit.Place(plus.GetComponent<RectTransform>(), 454, 2, 44, 36);
                }
            }
            else
            {
                var none = UiKit.Label(_settings, "None", worn ? "No settings." : "Settings appear once it is equipped.", 16, UiKit.Muted);
                UiKit.Place(none.rectTransform, 0, 0, 500, 36);
            }

            var info = new List<string>();
            if (!string.IsNullOrEmpty(w.Controls)) info.Add("Controls: " + w.Controls);
            if (worn)
                info.Add(Missions.StruggleLocked(w) ? "Held by a mission: she can't struggle free." : Locking.IsLocked(w)
                    ? "Locked: only the Handcuff Key opens it" + (Locking.HasKey() ? " (she has one)." : " (she has none).")
                    : "To escape: hold F in game to struggle free (not at interaction spots).");
            _info.text = string.Join("\n", info);

            bool lockable = Locking.Lockable(w);
            _lockLabel.text = !worn || !lockable ? (lockable ? "Lock  (P)" : "Can't be locked") : Locking.IsLocked(w) ? "Unlock with key  (P)" : "Lock  (P)";
            _lockLabel.color = worn && lockable ? UiKit.Text : UiKit.Muted;
            bool held = Locking.IsLocked(w) || Missions.StruggleLocked(w);
            _putLabel.text = !worn ? "Equip  (right click)" : held ? "Locked" : "Take off  (right click)";
        }

        private static string Value(RestraintSetting s)
        {
            try { return s.Get().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); }
            catch { return "?"; }
        }

        /// <summary>"legs", "neck and arms", "in place".</summary>
        private static string PartsText(Wearable w) => Rules.Describe(w.Holds).Replace("her ", "");

        /// <summary>"binds legs" / "binds nothing".</summary>
        private static string BindsText(Wearable w) => w.Holds == BodyParts.None ? "binds nothing" : "binds " + PartsText(w);

        /// <summary>A worn one's state: mission hold, key lock or none.</summary>
        private static string StateText(Wearable w)
        {
            if (!w.Worn) return "";
            string note = Missions.Note(w.Id).Trim().Trim('[', ']');
            if (Missions.StruggleLocked(w)) return "Locked by a mission" + (note.StartsWith("locked ") ? " · " + note.Substring(7) + " left" : "");
            if (Locking.IsLocked(w)) return "Locked · Handcuff Key opens it";
            return note.Length > 0 ? "Unlocked · mission ends in " + note : "Unlocked";
        }

        private static string SettingsText(Wearable w)
        {
            if (!w.Worn || w.Settings == null || w.Settings.Count == 0) return "";
            return string.Join(", ", w.Settings.Select(s => s.Name + " " + Value(s)));
        }

        /// <summary>Why it can't be equipped now, or null when it can: "equipped", the equipped one binding the same part (with the
        /// restraint rules on), or the item's own reason (<see cref="Wearable.CanPutOn"/>).</summary>
        private static string Note(Wearable w)
        {
            if (w.Worn) return "equipped";
            if (RestraintHub.Plugin.BlockEachOther.Value)
            {
                var busy = Rules.Conflict(w.Holds, HubController.WornParts());
                if (busy != null) return "Blocked: the " + busy.Value.Label + " binds " + Rules.Describe(busy.Value.Shared);
            }
            try
            {
                string why = w.CanPutOn?.Invoke();
                if (why != null) return why;
            }
            catch { }
            return null;
        }
    }
}
