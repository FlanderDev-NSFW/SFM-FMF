using System;
using System.Collections.Generic;
using System.Linq;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Logic;
using RestraintHub;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Placed tab (UI plan 2026-11-27, the "Placed" mockup): the placed objects on this map (distance, in use, pick up), what
    /// can be placed where she stands (each spot checked once when the tab opens and after every change - she can't move while the
    /// screen is open, and the item mods log every check), the counts on the other maps, and the selected one's details. Placing
    /// and picking up are the hub's (<see cref="Placements"/>): the object goes where its mod's <c>FindSpot</c> says, in front of her.
    /// Not yet: the mockup's placing mode (an outline to turn and confirm).
    /// </summary>
    internal sealed class PlacedTab
    {
        private const float ColW = 590f, RightX = 1280f;
        private readonly Dictionary<IntPtr, string> _rowIds = new Dictionary<IntPtr, string>();
        private readonly Dictionary<string, object> _targets = new Dictionary<string, object>();
        private readonly Dictionary<Placeable, string> _fit = new Dictionary<Placeable, string>();
        private RectTransform _here, _items;
        private TextMeshProUGUI _map, _others, _hereEmpty, _name, _sub, _state, _info, _status, _actionLabel;
        private Preview _preview;
        private object _selected; // a Placed or a Placeable
        public string Status = "-";

        public void Build(RectTransform body)
        {
            var hereTitle = UiKit.Label(body, "HereTitle", "On this map", 30, UiKit.Text);
            UiKit.Place(hereTitle.rectTransform, 26, 18, 400, 44);
            _map = UiKit.Label(body, "Map", "", 18, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_map.rectTransform, ColW + 40 - 420, 18, 420, 44);
            _here = UiKit.Place(UiKit.Rect(body, "Here"), 20, 74, ColW, 600);
            Column(_here);
            _hereEmpty = UiKit.Label(body, "HereEmpty", "Nothing placed on this map.", 19, UiKit.Muted);
            UiKit.Place(_hereEmpty.rectTransform, 26, 74, ColW, 40);
            var othersTitle = UiKit.Label(body, "OthersTitle", "Other maps", 18, UiKit.Muted);
            UiKit.Place(othersTitle.rectTransform, 26, 700, 300, 30);
            _others = UiKit.Label(body, "Others", "", 17, UiKit.Text, TextAlignmentOptions.TopLeft);
            UiKit.Place(_others.rectTransform, 26, 734, ColW, 140);
            _others.enableWordWrapping = true;

            var placeTitle = UiKit.Label(body, "PlaceTitle", "Place here", 30, UiKit.Text);
            UiKit.Place(placeTitle.rectTransform, ColW + 66, 18, 400, 44);
            _items = UiKit.Place(UiKit.Rect(body, "Items"), ColW + 60, 74, ColW, 700);
            Column(_items);
            var note = UiKit.Label(body, "PlaceNote", "Placed in front of her, where she stands now. To use a spot elsewhere, close the menu, walk there and come back.", 15, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(note.rectTransform, ColW + 66, 800, ColW - 20, 70);
            note.enableWordWrapping = true;
            var sep = UiKit.Place(UiKit.Rect(body, "Edge"), RightX - 10, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            var previewBox = UiKit.Place(UiKit.Rect(body, "PreviewBox"), RightX, 22, 540, 380);
            UiKit.Fill(previewBox, new Color(0.12f, 0.14f, 0.19f, 1f));
            _preview = Preview.Create(previewBox, Vector2.zero, new Vector2(536, 376));
            var live = UiKit.Label(previewBox, "Live", "Live preview", 15, UiKit.Muted);
            UiKit.Place(live.rectTransform, 14, 8, 200, 26);

            var detail = UiKit.Place(UiKit.Rect(body, "Detail"), RightX, 416, 540, 460);
            UiKit.Fill(detail, new Color(0.16f, 0.20f, 0.30f, 0.45f));
            _name = UiKit.Label(detail, "Name", "", 26, UiKit.Text);
            UiKit.Place(_name.rectTransform, 20, 14, 500, 40);
            _sub = UiKit.Label(detail, "Sub", "", 16, UiKit.Muted);
            UiKit.Place(_sub.rectTransform, 20, 56, 500, 26);
            _state = UiKit.Label(detail, "State", "", 17, UiKit.Text, TextAlignmentOptions.TopLeft);
            UiKit.Place(_state.rectTransform, 20, 90, 500, 56);
            _state.enableWordWrapping = true;
            _info = UiKit.Label(detail, "Info", "", 16, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_info.rectTransform, 20, 152, 500, 120);
            _info.enableWordWrapping = true;
            _status = UiKit.Label(detail, "Status", "", 16, UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(_status.rectTransform, 20, 300, 500, 80);
            _status.enableWordWrapping = true;
            var action = UiKit.TextButton(detail, "Action", "", 18, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), Act, out _actionLabel);
            UiKit.Place(action.GetComponent<RectTransform>(), 20, 392, 500, 54);

            CheckSpots();
            _selected = Hub.Places.SelectMany(p => p.Here).Cast<object>().FirstOrDefault() ?? Hub.Places.FirstOrDefault();
            Redraw();
        }

        private static void Column(RectTransform rt)
        {
            var layout = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            layout.childControlWidth = true;
            layout.spacing = 10;
        }

        // --- checks and actions ----------------------------------------------------------------------------------------------------

        /// <summary>Whether each placeable can go where she stands: null = it fits, else why not (the hub's checks, then the mod's
        /// own <c>FindSpot</c>, which does not place anything).</summary>
        private void CheckSpots()
        {
            _fit.Clear();
            foreach (var p in Hub.Places)
            {
                string why;
                if (Placements.Stage == null) why = "she is not on a map";
                else if (p.UsedAt != null || (p.InUse != null && p.InUse.Worn)) why = "she is in one now";
                else if (p.Here.Count >= Math.Max(1, p.MaxPerMap))
                    why = p.MaxPerMap <= 1 ? "there is one on this map already - pick it up first" : "this map has " + p.Here.Count + " already, the most it allows";
                else
                {
                    try
                    {
                        var spot = p.FindSpot != null ? p.FindSpot() : PlaceSpot.InFront(1f);
                        why = spot == null ? "not here" : spot.Refused;
                    }
                    catch (Exception e) { Plugin.Fail("placeable check " + p.Id, e); why = "the check failed (see the log)"; }
                }
                _fit[p] = why;
            }
        }

        /// <summary>Enter / right click / the button: pick up the selected placed one, or place the selected placeable here.</summary>
        private void Act()
        {
            if (_selected is Placed placed)
            {
                string name = placed.Item.Name;
                string why = Placements.PickUp(placed);
                Say(why == null ? "Picked up: " + name + "." : "Can't pick up the " + name + ": " + why + ".");
                if (why == null) _selected = placed.Item;
            }
            else if (_selected is Placeable p)
            {
                string why = Placements.Place(p);
                Say(why == null ? "Placed: " + p.Name + ". Close the menu and press F at it to use it." : "Can't place the " + p.Name + " here: " + why + ".");
                if (why == null) _selected = p.Here.LastOrDefault() ?? (object)p;
            }
            CheckSpots();
            Redraw();
        }

        private void Select(string key)
        {
            if (_targets.TryGetValue(key, out var t)) _selected = t;
            Redraw();
        }

        private void Say(string text)
        {
            if (_status != null) _status.text = text ?? "";
            if (!string.IsNullOrEmpty(text)) Plugin.Logger.LogInfo("[SFM-ACCEPT] placed tab: " + text);
        }

        public void Close()
        {
            _preview?.Destroy();
            _preview = null;
        }

        public void Tick()
        {
            _preview?.Tick();
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) Act();
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                string key = UiKit.IdUnder(_rowIds, mouse.position.ReadValue());
                if (key != null) { Select(key); Act(); }
            }
        }

        // --- drawing ---------------------------------------------------------------------------------------------------------------

        private void Redraw()
        {
            _rowIds.Clear();
            _targets.Clear();
            _map.text = "Map: " + MapNames.Display(Placements.Stage);
            var her = PlayerController.Instance == null ? Vector3.zero : PlayerController.Instance.transform.position;

            UiKit.Clear(_here);
            var placed = Hub.Places.SelectMany(p => p.Here).ToList();
            _hereEmpty.gameObject.SetActive(placed.Count == 0);
            for (int i = 0; i < placed.Count; i++)
            {
                var pl = placed[i];
                float d = Vector3.Distance(her, pl.Position);
                Row(_here, "placed " + i, pl, pl.Item.Name, d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m away · " + (pl.Item.UsedAt == pl ? "in use" : "empty"),
                    UiKit.Muted, pl.Item.UsedAt == pl);
            }

            UiKit.Clear(_items);
            foreach (var p in Hub.Places)
            {
                string why = _fit.TryGetValue(p, out var w) ? w : null;
                Row(_items, "item " + p.Id, p, p.Name, why == null ? "Fits here" : "Not here: " + why, why == null ? UiKit.Text : UiKit.Warn, false);
            }
            if (Hub.Places.Count == 0)
            {
                var none = UiKit.Label(_items, "None", "No placeable restraints installed.", 19, UiKit.Muted);
                none.rectTransform.sizeDelta = new Vector2(ColW, 40);
            }

            var counts = new List<string>();
            foreach (string stage in MapNames.Order)
            {
                if (stage == Placements.Stage) continue;
                int n = Placements.Store.On(stage).Count;
                counts.Add(Keep(MapNames.Display(stage) + " · " + n));
            }
            foreach (var r in Placements.Store.All)
                if (r.Stage != Placements.Stage && !MapNames.Order.Contains(r.Stage) && !counts.Exists(c => c.StartsWith(Keep(MapNames.Display(r.Stage) + " ·"))))
                    counts.Add(Keep(MapNames.Display(r.Stage) + " · " + Placements.Store.On(r.Stage).Count));
            _others.text = string.Join("      ", counts);

            Details(her);
            Status = "here " + placed.Count + ", fits " + _fit.Count(kv => kv.Value == null) + "/" + _fit.Count + ", selected " + Describe(_selected);
        }

        private void Row(RectTransform parent, string key, object target, string title, string line, Color lineColor, bool inUse)
        {
            _targets[key] = target;
            var b = UiKit.Button(parent, "Row " + key, UiKit.Card, () => Select(key));
            b.GetComponent<RectTransform>().sizeDelta = new Vector2(ColW, 84);
            _rowIds[b.gameObject.Pointer] = key;
            UiKit.Frame(b.gameObject, ReferenceEquals(target, _selected) ? UiKit.Select : inUse ? UiKit.Worn : new Color(0.63f, 0.75f, 0.9f, 0.18f), 2f);
            var name = UiKit.Label(b.transform, "Name", title, 20, UiKit.Text);
            UiKit.Place(name.rectTransform, 18, 8, ColW - 36, 34);
            var l = UiKit.Label(b.transform, "Line", line, 16, lineColor);
            UiKit.Place(l.rectTransform, 18, 44, ColW - 36, 30);
        }

        private void Details(Vector3 her)
        {
            if (_selected is Placed pl && pl.Item.Here.Contains(pl))
            {
                var p = pl.Item;
                _name.text = p.Name;
                _sub.text = "Placed on this map · " + Vector3.Distance(her, pl.Position).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " m away";
                _state.text = p.UsedAt == pl ? "She is in it." : "Empty. Walk up to it and press F to use it.";
                _info.text = Limit(p);
                _actionLabel.text = "Pick up  (right click)";
            }
            else if (_selected is Placeable item)
            {
                string why = _fit.TryGetValue(item, out var w) ? w : null;
                _name.text = item.Name;
                _sub.text = Limit(item);
                _state.text = why == null ? "Fits where she stands." : "Not here: " + why + ".";
                _state.color = why == null ? UiKit.Text : UiKit.Warn;
                _info.text = item.InUse != null ? "Once placed, walk up to it and press F to get into it" + (item.InUse.Name == item.Name ? "." : " (" + item.InUse.Name + ").") : "";
                _actionLabel.text = "Place here  (right click)";
            }
            else
            {
                _name.text = "Nothing selected";
                _sub.text = _state.text = _info.text = "";
                _actionLabel.text = "Place here  (right click)";
            }
            if (!(_selected is Placeable)) _state.color = UiKit.Text;
        }

        /// <summary>No line break inside one "Station Front · 1".</summary>
        private static string Keep(string s) => s.Replace(' ', '\u00A0');

        private static string Limit(Placeable p)
        {
            int max = Math.Max(1, p.MaxPerMap);
            return (max == 1 ? "1 per map" : "up to " + max + " per map") + " · " + p.Here.Count + " on this map";
        }

        private static string Describe(object o) => o is Placed pl ? "placed " + pl.Item.Id : o is Placeable p ? p.Id : "none";
    }
}
