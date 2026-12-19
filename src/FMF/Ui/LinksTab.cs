using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Links;
using FMF.Logic.Links;
using RestraintHub;
using LinkKind = FMF.Logic.Links.LinkKind;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// The Links tab (docs/plans/FMF-Connectors.md; the user, 2026-12-19: links are never locked - she is freed here, and "that menu
    /// needs lots of thought"). Three columns:
    /// <list type="bullet">
    /// <item><b>Links</b> - every link (and those waiting after a load): its two ends, kind, length and what it does now (holds her
    /// here / loose / pulls a breast). "Hook a new link" starts the aiming mode (<see cref="LinkMode"/>); "Unhook all".</item>
    /// <item><b>Connection points</b> - on her, and around her (nearest first, 15 m): each with how many links it holds. Two clicks
    /// hook two points directly (without aiming): the first is marked, the second hooks.</item>
    /// <item><b>The selected link</b> - kind (chain / rope / leash), length (- / +, ← / →; Shift 50 cm), its ends' distance now and
    /// what that means, Unhook. A selected point instead: what it is and its links.</item>
    /// </list>
    /// </summary>
    internal sealed class LinksTab
    {
        private const float ColW = 600f, MidX = 640f, RightX = 1280f, Around = 15f;
        private readonly Dictionary<IntPtr, string> _rowIds = new Dictionary<IntPtr, string>();
        private RectTransform _links, _points;
        private TextMeshProUGUI _count, _linksEmpty, _name, _sub, _now, _does, _status, _lengthLabel, _actionLabel, _pointsNote;
        private RectTransform _kindRow, _lengthRow;
        private readonly TextMeshProUGUI[] _kindLabels = new TextMeshProUGUI[3];
        private readonly Image[] _kindBacks = new Image[3];
        private Button _action;
        private string _selLink;   // "a|b"
        private string _selPoint;  // a connector key
        private string _firstPoint; // two-click hooking: the first end
        private float _nextLive;
        private readonly List<LinkData> _shown = new List<LinkData>();
        public string Status = "-";

        public void Build(RectTransform body)
        {
            var title = UiKit.Label(body, "LinksTitle", "Links", 30, UiKit.Text);
            UiKit.Place(title.rectTransform, 26, 18, 300, 44);
            _count = UiKit.Label(body, "Count", "", 18, UiKit.Muted, TextAlignmentOptions.MidlineRight);
            UiKit.Place(_count.rectTransform, ColW + 20 - 300, 18, 300, 44);
            _links = UiKit.Place(UiKit.Rect(body, "Links"), 20, 74, ColW, 640);
            Column(_links);
            _linksEmpty = UiKit.Label(body, "LinksEmpty", "No links. Hook one by aiming at two connection points (\"Hook a new link\"), or click two points in the middle column.", 18, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_linksEmpty.rectTransform, 26, 74, ColW - 20, 80);
            _linksEmpty.enableWordWrapping = true;
            var hook = UiKit.TextButton(body, "Hook", "Hook a new link  (H)", 19, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), StartAiming, out _);
            UiKit.Place(hook.GetComponent<RectTransform>(), 20, 740, 370, 54);
            var all = UiKit.TextButton(body, "UnhookAll", "Unhook all", 19, UiKit.Card, UiKit.Text, UnhookAll, out _);
            UiKit.Place(all.GetComponent<RectTransform>(), 400, 740, ColW - 380, 54);
            var note = UiKit.Label(body, "Note", "Links are never locked. Holding " + RestraintHub.Logic.KeySpec.Short(RestraintHub.Plugin.ToggleConflictsKey.Value) + " (the escape key: everything off) unhooks them all, too.", 15, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(note.rectTransform, 26, 806, ColW - 20, 60);
            note.enableWordWrapping = true;

            var pointsTitle = UiKit.Label(body, "PointsTitle", "Connection points", 30, UiKit.Text);
            UiKit.Place(pointsTitle.rectTransform, MidX + 6, 18, 400, 44);
            _points = UiKit.Place(UiKit.Rect(body, "Points"), MidX, 74, ColW, 740);
            Column(_points);
            _pointsNote = UiKit.Label(body, "PointsNote", "", 15, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_pointsNote.rectTransform, MidX + 6, 820, ColW - 20, 60);
            _pointsNote.enableWordWrapping = true;
            var sep = UiKit.Place(UiKit.Rect(body, "Edge"), RightX - 10, 0, 1, 890);
            UiKit.Fill(sep, new Color(0.63f, 0.75f, 0.9f, 0.15f));

            var detail = UiKit.Place(UiKit.Rect(body, "Detail"), RightX, 22, 540, 850);
            UiKit.Fill(detail, new Color(0.16f, 0.20f, 0.30f, 0.45f));
            _name = UiKit.Label(detail, "Name", "", 24, UiKit.Text, TextAlignmentOptions.TopLeft);
            UiKit.Place(_name.rectTransform, 20, 14, 500, 66);
            _name.enableWordWrapping = true;
            _sub = UiKit.Label(detail, "Sub", "", 16, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_sub.rectTransform, 20, 84, 500, 26);

            _kindRow = UiKit.Place(UiKit.Rect(detail, "Kind"), 20, 124, 500, 50);
            var kindTitle = UiKit.Label(_kindRow, "Title", "Kind", 17, UiKit.Muted);
            UiKit.Place(kindTitle.rectTransform, 0, 0, 90, 50);
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var b = UiKit.TextButton(_kindRow, "Kind " + (LinkKind)i, ((LinkKind)i).ToString(), 18, UiKit.Card, UiKit.Text, () => SetKind((LinkKind)k), out _kindLabels[i]);
                UiKit.Place(b.GetComponent<RectTransform>(), 96 + i * 136, 2, 128, 46);
                _kindBacks[i] = b.GetComponent<Image>();
            }
            _lengthRow = UiKit.Place(UiKit.Rect(detail, "Length"), 20, 186, 500, 50);
            var lengthTitle = UiKit.Label(_lengthRow, "Title", "Length", 17, UiKit.Muted);
            UiKit.Place(lengthTitle.rectTransform, 0, 0, 90, 50);
            var minus = UiKit.TextButton(_lengthRow, "Shorter", "−", 24, UiKit.Card, UiKit.Text, () => Lengthen(-LinkRules.Step), out _);
            UiKit.Place(minus.GetComponent<RectTransform>(), 96, 2, 60, 46);
            _lengthLabel = UiKit.Label(_lengthRow, "Value", "", 22, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(_lengthLabel.rectTransform, 160, 0, 130, 50);
            var plus = UiKit.TextButton(_lengthRow, "Longer", "+", 24, UiKit.Card, UiKit.Text, () => Lengthen(LinkRules.Step), out _);
            UiKit.Place(plus.GetComponent<RectTransform>(), 294, 2, 60, 46);
            var lengthKeys = UiKit.Label(_lengthRow, "Keys", "← →  (Shift: 50 cm)", 15, UiKit.Muted);
            UiKit.Place(lengthKeys.rectTransform, 366, 0, 140, 50);

            _now = UiKit.Label(detail, "Now", "", 18, UiKit.Text, TextAlignmentOptions.TopLeft);
            UiKit.Place(_now.rectTransform, 20, 256, 500, 90);
            _now.enableWordWrapping = true;
            _does = UiKit.Label(detail, "Does", "", 16, UiKit.Muted, TextAlignmentOptions.TopLeft);
            UiKit.Place(_does.rectTransform, 20, 352, 500, 250);
            _does.enableWordWrapping = true;
            _status = UiKit.Label(detail, "Status", "", 16, UiKit.Warn, TextAlignmentOptions.TopLeft);
            UiKit.Place(_status.rectTransform, 20, 640, 500, 120);
            _status.enableWordWrapping = true;
            _action = UiKit.TextButton(detail, "Action", "", 18, UiKit.Worn, new Color(0.09f, 0.07f, 0.04f, 1f), Act, out _actionLabel);
            UiKit.Place(_action.GetComponent<RectTransform>(), 20, 780, 500, 54);

            if (LinkMode.Hooked.A != null) { _selLink = Id(LinkMode.Hooked.A, LinkMode.Hooked.B); LinkMode.Hooked = (null, null); }
            Redraw();
        }

        private static void Column(RectTransform rt)
        {
            var layout = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            layout.childControlWidth = true;
            layout.spacing = 8;
        }

        private static string Id(string a, string b) => a + "|" + b;
        private LinkData SelectedLink() => _selLink == null ? null : LinkSystem.AllLinks.FirstOrDefault(l => Id(l.A, l.B) == _selLink);

        // --- actions ------------------------------------------------------------------------------------------------------------

        private void StartAiming()
        {
            string why = LinkMode.Start();
            if (why == null) { FmfScreen.Close(); return; }
            Say("Can't aim now: " + why + ".");
        }

        private void UnhookAll()
        {
            int n = LinkSystem.UnhookAll("player");
            Say(n == 0 ? "No links to unhook." : n == 1 ? "Unhooked the link." : "Unhooked all " + n + " links.");
            Redraw();
        }

        /// <summary>Right click / Del / the button: unhook the selected link, or start hooking from the selected point.</summary>
        private void Act()
        {
            var l = SelectedLink();
            if (l != null)
            {
                string a = LinkSystem.NameOf(l.A), b = LinkSystem.NameOf(l.B);
                if (LinkSystem.Unhook(l.A, l.B, "player") || LinkSystem.DropPending(l)) Say("Unhooked: " + a + " – " + b + ".");
                _selLink = null;
            }
            else if (_selPoint != null)
            {
                _firstPoint = _firstPoint == _selPoint ? null : _selPoint;
                Say(_firstPoint == null ? "" : "Now click the other end.");
            }
            Redraw();
        }

        private void SetKind(LinkKind k)
        {
            var l = SelectedLink();
            if (l == null) { LinkMode.Kind = k; Redraw(); return; }
            LinkSystem.SetKind(l.A, l.B, k);
            LinkMode.Kind = k;
            Redraw();
        }

        private void Lengthen(float by)
        {
            var l = SelectedLink();
            if (l == null) return;
            float to = LinkRules.ClampLength(l.Length + by);
            if (Math.Abs(to - l.Length) < 1e-4f) { Say(by < 0 ? "That's the shortest (" + M(LinkRules.MinLength) + ")." : "That's the longest (" + M(LinkRules.MaxLength) + ")."); return; }
            LinkSystem.SetLength(l.A, l.B, to);
            Say("");
            Redraw();
        }

        private void SelectRow(string id)
        {
            if (id.StartsWith("link ", StringComparison.Ordinal)) { _selLink = id.Substring(5); _selPoint = null; _firstPoint = null; }
            else if (id.StartsWith("point ", StringComparison.Ordinal))
            {
                string key = id.Substring(6);
                if (_firstPoint != null && _firstPoint != key)
                {
                    HookPoints(_firstPoint, key);
                    return;
                }
                _selPoint = key;
                _selLink = null;
            }
            Redraw();
        }

        /// <summary>Two clicked points: a link at their distance plus 20 cm, of the last kind.</summary>
        private void HookPoints(string a, string b)
        {
            var ca = LiveConnectors.Find(a);
            var cb = LiveConnectors.Find(b);
            _firstPoint = null;
            if (ca == null || cb == null) { Say("That point is gone."); Redraw(); return; }
            float d = Vector3.Distance(ca.Position, cb.Position);
            if (d > LinkRules.MaxLength) { Say("Too far apart (" + M(d) + "; " + M(LinkRules.MaxLength) + " at most)."); Redraw(); return; }
            float length = LinkRules.ForDistance(d, LinkMode.Slack);
            string why = LinkSystem.Hook(a, b, LinkMode.Kind, length, "player");
            if (why != null) Say("Not hooked: " + why + ".");
            else { Say("Hooked: " + ca.Info.Name + " – " + cb.Info.Name + "."); _selLink = Id(a, b); _selPoint = null; }
            Redraw();
        }

        private void Say(string text)
        {
            if (_status != null) _status.text = text ?? "";
            if (!string.IsNullOrEmpty(text)) Plugin.Logger.LogInfo("[SFM-ACCEPT] links tab: " + text);
        }

        public void Close() { }

        public void Tick()
        {
            var kb = Keyboard.current;
            if (kb != null && !UiKit.KeysTaken)
            {
                float step = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? 0.5f : LinkRules.Step;
                if (kb.leftArrowKey.wasPressedThisFrame) Lengthen(-step);
                if (kb.rightArrowKey.wasPressedThisFrame) Lengthen(step);
                if (kb.kKey.wasPressedThisFrame) SetKind((LinkKind)(((int)(SelectedLink()?.Kind ?? LinkMode.Kind) + 1) % 3));
                if (kb.hKey.wasPressedThisFrame) { StartAiming(); return; }
                if (kb.deleteKey.wasPressedThisFrame && SelectedLink() != null) Act();
                if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) Step(kb.downArrowKey.wasPressedThisFrame ? 1 : -1);
            }
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                string id = UiKit.IdUnder(_rowIds, mouse.position.ReadValue());
                if (id != null && id.StartsWith("link ", StringComparison.Ordinal)) { _selLink = id.Substring(5); Act(); }
            }
            if (Time.unscaledTime >= _nextLive)
            {
                _nextLive = Time.unscaledTime + 0.25f;
                if (LinkSystem.AllLinks.Count() != _shown.Count) Redraw(); // hooked / unhooked elsewhere
                else Details();
            }
        }

        private void Step(int by)
        {
            if (_shown.Count == 0) return;
            int i = _shown.FindIndex(l => Id(l.A, l.B) == _selLink);
            i = i < 0 ? 0 : Math.Clamp(i + by, 0, _shown.Count - 1);
            _selLink = Id(_shown[i].A, _shown[i].B);
            _selPoint = null;
            Redraw();
        }

        // --- drawing --------------------------------------------------------------------------------------------------------------

        private void Redraw()
        {
            _rowIds.Clear();
            _shown.Clear();
            _shown.AddRange(LinkSystem.AllLinks);
            if (_selLink == null && _selPoint == null && _shown.Count > 0) _selLink = Id(_shown[0].A, _shown[0].B);
            if (_selLink != null && SelectedLink() == null) _selLink = null;

            UiKit.Clear(_links);
            _linksEmpty.gameObject.SetActive(_shown.Count == 0);
            _count.text = _shown.Count + " of " + LinkRules.MaxLinks;
            foreach (var l in _shown)
            {
                string id = Id(l.A, l.B);
                bool waiting = LinkSystem.IsPending(l);
                Row(_links, "link " + id, LinkSystem.NameOf(l.A) + "  –  " + LinkSystem.NameOf(l.B),
                    Kind(l.Kind) + " · " + M(l.Length) + " · " + (waiting ? "waiting for its ends (after loading)" : Short(l)),
                    waiting ? UiKit.Warn : UiKit.Muted, id == _selLink, ConnectorKey.IsWorld(l.A) || ConnectorKey.IsWorld(l.B));
            }

            UiKit.Clear(_points);
            LiveConnectors.Refresh(true);
            var her = PlayerController.Instance == null ? Vector3.zero : PlayerController.Instance.transform.position;
            var links = LinkSystem.Links.ToList();
            var body = LiveConnectors.All.Where(c => c.Valid && c.Info.OnBody).ToList();
            var world = LiveConnectors.All.Where(c => c.Valid && !c.Info.OnBody && Vector3.Distance(her, c.Position) <= Around)
                .OrderBy(c => Vector3.Distance(her, c.Position)).Take(8).ToList();
            Heading(_points, "On her" + (body.Count == 0 ? "  -  nothing she wears has a connection point" : ""));
            foreach (var c in body) PointRow(c, links, null);
            Heading(_points, "Around her" + (world.Count == 0 ? "  -  none (place a floor ring, wall eye or post: Placed tab)" : ""));
            foreach (var c in world) PointRow(c, links, Vector3.Distance(her, c.Position));
            _pointsNote.text = _firstPoint != null
                ? "First end: " + LinkSystem.NameOf(_firstPoint) + " - click the other end (right click on it: cancel)."
                : "Without aiming: select a point, \"Hook from here\", then click the other end. Poles and railings of the map: aim at them (\"Hook a new link\").";
            Details();
            Status = "links " + _shown.Count + ", selected " + (_selLink ?? _selPoint ?? "none") + (_firstPoint != null ? ", first end " + _firstPoint : "");
        }

        private void PointRow(LiveConnector c, List<LinkData> links, float? distance)
        {
            int used = links.Count(l => l.Has(c.Info.Key));
            string line = used + " of " + c.Info.Capacity + " used" + (distance != null ? " · " + M(distance.Value) + " away" : "") + (c.Info.OnBody ? Pull(c.Info.Pull) : "");
            Row(_points, "point " + c.Info.Key, c.Info.Name, line, used >= c.Info.Capacity ? UiKit.Warn : UiKit.Muted,
                c.Info.Key == _selPoint || c.Info.Key == _firstPoint, false, small: true);
        }

        private static string Pull(PullEffect p) => p == PullEffect.BreastLeft ? " · pulls her left breast" : p == PullEffect.BreastRight ? " · pulls her right breast" : p == PullEffect.None ? " · for looks" : "";

        private void Heading(RectTransform parent, string text)
        {
            var h = UiKit.Label(parent, "Heading", text, 17, UiKit.Muted);
            h.rectTransform.sizeDelta = new Vector2(ColW, 30);
        }

        private void Row(RectTransform parent, string id, string title, string line, Color lineColor, bool selected, bool world, bool small = false)
        {
            var b = UiKit.Button(parent, "Row " + id, selected ? UiKit.SelectFill : UiKit.Card, () => SelectRow(id));
            float h = small ? 64 : 80;
            b.GetComponent<RectTransform>().sizeDelta = new Vector2(ColW, h);
            _rowIds[b.gameObject.Pointer] = id;
            UiKit.Frame(b.gameObject, selected ? (id.StartsWith("point ", StringComparison.Ordinal) && id.Substring(6) == _firstPoint ? UiKit.Worn : UiKit.Select)
                                     : new Color(0.63f, 0.75f, 0.9f, 0.18f), 2f);
            var name = UiKit.Label(b.transform, "Name", title, small ? 18 : 19, UiKit.Text);
            UiKit.Place(name.rectTransform, 16, 6, ColW - 32, small ? 28 : 34);
            var l = UiKit.Label(b.transform, "Line", line, 15, lineColor);
            UiKit.Place(l.rectTransform, 16, small ? 34 : 42, ColW - 32, 26);
        }

        private void Details()
        {
            var l = SelectedLink();
            _kindRow.gameObject.SetActive(l != null);
            _lengthRow.gameObject.SetActive(l != null);
            _action.gameObject.SetActive(l != null || _selPoint != null);
            if (l != null)
            {
                _name.text = LinkSystem.NameOf(l.A) + "  –  " + LinkSystem.NameOf(l.B);
                bool world = ConnectorKey.IsWorld(l.A) || ConnectorKey.IsWorld(l.B);
                _sub.text = world ? "Hooked to " + (ConnectorKey.KindOf(ConnectorKey.IsWorld(l.A) ? l.A : l.B) == "map" ? "the map" : "a placed anchor") : "Between two points on her";
                for (int i = 0; i < 3; i++)
                {
                    _kindBacks[i].color = (int)l.Kind == i ? UiKit.SelectFill : UiKit.Card;
                    _kindLabels[i].color = UiKit.Text;
                }
                _lengthLabel.text = M(l.Length);
                _now.text = Now(l);
                _does.text = Does(l);
                _actionLabel.text = "Unhook  (right click · Del)";
                return;
            }
            var c = _selPoint == null ? null : LiveConnectors.Find(_selPoint);
            if (c != null)
            {
                var mine = LinkSystem.AllLinks.Where(x => x.Has(c.Info.Key)).ToList();
                _name.text = c.Info.Name;
                _sub.text = (c.Info.OnBody ? "On her" : "In the world") + " · holds " + c.Info.Capacity + (c.Info.Capacity == 1 ? " link" : " links");
                _now.text = mine.Count == 0 ? "No links on it." : "Its links: " + string.Join("; ", mine.Select(x => LinkSystem.NameOf(x.Other(c.Info.Key)) + " (" + M(x.Length) + ")"));
                _does.text = c.Info.OnBody
                    ? c.Info.Pull == PullEffect.Body ? "A link from here to the world holds her: she can't go further from its anchor than the link is long."
                      : c.Info.Pull == PullEffect.None ? "For looks: links here never hold her."
                      : "A link from here pulls her " + (c.Info.Pull == PullEffect.BreastLeft ? "left" : "right") + " breast when she walks away - and holds her when it can't give more."
                    : "An anchor. A link from it to her holds her within the link's length.";
                _actionLabel.text = _firstPoint == _selPoint ? "Cancel the first end" : "Hook from here  (then click the other end)";
                return;
            }
            _name.text = "Nothing selected";
            _sub.text = _now.text = "";
            _does.text = "Select a link to change its length or kind, or to unhook it. Select a point to see its links.";
        }

        /// <summary>The link now: its ends' distance and whether it is loose or holding.</summary>
        private static string Now(LinkData l)
        {
            if (LinkSystem.IsPending(l)) return "Waiting: an end is not here yet (after loading). Dropped if it doesn't come within 15 s on this map.";
            var a = LiveConnectors.Find(l.A);
            var b = LiveConnectors.Find(l.B);
            if (a == null || b == null) return "An end is gone - it comes off in a moment.";
            float d = Vector3.Distance(a.Position, b.Position);
            bool world = !a.Info.OnBody || !b.Info.OnBody;
            string state = d >= l.Length - 0.03f ? (world ? "taut - it holds her" : "taut") : d >= l.Length * 0.8f ? "nearly taut" : "loose";
            return "Ends " + M(d) + " apart · " + state + ".";
        }

        private static string Does(LinkData l)
        {
            var a = LiveConnectors.Find(l.A);
            var b = LiveConnectors.Find(l.B);
            if (a == null || b == null) return "";
            var bodyEnd = a.Info.OnBody ? a : b;
            var other = a.Info.OnBody ? b : a;
            if (!other.Info.OnBody)
            {
                if (bodyEnd.Info.Pull == PullEffect.None) return "For looks: this point on her never holds her.";
                string breast = bodyEnd.Info.Pull == PullEffect.BreastLeft ? "left" : bodyEnd.Info.Pull == PullEffect.BreastRight ? "right" : null;
                return (breast != null ? "Pulls her " + breast + " breast as she walks away, and then holds her: " : "Holds her: ") +
                       "she can't go further than " + M(l.Length) + " from " + other.Info.Name + ". Doors and fast travel are refused while she is held; the game moving her elsewhere (missions, loading) unhooks it.";
            }
            bool breasts = a.Info.Pull == PullEffect.BreastLeft || a.Info.Pull == PullEffect.BreastRight || b.Info.Pull == PullEffect.BreastLeft || b.Info.Pull == PullEffect.BreastRight;
            return breasts ? "Between two points on her: a breast end is pulled towards the other when the link is short."
                           : "Between two points on her: for looks - it never pulls her limbs; when they move further apart than its length it is drawn longer.";
        }

        private static string Kind(LinkKind k) => k.ToString();
        private static string M(float m) => m.ToString("0.0", CultureInfo.InvariantCulture) + " m";

        private static string Short(LinkData l)
        {
            bool world = ConnectorKey.IsWorld(l.A) || ConnectorKey.IsWorld(l.B);
            if (!world) return "on her";
            var a = LiveConnectors.Find(l.A);
            var b = LiveConnectors.Find(l.B);
            if (a == null || b == null) return "holds her here";
            float d = Vector3.Distance(a.Position, b.Position);
            return d >= l.Length - 0.03f ? "holds her here · taut" : "holds her here";
        }
    }
}
