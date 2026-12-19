using System;
using Common.Scripts.UI;
using ExposureUnnoticed2.Object3D.IngameManager;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FMF.Ui
{
    /// <summary>
    /// FMF's full screen (UI plan 2026-11-27): a header with the tabs (Q / E), the tab's body, key hints at the bottom. It lives on
    /// a game panel (<c>InGameUiManager.Open</c> with the game's choice panel, its own box hidden), so the game shows the cursor,
    /// holds her input and closes it with Escape - then the Wardrobe puts back what she wore for good. Opened from FMF's entry in
    /// the TAB menu. Tabs: Wardrobe, Restraints, Placed, Links, Outfits, Settings (built); Items &amp; Toys (release 3) still to come.
    /// </summary>
    internal static class FmfScreen
    {
        public const string PanelName = "FmfScreen";
        private static readonly string[] TabNames = { "Wardrobe", "Restraints", "Placed", "Links", "Outfits", "Settings", "Items & Toys" };
        public const int LinksTab = 3;
        private static BasePanelView _view;
        private static RectTransform _root, _body;
        private static TextMeshProUGUI[] _tabLabels;
        private static UnityEngine.UI.Image[] _tabBacks;
        private static WardrobeTab _wardrobe;
        private static RestraintsTab _restraints;
        private static PlacedTab _placed;
        private static SettingsTab _settings;
        private static OutfitsTab _outfits;
        private static LinksTab _links;
        private static TextMeshProUGUI _hints;
        private static readonly string[] TabHints =
        {
            "Q / E  tab      Z / X  category      Left click · Space  preview      Right click · Enter  equip / unequip      Esc  close (discards the preview)",
            "Q / E  tab      Left click  select      Right click · Enter  equip / take off      P  lock / unlock      ← →  change setting      ↑ ↓  pick setting      V  restraint rules on / off      Esc  close",
            "Q / E  tab      Left click  select      Right click · Enter  place here / pick up      Esc  close",
            "Q / E  tab      Left click  select      Right click · Del  unhook      ← →  length (Shift: 50 cm)      ↑ ↓  pick link      K  chain / rope / leash      H  hook a new link (aim)      Esc  close",
            "Q / E  tab      Left click · Space  preview      Right click · Enter  wear the outfit      F2  rename      Del  delete (twice)      Esc  close (discards the preview)",
            "Q / E  tab      Left click  change (on / off, < >, - +, key: then press the key)      Default  back to the default      Page Up / Down  scroll      Esc  close",
        };
        private static int _tab; // remembered: the screen opens on the last tab
        private static Transform _hiddenMenu; // the TAB menu, scaled to zero while FMF covers it (the game draws it above its child
                                              // panels and resets its canvas groups' alpha; scaling leaves its logic alone)

        private static void HideMenu(bool hide)
        {
            if (hide)
            {
                var menu = ExposureUnnoticed2.ObjectUI.InGameMenu.InGameMenuView.Instance;
                if (menu == null) return;
                _hiddenMenu = menu.transform;
                if (_hiddenMenu.localScale != Vector3.zero) _hiddenMenu.localScale = Vector3.zero;
            }
            else if (_hiddenMenu != null)
            {
                _hiddenMenu.localScale = Vector3.one;
                _hiddenMenu = null;
            }
        }

        public static string Status = "closed";

        /// <summary>Is <paramref name="panel"/> FMF's screen.</summary>
        internal static bool IsView(BasePanelView panel) => panel != null && _view != null && panel.Pointer == _view.Pointer;

        public static bool IsOpen => _view != null && _view.gameObject != null && _view.gameObject.activeInHierarchy;

        /// <summary>Opens the screen on <paramref name="tab"/> (Wardrobe 0, Restraints 1, Placed 2, Links 3, Outfits 4, Settings 5).</summary>
        public static void Open(int tab)
        {
            _tab = tab;
            if (IsOpen) Show(tab);
            else Open();
        }

        public static void Open()
        {
            var ui = InGameUiManager.Instance;
            var refs = AssetReferencer.Instance;
            if (ui == null || refs == null || refs.ChooseDildoPanel == null) { Status = "the game's UI is not ready"; return; }
            _view = ui.Open(refs.ChooseDildoPanel, false);
            if (_view == null) { Status = "the game did not open the panel"; return; }
            _view.gameObject.name = PanelName;
            var title = _view.transform.Find("Contents/Title")?.GetComponent<TextMeshProUGUI>();
            if (title != null) UiKit.Font = title.font;
            for (int i = 0; i < _view.transform.childCount; i++) _view.transform.GetChild(i).gameObject.SetActive(false); // the game's box

            // Our screen: over the whole canvas layer the panel lives in, above it.
            _root = UiKit.Rect(_view.transform.parent, "FmfScreenRoot");
            _root.SetAsLastSibling();
            UiKit.Stretch(_root);
            UiKit.Fill(_root, new Color(0.03f, 0.04f, 0.06f, 0.7f), raycast: true);
            var frame = UiKit.Stretch(UiKit.Rect(_root, "Frame"), 40, 32, 40, 32);
            UiKit.Fill(frame, UiKit.Panel, raycast: true);
            UiKit.Frame(frame.gameObject, new Color(0.63f, 0.75f, 0.9f, 0.2f), 1f);

            var header = UiKit.Place(UiKit.Rect(frame, "Header"), 0, 0, 1840, 76);
            UiKit.Fill(header, UiKit.Header);
            var logo = UiKit.Label(header, "Logo", "FMF", 32, UiKit.Text);
            UiKit.Place(logo.rectTransform, 28, 0, 120, 76);
            UiKit.KeyCap(header, "Q", 160, 21);
            _tabLabels = new TextMeshProUGUI[TabNames.Length];
            _tabBacks = new UnityEngine.UI.Image[TabNames.Length];
            float x = 204;
            for (int i = 0; i < TabNames.Length; i++)
            {
                int tab = i;
                float w = 30 + TabNames[i].Length * 12.5f;
                var b = UiKit.TextButton(header, "Tab " + TabNames[i], TabNames[i], 21, new Color(0, 0, 0, 0), UiKit.Text, () => Show(tab), out _tabLabels[i]);
                UiKit.Place(b.GetComponent<RectTransform>(), x, 12, w, 52);
                _tabBacks[i] = b.GetComponent<UnityEngine.UI.Image>();
                x += w + 6;
            }
            UiKit.KeyCap(header, "E", x + 6, 21);

            _body = UiKit.Place(UiKit.Rect(frame, "Body"), 0, 76, 1840, 890);
            var hints = UiKit.Place(UiKit.Rect(frame, "Hints"), 0, 966, 1840, 50);
            UiKit.Fill(hints, new Color(0.63f, 0.75f, 0.9f, 0.06f));
            _hints = UiKit.Label(hints, "Text", "", 16, UiKit.Muted);
            UiKit.Stretch(_hints.rectTransform, 28, 0, 28, 0);

            HideMenu(true);
            Show(_tab);
            Status = "open";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: open (" + TabNames[_tab] + ")");
        }

        private static void Show(int tab)
        {
            CloseTab();
            _tab = (tab + TabNames.Length) % TabNames.Length;
            for (int i = 0; i < TabNames.Length; i++)
            {
                _tabBacks[i].color = i == _tab ? UiKit.SelectFill : new Color(0, 0, 0, 0);
                _tabLabels[i].color = i == TabNames.Length - 1 && i != _tab ? UiKit.Muted : UiKit.Text;
            }
            UiKit.Clear(_body);
            _hints.text = _tab < TabHints.Length ? TabHints[_tab] : "Q / E  tab      Esc  close";
            if (_tab == 0)
            {
                _wardrobe = new WardrobeTab();
                try { _wardrobe.Build(_body); }
                catch (Exception e) { Plugin.Fail("wardrobe", e); }
            }
            else if (_tab == 1)
            {
                _restraints = new RestraintsTab();
                try { _restraints.Build(_body); }
                catch (Exception e) { Plugin.Fail("restraints tab", e); }
            }
            else if (_tab == 2)
            {
                _placed = new PlacedTab();
                try { _placed.Build(_body); }
                catch (Exception e) { Plugin.Fail("placed tab", e); }
            }
            else if (_tab == LinksTab)
            {
                _links = new LinksTab();
                try { _links.Build(_body); }
                catch (Exception e) { Plugin.Fail("links tab", e); }
            }
            else if (_tab == 4)
            {
                _outfits = new OutfitsTab();
                try { _outfits.Build(_body); }
                catch (Exception e) { Plugin.Fail("outfits tab", e); }
            }
            else if (_tab == 5)
            {
                _settings = new SettingsTab();
                try { _settings.Build(_body); }
                catch (Exception e) { Plugin.Fail("settings tab", e); }
            }
            else
            {
                var text = UiKit.Label(_body, "Coming", "The " + TabNames[_tab] + " tab comes next.", 24, UiKit.Muted, TextAlignmentOptions.Center);
                UiKit.Stretch(text.rectTransform);
            }
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: tab " + TabNames[_tab]);
        }

        private static void CloseTab()
        {
            _wardrobe?.Close();
            _wardrobe = null;
            _restraints?.Close();
            _restraints = null;
            _placed?.Close();
            _placed = null;
            _settings?.Close();
            _settings = null;
            _outfits?.Close();
            _outfits = null;
            _links?.Close();
            _links = null;
        }

        public static void Close()
        {
            HideMenu(false);
            CloseTab();
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
            _root = null;
            if (IsOpen) _view.Close();
            _view = null;
            Status = "closed";
        }

        /// <summary>Every frame: the tab's keys; notices when the game closed the panel (Escape).</summary>
        public static void Tick()
        {
            if (Status != "open") return;
            if (!IsOpen)
            {
                HideMenu(false);
                CloseTab();
                if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
                _root = null;
                _view = null;
                Status = "closed";
                Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: closed by the game");
                return;
            }
            UiKit.TickTyping();
            HideMenu(true);
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken) // typing in a field, or a key setting being captured, gets every key
            {
                if (kb.qKey.wasPressedThisFrame) Show(_tab - 1);
                else if (kb.eKey.wasPressedThisFrame) Show(_tab + 1);
            }
            try
            {
                _wardrobe?.Tick();
                _restraints?.Tick();
                _placed?.Tick();
                _settings?.Tick();
                _outfits?.Tick();
                _links?.Tick();
            }
            catch (Exception e) { Plugin.Fail("screen tick", e); }
        }

        /// <summary>Diagnostics.</summary>
        public static string Describe() => Status + (IsOpen ? ", tab " + TabNames[_tab] + (_wardrobe != null ? ", " + _wardrobe.Status : "") + (_restraints != null ? ", " + _restraints.Status : "") + (_placed != null ? ", " + _placed.Status : "") + (_settings != null ? ", " + _settings.Status : "") + (_outfits != null ? ", " + _outfits.Status : "") + (_links != null ? ", " + _links.Status : "") : "");
    }
}
