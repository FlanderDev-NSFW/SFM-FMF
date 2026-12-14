using System;
using System.Collections.Generic;
using System.Linq;
using FMF.Clothing;
using FMF.Logic.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Wardrobe tab (UI plan 2026-11-27): categories by body slot (default) or by set on the left, the items as cards in a
    /// scrolling grid, the live preview and the selected item's details on the right.
    /// <list type="bullet">
    /// <item>Left click (or Space): preview - the item goes on (or off) for real while the screen is open; Escape (closing) puts back
    /// what she wore. Several previews build a try-on with its change list (<see cref="TryOn"/>).</item>
    /// <item>Right click (or Enter on the selected item): wear / take off for good. Enter with previews: wear them all. Unowned items
    /// can be previewed but not worn (bought in the PC Online Shop). The game's coat rule holds for wearing (<see cref="CoatRule"/>:
    /// covering clothes only near her dropped coat, with its message); previews are free, they are undone on closing.</item>
    /// <item>Z / X: previous / next category.</item>
    /// </list>
    /// Game parts and FMF items alike, through <see cref="Clothes"/>.
    /// </summary>
    internal sealed class WardrobeTab
    {
        private const float GridX = 300f, GridW = 960f, RightX = 1280f;
        private readonly Dictionary<IntPtr, string> _cardIds = new Dictionary<IntPtr, string>();
        private RectTransform _rail, _grid;
        private ScrollRect _scroll;
        private Button _wearSet;
        private TextMeshProUGUI _title, _count, _name, _slot, _source, _effect, _covers, _owned, _changes, _status, _wearLabel, _modeSlot, _modeSet;
        private Preview _preview;
        private bool _bySet;
        private string _category = "Equipped", _selected;
        private static string _search = ""; // remembered while the game runs
        private TMPro.TMP_InputField _searchField;
        private List<string> _baseline = new List<string>();
        private TryOn _try;
        private HashSet<int> _ownedAtOpen = new HashSet<int>(); // what the game counted as owned when the screen opened
        public string Status = "-";

        /// <summary>Owned as it was when the screen opened (a preview puts a key in the game's table; that does not make it owned).</summary>
        private bool Owned(ItemDef item) => item != null && _ownedAtOpen.Contains(Clothes.Uid(item));

        private static Registry Reg => Items.Registry;

        public void Build(RectTransform body)
        {
            _ownedAtOpen = Clothes.OwnedNow();
            _baseline = Reg.Query(ItemKind.Clothing).Where(Clothes.IsWorn).Select(i => i.Id).ToList();
            _try = new TryOn(Reg, _baseline);

            // Left: slot / set switch and the categories.
            var mode = UiKit.Place(UiKit.Rect(body, "Mode"), 20, 22, 260, 42);
            UiKit.Fill(mode, new Color(0.34f, 0.38f, 0.48f, 1f));
            UiKit.TextButton(mode, "BySlot", "By slot", 18, UiKit.KeyBack, UiKit.Text, () => SetMode(false), out _modeSlot);
            UiKit.Place(_modeSlot.transform.parent.GetComponent<RectTransform>(), 1, 1, 129, 40);
            UiKit.TextButton(mode, "BySet", "By set", 18, UiKit.KeyBack, UiKit.Text, () => SetMode(true), out _modeSet);
            UiKit.Place(_modeSet.transform.parent.GetComponent<RectTransform>(), 130, 1, 129, 40);
            UiKit.KeyCap(body, "Z", 20, 76, 28);
            var catHint = UiKit.Label(body, "CatHint", "category", 15, UiKit.Muted);
            UiKit.Place(catHint.rectTransform, 56, 76, 120, 28);
            UiKit.KeyCap(body, "X", 150, 76, 28);
            _rail = UiKit.Place(UiKit.Rect(body, "Rail"), 0, 120, 300, 760);
            var railLayout = _rail.gameObject.AddComponent<VerticalLayoutGroup>();
            railLayout.childControlHeight = false;
            railLayout.childForceExpandHeight = false;
            railLayout.childControlWidth = true;
            railLayout.spacing = 2;
            var sep = UiKit.Place(UiKit.Rect(body, "RailEdge"), 299, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            // Middle: the category's title and the grid.
            _title = UiKit.Label(body, "Title", "", 30, UiKit.Text);
            UiKit.Place(_title.rectTransform, GridX + 26, 18, 330, 44);
            _title.enableAutoSizing = true;
            _title.fontSizeMin = 20;
            _title.fontSizeMax = 30;
            _searchField = UiKit.TextField(body, "Search", _search, "Search all clothing", 17, v => { _search = v.Trim(); _scroll.verticalNormalizedPosition = 1f; Refresh(); }, null);
            UiKit.Place(_searchField.GetComponent<RectTransform>(), GridX + 362, 20, 290, 42);
            _wearSet = UiKit.TextButton(body, "WearSet", "Wear the whole set", 16, UiKit.KeyBack, UiKit.Text, WearSet, out _);
            UiKit.Place(_wearSet.GetComponent<RectTransform>(), GridX + 662, 20, 180, 42);
            UiKit.Frame(_wearSet.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            _count = UiKit.Label(body, "Count", "", 18, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_count.rectTransform, GridX + GridW - 116, 18, 90, 44);
            var area = UiKit.Place(UiKit.Rect(body, "GridArea"), GridX + 20, 74, GridW - 40, 800);
            _grid = UiKit.ScrollArea(area, out _scroll);
            var grid = _grid.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(170, 214);
            grid.spacing = new Vector2(12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            var pad = new RectOffset();
            pad.left = 2; pad.right = 2; pad.top = 2; pad.bottom = 2;
            grid.padding = pad;

            // Right: the preview and the details.
            var previewBox = UiKit.Place(UiKit.Rect(body, "PreviewBox"), RightX, 22, 540, 460);
            UiKit.Fill(previewBox, new Color(0.12f, 0.14f, 0.19f, 1f));
            _preview = Preview.Create(previewBox, Vector2.zero, new Vector2(536, 456));
            var left = UiKit.TextButton(previewBox, "TurnLeft", "<", 22, UiKit.KeyBack, UiKit.Text, () => _preview?.Turn(-45f), out _);
            UiKit.Place(left.GetComponent<RectTransform>(), 12, 404, 48, 44);
            var right = UiKit.TextButton(previewBox, "TurnRight", ">", 22, UiKit.KeyBack, UiKit.Text, () => _preview?.Turn(45f), out _);
            UiKit.Place(right.GetComponent<RectTransform>(), 480, 404, 48, 44);
            var live = UiKit.Label(previewBox, "Live", "Live preview", 15, UiKit.Muted);
            UiKit.Place(live.rectTransform, 14, 8, 200, 26);

            var detail = UiKit.Place(UiKit.Rect(body, "Detail"), RightX, 496, 540, 380);
            UiKit.Fill(detail, new Color(0.16f, 0.20f, 0.30f, 0.45f));
            _name = UiKit.Label(detail, "Name", "", 26, UiKit.Text);
            UiKit.Place(_name.rectTransform, 20, 14, 380, 40);
            _slot = UiKit.Label(detail, "Slot", "", 16, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_slot.rectTransform, 360, 14, 160, 40);
            _source = UiKit.Label(detail, "Source", "", 16, UiKit.Muted);
            UiKit.Place(_source.rectTransform, 20, 54, 500, 26);
            _effect = UiKit.Label(detail, "Effect", "", 17, UiKit.Text);
            UiKit.Place(_effect.rectTransform, 20, 88, 500, 26);
            _covers = UiKit.Label(detail, "Covers", "", 17, UiKit.Text);
            UiKit.Place(_covers.rectTransform, 20, 116, 500, 26);
            _owned = UiKit.Label(detail, "Owned", "", 17, UiKit.Text);
            UiKit.Place(_owned.rectTransform, 20, 144, 500, 26);
            _changes = UiKit.Label(detail, "Changes", "", 16, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_changes.rectTransform, 20, 176, 500, 74);
            _status = UiKit.Label(detail, "Status", "", 16, UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(_status.rectTransform, 20, 250, 500, 48);
            _status.enableWordWrapping = true;
            var preview = UiKit.TextButton(detail, "Preview", "Preview  (left click)", 18, UiKit.KeyBack, UiKit.Text, () => { if (_selected != null) Toggle(_selected); }, out _);
            UiKit.Place(preview.GetComponent<RectTransform>(), 20, 306, 240, 54);
            UiKit.Frame(preview.gameObject, new Color(0.34f, 0.38f, 0.48f, 1f), 1f);
            var wear = UiKit.TextButton(detail, "Equip", "Equip  (right click)", 18, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), () => { if (_selected != null) Commit(_selected); }, out _wearLabel);
            UiKit.Place(wear.GetComponent<RectTransform>(), 276, 306, 244, 54);

            Refresh();
        }

        private void SetMode(bool bySet)
        {
            _bySet = bySet;
            _category = bySet ? Reg.Sets(ItemKind.Clothing).Select(kv => kv.Key).FirstOrDefault() ?? "" : "Equipped";
            Refresh();
        }

        private List<string> Categories()
        {
            if (_bySet) return Reg.Sets(ItemKind.Clothing).Select(kv => kv.Key).ToList();
            var list = new List<string> { "Equipped" };
            list.AddRange(Slots.Order.Select(Slots.Name));
            return list;
        }

        /// <summary>The grid's items: the search's results while there is a search, else the category's.</summary>
        private List<ItemDef> Shown() => _search.Length > 0 ? Reg.Query(ItemKind.Clothing, text: _search) : ItemsOf(_category); // every word in the name or the set

        private List<ItemDef> ItemsOf(string category)
        {
            if (!_bySet && category == "Equipped")
            {
                var result = _try.Result();
                return Reg.Query(ItemKind.Clothing).Where(i => result.Exists(r => Logic.ItemId.Same(r, i.Id))).ToList();
            }
            if (_bySet) return Reg.Query(ItemKind.Clothing, set: category);
            return Slots.TryParse(category, out var slot) ? Reg.Query(ItemKind.Clothing, slot) : new List<ItemDef>();
        }

        /// <summary>A category chosen: the search ends (the field emptied).</summary>
        private void ClearSearch()
        {
            if (_search.Length == 0) return;
            _search = "";
            if (_searchField != null) _searchField.SetTextWithoutNotify("");
        }

        private void Step(int by)
        {
            ClearSearch();
            var cats = Categories();
            if (cats.Count == 0) return;
            int i = Math.Max(0, cats.IndexOf(_category));
            _category = cats[(i + by + cats.Count) % cats.Count];
            _scroll.verticalNormalizedPosition = 1f;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] wardrobe: category " + _category);
            Refresh();
        }

        // --- previews and wearing ------------------------------------------------------------------------------------------------

        /// <summary>Left click: select it and add it to the try-on (or take it out again).</summary>
        private void Toggle(string id)
        {
            _selected = id;
            _try.Toggle(id);
            Apply();
            Refresh();
        }

        /// <summary>Right click: wear it (or take it off) for good.</summary>
        private void Commit(string id)
        {
            _selected = id;
            var item = Reg.Get(id);
            bool wearing = _baseline.Exists(b => Logic.ItemId.Same(b, id));
            if (!wearing && !Owned(item))
            {
                Say(item.Name + ": " + Unowned(item));
                Refresh();
                return;
            }
            string coat = wearing ? null : Clothes.CoatRefusal(item);
            if (coat != null)
            {
                Say(coat);
                Refresh();
                return;
            }
            var t = new TryOn(Reg, _baseline);
            t.Toggle(id);
            _baseline = t.Result();
            var rest = _try.Clicked.Where(c => !Logic.ItemId.Same(c, id)).ToList();
            _try = new TryOn(Reg, _baseline);
            foreach (string c in rest) _try.Toggle(c);
            Apply();
            Say((wearing ? "Unequipped: " : "Equipped: ") + item.Name);
            Refresh();
        }

        /// <summary>"Wear the whole set" (By set): every owned piece of the chosen set goes on for good, through the same rules as a
        /// right click (one piece per slot - the try-on decides; the coat rule). Unowned pieces are named.</summary>
        private void WearSet()
        {
            if (!_bySet || _search.Length > 0) return;
            var t = new TryOn(Reg, _baseline);
            var skipped = new List<string>();
            var farFromCoat = new List<string>();
            int added = 0;
            foreach (var item in Reg.Query(ItemKind.Clothing, set: _category))
            {
                if (_baseline.Exists(b => Logic.ItemId.Same(b, item.Id))) continue;
                if (!Owned(item)) { skipped.Add(item.Name); continue; }
                if (Clothes.CoatRefusal(item) != null) { farFromCoat.Add(item.Name); continue; }
                if (!t.Result().Exists(r => Logic.ItemId.Same(r, item.Id))) t.Toggle(item.Id);
                added++;
            }
            _baseline = t.Result();
            _try = new TryOn(Reg, _baseline);
            Apply();
            var notes = new List<string>();
            if (skipped.Count > 0) notes.Add("Not owned: " + string.Join(", ", skipped));
            if (farFromCoat.Count > 0) notes.Add("She must stand near her coat for: " + string.Join(", ", farFromCoat));
            Say((added == 0 ? "Nothing more of " + _category + " to put on." : "Wearing the set " + _category + ".") + (notes.Count == 0 ? "" : " " + string.Join(". ", notes) + "."));
            Refresh();
        }

        /// <summary>Enter: wear every previewed change (unowned items, and covering items away from the coat, are left out, said so).</summary>
        private void CommitAll()
        {
            if (_try.IsEmpty) { if (_selected != null) Commit(_selected); return; }
            var skipped = new List<string>();
            var farFromCoat = new List<string>();
            var result = new List<string>();
            foreach (string id in _try.Result())
            {
                bool before = _baseline.Exists(b => Logic.ItemId.Same(b, id));
                var item = Reg.Get(id);
                if (!before && !Owned(item)) { skipped.Add(item?.Name ?? id); continue; }
                string coat = before ? null : Clothes.CoatRefusal(item);
                if (coat != null) { farFromCoat.Add(item.Name); continue; }
                result.Add(id);
            }
            _baseline = result;
            _try = new TryOn(Reg, _baseline);
            Apply();
            var notes = new List<string>();
            if (skipped.Count > 0) notes.Add("Skipped (not owned): " + string.Join(", ", skipped));
            if (farFromCoat.Count > 0) notes.Add("Skipped (she must stand near her coat): " + string.Join(", ", farFromCoat));
            Say(notes.Count == 0 ? "Equipped the preview." : "Equipped the preview. " + string.Join(". ", notes) + ".");
            Refresh();
        }

        /// <summary>Makes the game's state what the try-on says (only the items that differ change).</summary>
        private void Apply()
        {
            var want = _try.Result();
            var touched = new HashSet<string>(want, StringComparer.OrdinalIgnoreCase);
            foreach (string b in _baseline) touched.Add(b);
            foreach (var item in Reg.Query(ItemKind.Clothing).Where(Clothes.IsWorn)) touched.Add(item.Id);
            foreach (string id in touched)
            {
                var item = Reg.Get(id);
                if (item == null) continue;
                bool on = want.Exists(w => Logic.ItemId.Same(w, id));
                if (Clothes.IsWorn(item) == on) continue;
                string why = Clothes.Set(item, on);
                if (why != null) Say(item.Name + ": " + why);
                if (!on && !Owned(item)) Clothes.Forget(item); // a preview of an unowned part leaves no key behind
            }
            Status = "equipped " + _baseline.Count + ", previews " + _try.Clicked.Count;
        }

        /// <summary>Closing: put back what she wears for good (the previews go).</summary>
        public void Close()
        {
            try
            {
                _try = new TryOn(Reg, _baseline);
                Apply();
            }
            catch (Exception e) { Plugin.Fail("wardrobe close", e); }
            _preview?.Destroy();
            _preview = null;
        }

        private static string Unowned(ItemDef item) =>
            "Not owned" + (item.Price > 0 ? ": buy it in the PC Online Shop for " + item.Price + " RP" + (item.Rank > 0 ? " (rank " + item.Rank + ")" : "") : "");

        private void Say(string text)
        {
            if (_status != null) _status.text = text;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] wardrobe: " + text);
        }

        // --- per frame -------------------------------------------------------------------------------------------------------------

        public void Tick()
        {
            _preview?.Tick();
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken)
            {
                if (kb.zKey.wasPressedThisFrame) Step(-1);
                if (kb.xKey.wasPressedThisFrame) Step(1);
                if (kb.spaceKey.wasPressedThisFrame && _selected != null) Toggle(_selected);
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) CommitAll();
            }
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                string id = UiKit.IdUnder(_cardIds, mouse.position.ReadValue());
                if (id != null) Commit(id);
            }
        }

        // --- drawing ---------------------------------------------------------------------------------------------------------------

        private void Refresh()
        {
            SetModeLook();
            var cats = Categories();
            if (!cats.Contains(_category)) _category = cats.FirstOrDefault() ?? "";
            UiKit.Clear(_rail);
            // By set: the game's sets first, then the packs' and mods' (Registry.Sets), each under a heading.
            var gameSets = _bySet ? new HashSet<string>(Reg.Query(ItemKind.Clothing).Where(i => i.Source == ItemSource.Game).Select(i => i.Set ?? ""), StringComparer.OrdinalIgnoreCase) : null;
            bool headings = _bySet && cats.Any(gameSets.Contains) && cats.Any(c => !gameSets.Contains(c));
            const float HeadingH = 28f;
            float rowH = Math.Min(46f, (760f - (headings ? 2f * (HeadingH + 2f) : 0f) - 2f * (cats.Count - 1)) / Math.Max(cats.Count, 1));
            bool? lastGame = null;
            foreach (string c in cats)
            {
                string cat = c;
                if (headings && lastGame != gameSets.Contains(cat))
                {
                    lastGame = gameSets.Contains(cat);
                    var head = UiKit.Label(_rail, "Group " + (lastGame.Value ? "Game" : "Mods"), lastGame.Value ? "GAME" : "PACKS & MODS", 13, UiKit.Muted);
                    head.rectTransform.sizeDelta = new Vector2(300, HeadingH);
                    head.margin = new Vector4(22, 6, 0, 0);
                }
                int n = ItemsOf(cat).Count;
                bool on = cat == _category && _search.Length == 0;
                var b = UiKit.RailButton(_rail, "Cat " + cat, on, () => { _category = cat; ClearSearch(); _scroll.verticalNormalizedPosition = 1f; Refresh(); });
                b.GetComponent<RectTransform>().sizeDelta = new Vector2(300, rowH);
                var label = UiKit.Label(b.transform, "Name", cat, cats.Count > 16 ? 16 : 19, UiKit.Text);
                UiKit.Stretch(label.rectTransform, 22, 0, 60, 0);
                var count = UiKit.Label(b.transform, "Count", n > 0 ? n.ToString() : "", 15, on ? UiKit.Text : UiKit.Muted, TextAlignmentOptions.MidlineRight);
                UiKit.Stretch(count.rectTransform, 200, 0, 20, 0);
            }

            var items = Shown();
            if (_wearSet != null) _wearSet.gameObject.SetActive(_bySet && _search.Length == 0 && items.Count > 1);
            _title.text = _search.Length > 0 ? "Search results" : _category;
            _count.text = items.Count + (items.Count == 1 ? " item" : " items");
            UiKit.Clear(_grid);
            _cardIds.Clear();
            var result = _try.Result();
            foreach (var item in items) Card(item, result);
            Details(result);
        }

        private void SetModeLook()
        {
            if (_modeSlot == null) return;
            _modeSlot.transform.parent.GetComponent<Image>().color = _bySet ? UiKit.KeyBack : UiKit.SelectFill;
            _modeSet.transform.parent.GetComponent<Image>().color = _bySet ? UiKit.SelectFill : UiKit.KeyBack;
        }

        private void Card(ItemDef item, List<string> result)
        {
            string id = item.Id;
            bool worn = _baseline.Exists(b => Logic.ItemId.Same(b, id));
            bool trying = _try.Clicked.Any(c => Logic.ItemId.Same(c, id));
            bool owned = worn || Owned(item);
            var b = UiKit.Button(_grid, "Card " + id.Replace('/', '.'), UiKit.Card, () => Toggle(id));
            _cardIds[b.gameObject.Pointer] = id;
            var frameColor = Logic.ItemId.Same(id, _selected) ? UiKit.Select : trying ? new Color(0.44f, 0.70f, 0.88f, 1f) : worn ? UiKit.Worn : new Color(0.63f, 0.75f, 0.9f, 0.18f);
            UiKit.Frame(b.gameObject, frameColor, 2f);

            var iconBox = UiKit.Place(UiKit.Rect(b.transform, "IconBox"), 8, 8, 154, 132);
            UiKit.Fill(iconBox, new Color(1f, 1f, 1f, 0.04f));
            var icon = IconFor(item);
            if (icon != null)
            {
                var back = UiKit.Rect(iconBox, "Backdrop").gameObject.AddComponent<RawImage>();
                back.texture = Icons.Backdrop;
                back.raycastTarget = false;
                UiKit.Stretch(back.rectTransform, 4, 0, 4, 0);
                var raw = UiKit.Rect(iconBox, "Icon").gameObject.AddComponent<RawImage>();
                raw.texture = icon;
                raw.raycastTarget = false;
                UiKit.Stretch(raw.rectTransform, 11, 0, 11, 0);
            }
            else
            {
                var glyph = UiKit.Label(iconBox, "Glyph", Slots.Name(item.Slot).ToUpperInvariant(), 15, UiKit.Muted, TextAlignmentOptions.Center);
                UiKit.Stretch(glyph.rectTransform, 4, 0, 4, 0);
            }
            string badge = trying ? (result.Exists(r => Logic.ItemId.Same(r, id)) ? "Preview" : "Preview: off") : worn ? "Equipped" : !owned ? (item.Price > 0 ? item.Price + " RP" : "Not owned") : null;
            if (badge != null)
            {
                var tag = UiKit.Place(UiKit.Rect(iconBox, "Badge"), 154 - 8 - (14 + badge.Length * 8.5f), 6, 14 + badge.Length * 8.5f, 24);
                UiKit.Fill(tag, trying ? new Color(0.44f, 0.70f, 0.88f, 1f) : worn ? UiKit.Worn : new Color(0.08f, 0.10f, 0.15f, 0.9f));
                var tl = UiKit.Label(tag, "Text", badge, 13, worn || trying ? new Color(0.06f, 0.06f, 0.08f, 1f) : UiKit.Warn, TextAlignmentOptions.Center);
                UiKit.Stretch(tl.rectTransform);
            }
            var name = UiKit.Label(b.transform, "Name", item.Name, 17, owned ? UiKit.Text : UiKit.Muted);
            UiKit.Place(name.rectTransform, 10, 144, 152, 40);
            name.enableWordWrapping = true;
            var src = UiKit.Label(b.transform, "Source", SourceText(item), 13, UiKit.Muted);
            UiKit.Place(src.rectTransform, 10, 184, 152, 22);
        }

        private void Details(List<string> result)
        {
            var item = _selected != null ? Reg.Get(_selected) : null;
            if (item == null)
            {
                _name.text = "Nothing selected";
                _slot.text = _source.text = _effect.text = _covers.text = _owned.text = "";
                _wearLabel.text = "Equip  (right click)";
            }
            else
            {
                bool worn = _baseline.Exists(b => Logic.ItemId.Same(b, item.Id));
                _name.text = item.Name;
                _slot.text = Slots.Name(item.Slot);
                _source.text = SourceText(item) + (string.IsNullOrEmpty(item.Set) ? "" : " · " + item.Set);
                _effect.text = "Effect: " + (item.StrangeBonus != 0 ? "Detection Risk +" + item.StrangeBonus + "%" : "none");
                _covers.text = "Covers: " + Logic.Coverage.Describe(item.Covers);
                _owned.text = worn || Owned(item) ? "Owned" : Unowned(item);
                _owned.color = worn || Owned(item) ? UiKit.Text : UiKit.Warn;
                _wearLabel.text = worn ? "Unequip  (right click)" : "Equip  (right click)";
            }
            var changes = _try.Changes();
            _changes.text = changes.Count == 0 ? "" : "Preview: " + string.Join(", ", changes.Select(c => (c.On ? "+ " : "- ") + (Reg.Get(c.Id)?.Name ?? c.Id))) + "   (Enter: equip all, Esc: discard)";
        }

        private static string SourceText(ItemDef item) =>
            item.Source == ItemSource.Game ? "Game" : item.Id.StartsWith("cl/", StringComparison.OrdinalIgnoreCase) ? "Cosplay Loader pack" : "FMF pack";

        private static Texture2D IconFor(ItemDef item)
        {
            if (item.Source == ItemSource.Game) { var game = item; return Icons.Get(game.Id, null, () => GamePartIcons.Subject(game)); } // baked from her body's part
            foreach (var o in ClLegacy.Registered)
                if (Logic.ItemId.Same(o.ItemId, item.Id)) return Icons.Get(o.ItemId, GlbDrawing.GlbPath(o), () => GlbDrawing.IconSubject(o, GlbDrawing.HerBones()));
            foreach (var p in PackLoader.Loaded)
                if (Logic.ItemId.Same(p.Def.Id, item.Id))
                {
                    var pi = p;
                    return Icons.Get(pi.Def.Id, pi.ModelPath, () => GlbDrawing.IconSubject(pi, GlbDrawing.HerBones()));
                }
            return null;
        }
    }
}
