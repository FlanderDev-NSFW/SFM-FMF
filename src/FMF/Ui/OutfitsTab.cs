using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using FMF.Logic.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RestraintHub;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Outfits tab (UI plan 2026-11-27, the "Outfits" mockup): saved outfits, shared by all saves - files in
    /// <c>BepInEx/config/FMF/Outfits</c> (<see cref="Outfit"/> JSON plus the preview picture taken when it was saved; the config
    /// folder survives mod updates). "Save current" keeps what she wears for good (clothing, and restraints with their settings -
    /// never locks). Left click / Space previews an outfit's clothing (undone on closing, like the Wardrobe); right click / Enter
    /// wears it: the clothing becomes exactly the outfit's (owned items only, the game's coat rule), and, when ticked, its
    /// restraints go on through the hub with their settings. The name field renames it (F2 jumps into it). Delete asks with a
    /// second click. Not yet: cards.
    /// </summary>
    internal sealed class OutfitsTab
    {
        private const float GridW = 1240f, RightX = 1280f;
        private sealed class Saved { public string File; public Outfit Outfit; public Texture2D Picture; }

        private readonly Dictionary<IntPtr, string> _cardIds = new Dictionary<IntPtr, string>();
        private readonly List<Saved> _saved = new List<Saved>();
        private RectTransform _grid, _parts;
        private TMP_InputField _name;
        private TextMeshProUGUI _status, _wearLabel, _deleteLabel, _restraintsLabel;
        private Preview _preview;
        private static string _selected; // file path, remembered while the game runs
        private static bool _withRestraints = true;
        private string _previewing, _deleteArmed;
        private List<string> _baseline = new List<string>(); // clothing worn for good
        private HashSet<int> _ownedAtOpen = new HashSet<int>();
        private int _saveAtFrame = -1;
        public string Status = "-";

        public static string Folder => Path.Combine(Paths.ConfigPath, "FMF", "Outfits");
        private static Registry Reg => Items.Registry;

        public void Build(RectTransform body)
        {
            _ownedAtOpen = Clothes.OwnedNow();
            _baseline = WornClothing();

            var title = UiKit.Label(body, "Title", "Outfits", 30, UiKit.Text);
            UiKit.Place(title.rectTransform, 26, 18, 400, 44);
            var shared = UiKit.Label(body, "Shared", "Shared by all saves", 17, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(shared.rectTransform, GridW - 380, 18, 400, 44);
            var area = UiKit.Place(UiKit.Rect(body, "GridArea"), 20, 74, GridW, 800);
            _grid = UiKit.ScrollArea(area, out _);
            var grid = _grid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(236, 330);
            grid.spacing = new Vector2(14, 14);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            var pad = new RectOffset();
            pad.left = 2; pad.right = 2; pad.top = 2; pad.bottom = 2;
            grid.padding = pad;
            var sep = UiKit.Place(UiKit.Rect(body, "Edge"), RightX - 10, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            var previewBox = UiKit.Place(UiKit.Rect(body, "PreviewBox"), RightX, 22, 540, 300);
            UiKit.Fill(previewBox, new Color(0.12f, 0.14f, 0.19f, 1f));
            _preview = Preview.Create(previewBox, Vector2.zero, new Vector2(536, 296));
            var live = UiKit.Label(previewBox, "Live", "Live preview", 15, UiKit.Muted);
            UiKit.Place(live.rectTransform, 14, 8, 200, 26);

            var detail = UiKit.Place(UiKit.Rect(body, "Detail"), RightX, 336, 540, 540);
            UiKit.Fill(detail, new Color(0.16f, 0.20f, 0.30f, 0.45f));
            _name = UiKit.TextField(detail, "Name", "", "Outfit name", 22, null, Rename);
            UiKit.Place(_name.GetComponent<RectTransform>(), 20, 10, 500, 44);
            _parts = UiKit.Place(UiKit.Rect(detail, "Parts"), 20, 56, 500, 250);
            var partsLayout = _parts.gameObject.AddComponent<VerticalLayoutGroup>();
            partsLayout.childControlHeight = false;
            partsLayout.childForceExpandHeight = false;
            partsLayout.childControlWidth = true;
            partsLayout.spacing = 2;
            var withR = UiKit.TextButton(detail, "WithRestraints", "", 16, UiKit.KeyBack, UiKit.Text, () => { _withRestraints = !_withRestraints; Redraw(); }, out _restraintsLabel);
            UiKit.Place(withR.GetComponent<RectTransform>(), 20, 314, 500, 38);
            UiKit.Frame(withR.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var locks = UiKit.Label(detail, "Locks", "Locks are never saved in an outfit.", 14, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(locks.rectTransform, 20, 358, 500, 40);
            locks.enableWordWrapping = true;
            _status = UiKit.Label(detail, "Status", "", 15, UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(_status.rectTransform, 20, 398, 500, 56);
            _status.enableWordWrapping = true;
            var del = UiKit.TextButton(detail, "Delete", "", 16, UiKit.KeyBack, UiKit.Text, Delete, out _deleteLabel);
            UiKit.Place(del.GetComponent<RectTransform>(), 20, 464, 170, 56);
            UiKit.Frame(del.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var wear = UiKit.TextButton(detail, "Wear", "", 18, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), () => Wear(_selected), out _wearLabel);
            UiKit.Place(wear.GetComponent<RectTransform>(), 202, 464, 318, 56);

            Load();
            if (_saved.All(s => s.File != _selected)) _selected = _saved.FirstOrDefault()?.File;
            Redraw();
        }

        // --- files ---------------------------------------------------------------------------------------------------------------

        private void Load()
        {
            foreach (var s in _saved) if (s.Picture != null) UnityEngine.Object.Destroy(s.Picture);
            _saved.Clear();
            if (!Directory.Exists(Folder)) return;
            foreach (string file in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    var o = Outfit.Parse(File.ReadAllText(file), out string problem);
                    if (o == null) { Plugin.Logger.LogWarning("outfits: " + Path.GetFileName(file) + " skipped: " + problem); continue; }
                    var s = new Saved { File = file, Outfit = o };
                    string png = Path.ChangeExtension(file, ".png");
                    if (File.Exists(png))
                    {
                        var tex = new Texture2D(2, 2);
                        if (ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(File.ReadAllBytes(png)), true)) s.Picture = tex;
                        else UnityEngine.Object.Destroy(tex);
                    }
                    _saved.Add(s);
                }
                catch (Exception e) { Plugin.Logger.LogWarning("outfits: " + Path.GetFileName(file) + " skipped: " + e.Message); }
            }
            _saved.Sort((a, b) => b.Outfit.Created.CompareTo(a.Outfit.Created)); // newest first
        }

        /// <summary>"Save current": what she wears for good, written after the preview has shown it for two frames (the picture).</summary>
        private void SaveCurrent()
        {
            StopPreview();
            _saveAtFrame = Time.frameCount + 3;
            Say("Saving...");
        }

        private void WriteSave()
        {
            try
            {
                var o = new Outfit { Title = Outfit.NextTitle(_saved.Select(s => s.Outfit.Title)), Created = DateTime.UtcNow };
                foreach (string id in _baseline) o.Parts.Add(new OutfitPart { Id = id });
                foreach (var w in Hub.All.Where(w => w.InPanel && w.Worn))
                {
                    var part = new OutfitPart { Kind = OutfitPart.Restraint, Id = w.Id };
                    if (w.Settings != null)
                        foreach (var s in w.Settings)
                            try { part.Settings[s.Name] = s.Get(); } catch { }
                    o.Parts.Add(part);
                }
                Directory.CreateDirectory(Folder);
                string file = Path.Combine(Folder, Outfit.FileName(o.Title));
                File.WriteAllText(file, o.Serialize());
                var pic = _preview?.Snapshot();
                if (pic != null)
                {
                    File.WriteAllBytes(Path.ChangeExtension(file, ".png"), ImageConversion.EncodeToPNG(pic));
                    UnityEngine.Object.Destroy(pic);
                }
                Plugin.Logger.LogInfo("[SFM-ACCEPT] outfits: saved '" + o.Title + "' (" + o.Summary() + ") to " + file);
                Load();
                _selected = file;
                Say("Saved as \"" + o.Title + "\" (" + o.Summary() + ").");
            }
            catch (Exception e) { Plugin.Fail("saving an outfit", e); Say("Could not save the outfit (see the log)."); }
            Redraw();
        }

        private void Delete()
        {
            var s = Get(_selected);
            if (s == null) return;
            if (_deleteArmed != s.File) { _deleteArmed = s.File; Say("Click Delete again to delete \"" + s.Outfit.Title + "\" for good."); Redraw(); return; }
            try
            {
                StopPreview();
                File.Delete(s.File);
                string png = Path.ChangeExtension(s.File, ".png");
                if (File.Exists(png)) File.Delete(png);
                Plugin.Logger.LogInfo("[SFM-ACCEPT] outfits: deleted '" + s.Outfit.Title + "'");
                Say("Deleted \"" + s.Outfit.Title + "\".");
                _deleteArmed = null;
                Load();
                _selected = _saved.FirstOrDefault()?.File;
            }
            catch (Exception e) { Plugin.Fail("deleting an outfit", e); Say("Could not delete it (see the log)."); }
            Redraw();
        }

        private void SetName(string text)
        {
            if (_name != null && !_name.isFocused) _name.SetTextWithoutNotify(text);
        }

        /// <summary>The name field's edit ended: the outfit takes the new title and its files the matching name.</summary>
        private void Rename(string title)
        {
            var s = Get(_selected);
            if (s == null) return;
            title = (title ?? "").Trim();
            if (title.Length == 0 || title == s.Outfit.Title) { Redraw(); return; }
            string file = Path.Combine(Folder, Outfit.FileName(title));
            if (!string.Equals(file, s.File, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
            {
                Say("An outfit named \"" + title + "\" exists already.");
                Redraw();
                return;
            }
            try
            {
                string old = s.Outfit.Title;
                s.Outfit.Title = title;
                File.WriteAllText(file, s.Outfit.Serialize());
                string oldPng = Path.ChangeExtension(s.File, ".png"), newPng = Path.ChangeExtension(file, ".png");
                if (!string.Equals(file, s.File, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(oldPng)) File.Move(oldPng, newPng);
                    File.Delete(s.File);
                }
                if (_previewing == s.File) _previewing = file;
                s.File = file;
                _selected = file;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] outfits: renamed '" + old + "' to '" + title + "'");
                Say("Renamed to \"" + title + "\".");
            }
            catch (Exception e) { Plugin.Fail("renaming an outfit", e); Say("Could not rename it (see the log)."); }
            Redraw();
        }

        private Saved Get(string file) => file == null ? null : _saved.FirstOrDefault(s => s.File == file);

        // --- preview and wearing ---------------------------------------------------------------------------------------------------

        private static List<string> WornClothing() => Reg.Query(ItemKind.Clothing).Where(Clothes.IsWorn).Select(i => i.Id).ToList();

        private bool Owned(ItemDef item) => item != null && _ownedAtOpen.Contains(Clothes.Uid(item));

        /// <summary>Makes the clothing she wears exactly <paramref name="want"/> (as the Wardrobe's preview does).</summary>
        private void ApplyClothing(List<string> want)
        {
            var touched = new HashSet<string>(want, StringComparer.OrdinalIgnoreCase);
            foreach (var item in Reg.Query(ItemKind.Clothing).Where(Clothes.IsWorn)) touched.Add(item.Id);
            foreach (string id in touched)
            {
                var item = Reg.Get(id);
                if (item == null) continue;
                bool on = want.Exists(w => Logic.ItemId.Same(w, id));
                if (Clothes.IsWorn(item) == on) continue;
                Clothes.Set(item, on);
                if (!on && !Owned(item)) Clothes.Forget(item);
            }
        }

        /// <summary>Left click / Space: the outfit's clothing on her until closing (or another preview); again: back.</summary>
        private void TogglePreview(string file)
        {
            var s = Get(file);
            _selected = file;
            if (s == null) return;
            if (_previewing == file) { StopPreview(); Say(""); Redraw(); return; }
            ApplyClothing(s.Outfit.OfKind(OutfitPart.Clothing).Select(p => p.Id).Where(id => Reg.Get(id) != null).ToList());
            _previewing = file;
            Say("Preview: \"" + s.Outfit.Title + "\" (clothing only). Enter: wear it; Esc: discard.");
            Redraw();
        }

        private void StopPreview()
        {
            if (_previewing == null) return;
            ApplyClothing(_baseline);
            _previewing = null;
        }

        /// <summary>Right click / Enter / the button: wear the outfit for good.</summary>
        private void Wear(string file)
        {
            var s = Get(file);
            if (s == null) return;
            _selected = file;
            var notes = new List<string>();
            var missing = new List<string>();
            var unowned = new List<string>();
            var farFromCoat = new List<string>();
            var want = new List<string>();
            foreach (var p in s.Outfit.OfKind(OutfitPart.Clothing))
            {
                var item = Reg.Get(p.Id);
                if (item == null) { missing.Add(p.Id); continue; }
                bool wornNow = _baseline.Exists(b => Logic.ItemId.Same(b, p.Id));
                if (!wornNow && !Owned(item)) { unowned.Add(item.Name); continue; }
                if (!wornNow && Clothes.CoatRefusal(item) != null) { farFromCoat.Add(item.Name); continue; }
                want.Add(item.Id);
            }
            ApplyClothing(want);
            _baseline = WornClothing();
            _previewing = null;

            var restraintsOn = new List<string>();
            if (_withRestraints)
            {
                foreach (var p in s.Outfit.OfKind(OutfitPart.Restraint))
                {
                    var w = Hub.All.FirstOrDefault(x => x.Id == p.Id && x.InPanel);
                    if (w == null) { missing.Add(p.Id); continue; }
                    if (!w.Worn)
                    {
                        int before = ScreenMessages.Count;
                        bool on = HubController.Instance != null && HubController.Instance.Choose(w);
                        if (!on) { notes.Add(w.Name + ": " + (ScreenMessages.Since(before) ?? "not equipped")); continue; }
                    }
                    if (w.Settings != null)
                        foreach (var setting in w.Settings)
                            if (p.Settings.TryGetValue(setting.Name, out double v))
                                try { setting.Set((float)v); } catch (Exception e) { Plugin.Fail("outfit setting " + w.Id + "." + setting.Name, e); }
                    restraintsOn.Add(w.Name);
                }
            }
            string text = "Wearing \"" + s.Outfit.Title + "\"" + (restraintsOn.Count > 0 ? " with " + string.Join(", ", restraintsOn) : "") + ".";
            if (missing.Count > 0) text += " Not installed: " + string.Join(", ", missing) + ".";
            if (unowned.Count > 0) text += " Not owned: " + string.Join(", ", unowned) + ".";
            if (farFromCoat.Count > 0) text += " She must stand near her coat for: " + string.Join(", ", farFromCoat) + ".";
            if (notes.Count > 0) text += " " + string.Join(" ", notes);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] outfits: " + text);
            Say(text);
            Redraw();
        }

        private void Say(string text)
        {
            if (_status != null) _status.text = text ?? "";
        }

        public void Close()
        {
            try { StopPreview(); }
            catch (Exception e) { Plugin.Fail("outfits close", e); }
            foreach (var s in _saved) if (s.Picture != null) UnityEngine.Object.Destroy(s.Picture);
            _saved.Clear();
            _preview?.Destroy();
            _preview = null;
        }

        public void Tick()
        {
            _preview?.Tick();
            if (_saveAtFrame > 0 && Time.frameCount >= _saveAtFrame) { _saveAtFrame = -1; WriteSave(); }
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken)
            {
                if (kb.spaceKey.wasPressedThisFrame && _selected != null) TogglePreview(_selected);
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Wear(_selected);
                if (kb.deleteKey.wasPressedThisFrame) Delete();
                if (kb.f2Key.wasPressedThisFrame && Get(_selected) != null) { _name.ActivateInputField(); _name.Select(); }
            }
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                string id = UiKit.IdUnder(_cardIds, mouse.position.ReadValue());
                if (id != null && id != "save") Wear(id);
            }
        }

        // --- drawing ---------------------------------------------------------------------------------------------------------------

        private void Redraw()
        {
            UiKit.Clear(_grid);
            _cardIds.Clear();
            var add = UiKit.Button(_grid, "Card Save", UiKit.Card, SaveCurrent);
            _cardIds[add.gameObject.Pointer] = "save";
            UiKit.Frame(add.gameObject, new Color(0.63f, 0.75f, 0.9f, 0.35f), 2f);
            var plus = UiKit.Label(add.transform, "Plus", "+", 48, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(plus.rectTransform, 0, 96, 236, 64);
            plus.enableWordWrapping = false;
            plus.overflowMode = TextOverflowModes.Overflow;
            var addName = UiKit.Label(add.transform, "Name", "Save current", 20, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(addName.rectTransform, 0, 170, 236, 34);
            var addNote = UiKit.Label(add.transform, "Note", "what she wears now", 15, UiKit.Muted, TextAlignmentOptions.Center);
            UiKit.Place(addNote.rectTransform, 0, 204, 236, 28);
            foreach (var s in _saved) Card(s);

            var sel = Get(_selected);
            UiKit.Clear(_parts);
            _restraintsLabel.text = (_withRestraints ? "[x]" : "[  ]") + "  Put the restraints on too";
            if (sel == null)
            {
                SetName(_saved.Count == 0 ? "No outfits yet" : "Nothing selected");
                _name.interactable = false;
                Line(_parts, _saved.Count == 0 ? "Dress her in the Wardrobe, then \"Save current\"." : "", "", UiKit.Muted);
                _wearLabel.text = "Wear this outfit  (right click)";
                _deleteLabel.text = "Delete";
                Status = "outfits " + _saved.Count;
                return;
            }
            SetName(sel.Outfit.Title);
            _name.interactable = true;
            var clothing = sel.Outfit.OfKind(OutfitPart.Clothing).ToList();
            var restraints = sel.Outfit.OfKind(OutfitPart.Restraint).ToList();
            if (clothing.Count > 0) Line(_parts, "Wardrobe", "", UiKit.Muted);
            foreach (var p in clothing)
            {
                var item = Reg.Get(p.Id);
                if (item == null) Line(_parts, p.Id, "not installed · skipped", UiKit.Warn);
                else if (!Owned(item) && !_baseline.Exists(b => Logic.ItemId.Same(b, p.Id))) Line(_parts, item.Name, "not owned · skipped", UiKit.Warn);
                else Line(_parts, item.Name, Slots.Name(item.Slot), UiKit.Text);
            }
            if (restraints.Count > 0) Line(_parts, "Restraints", "", UiKit.Muted);
            foreach (var p in restraints)
            {
                var w = Hub.All.FirstOrDefault(x => x.Id == p.Id);
                string settings = string.Join(", ", p.Settings.Select(kv => kv.Key + " " + kv.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
                Line(_parts, w?.Name ?? p.Id, w == null ? "not installed · skipped" : settings, w == null ? UiKit.Warn : _withRestraints ? UiKit.Text : UiKit.Muted);
            }
            if (clothing.Count + restraints.Count == 0) Line(_parts, "Nothing in it.", "", UiKit.Muted);
            _wearLabel.text = "Wear this outfit  (right click)";
            _deleteLabel.text = _deleteArmed == sel.File ? "Delete for good" : "Delete";
            Status = "outfits " + _saved.Count + ", selected " + sel.Outfit.Title + (_previewing != null ? ", previewing" : "");
        }

        private void Card(Saved s)
        {
            string file = s.File;
            var b = UiKit.Button(_grid, "Card " + s.Outfit.Title, UiKit.Card, () => TogglePreview(file));
            _cardIds[b.gameObject.Pointer] = file;
            UiKit.Frame(b.gameObject, file == _selected ? UiKit.Select : file == _previewing ? new Color(0.44f, 0.70f, 0.88f, 1f) : new Color(0.63f, 0.75f, 0.9f, 0.18f), 2f);
            var box = UiKit.Place(UiKit.Rect(b.transform, "PictureBox"), 8, 8, 220, 238);
            UiKit.Fill(box, new Color(0.12f, 0.14f, 0.19f, 1f));
            if (s.Picture != null)
            {
                var raw = UiKit.Rect(box, "Picture").gameObject.AddComponent<RawImage>();
                raw.texture = s.Picture;
                raw.raycastTarget = false;
                // the saved picture is the 536 x 296 preview: show its middle part, her, at the card's shape
                raw.uvRect = new Rect(0.29f, 0f, 0.42f, 1f);
                UiKit.Stretch(raw.rectTransform);
            }
            if (file == _previewing)
            {
                var tag = UiKit.Place(UiKit.Rect(box, "Badge"), 220 - 80, 6, 74, 24);
                UiKit.Fill(tag, new Color(0.44f, 0.70f, 0.88f, 1f));
                var tl = UiKit.Label(tag, "Text", "Preview", 13, new Color(0.06f, 0.06f, 0.08f, 1f), TextAlignmentOptions.Center);
                UiKit.Stretch(tl.rectTransform);
            }
            var name = UiKit.Label(b.transform, "Name", s.Outfit.Title, 19, UiKit.Text);
            UiKit.Place(name.rectTransform, 12, 252, 212, 34);
            int missing = s.Outfit.Parts.Count(p => p.Kind == OutfitPart.Clothing ? Reg.Get(p.Id) == null : Hub.All.All(w => w.Id != p.Id));
            var note = UiKit.Label(b.transform, "Note", s.Outfit.Summary() + (missing > 0 ? " · " + missing + " missing" : ""), 14, missing > 0 ? UiKit.Warn : UiKit.Muted);
            UiKit.Place(note.rectTransform, 12, 288, 212, 28);
        }

        private static void Line(RectTransform parent, string left, string right, Color color)
        {
            var row = UiKit.Rect(parent, "Line " + left);
            row.sizeDelta = new Vector2(500, 26);
            var l = UiKit.Label(row, "Left", left, 16, color);
            UiKit.Place(l.rectTransform, 0, 0, 300, 26);
            var r = UiKit.Label(row, "Right", right, 14, color == UiKit.Text ? UiKit.Muted : color, TextAlignmentOptions.MidlineRight);
            UiKit.Place(r.rectTransform, 260, 0, 240, 26);
        }
    }
}
