using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Links;
using FMF.Logic.Links;
using Il2CppInterop.Runtime;
using RestraintHub;
using LinkKind = FMF.Logic.Links.LinkKind;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// Hooking a link by aiming (the user, 2026-12-19: "aim with a disembodied camera, connection points should be highlighted").
    /// From the Links tab: the screen closes and the view leaves her - a free camera (mouse looks, W A S D fly, Space / C up and
    /// down, Shift faster; it stays within <see cref="Reach"/> of her) while she stands still (her input is held). Every connection
    /// point in view is marked: pink on her, blue in the world, grey when full or not allowed; the one nearest the cross is ringed
    /// and named. Poles and railings of the map are found under the cross (<see cref="MapAnchors"/>). Left click / Enter / F picks
    /// the first end, then the second: the link is hooked at the distance between them plus 20 cm (the Links tab sets the length);
    /// a line shows it meanwhile. K changes chain / rope / leash. Right click / Backspace takes the first end back or leaves; Escape
    /// leaves; both go back to the Links tab.
    /// </summary>
    internal static class LinkMode
    {
        public const float Reach = 12f, Speed = 2.2f, Fast = 6f, Sensitivity = 0.12f, PickPixels = 46f, Slack = 0.2f;

        private sealed class Point
        {
            public string Key, Name;
            public Vector3 Position;
            public bool OnBody, Map, Seen = true;
            public int Used, Capacity;
            public LiveConnector Live;
        }

        private static bool _on, _armed;
        private static float _startTime;
        private static Vector3 _pos;
        private static float _yaw, _pitch, _fov;
        private static Camera.CameraCallback _preCull;
        private static GameObject _canvas;
        private static RectTransform _markers;
        private static readonly List<(RectTransform Rt, Image Img)> _pool = new List<(RectTransform, Image)>();
        private static TextMeshProUGUI _title, _line, _label;
        private static RectTransform _ring;
        private static LineRenderer _preview;
        private static Point _first, _aimed;
        private static readonly List<Point> _points = new List<Point>();
        private static float _nextPoints;
        public static LinkKind Kind = LinkKind.Chain;
        public static string Status = "off";
        /// <summary>The link hooked last (the Links tab selects it).</summary>
        public static (string A, string B) Hooked;

        public static bool Active => _on;

        public static string Start()
        {
            var player = PlayerController.Instance;
            var cam = Camera.main;
            if (player == null || Placements.Stage == null) return "she is not on a map";
            if (cam == null) return "no view";
            Stop(null);
            _pos = cam.transform.position;
            var e = cam.transform.rotation.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
            _fov = cam.fieldOfView;
            _first = _aimed = null;
            _on = true;
            _armed = false;
            _startTime = Time.unscaledTime;
            _nextPoints = 0f;
            if (_preCull == null)
            {
                _preCull = DelegateSupport.ConvertDelegate<Camera.CameraCallback>(new Action<Camera>(OnPreCull));
                Camera.onPreCull = Camera.onPreCull == null
                    ? _preCull
                    : Il2CppSystem.Delegate.Combine(Camera.onPreCull, _preCull).Cast<Camera.CameraCallback>();
            }
            BuildHud();
            Status = "aiming";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] link mode: on - aim at a point, click picks, Escape leaves");
            return null;
        }

        /// <summary>Ends the mode; <paramref name="back"/>: reopen the Links tab.</summary>
        public static void Stop(string why, bool back = false)
        {
            if (!_on) return;
            _on = false;
            if (_canvas != null) UnityEngine.Object.Destroy(_canvas);
            _canvas = null;
            _pool.Clear();
            if (_preview != null) UnityEngine.Object.Destroy(_preview.gameObject);
            _preview = null;
            _first = _aimed = null;
            Status = "off";
            if (why != null) Plugin.Logger.LogInfo("[SFM-ACCEPT] link mode: off (" + why + ")");
            if (back) FmfScreen.Open(FmfScreen.LinksTab);
        }

        /// <summary>Diagnostics: turn the free camera to <paramref name="at"/> (from where it is, or from
        /// <paramref name="from"/>).</summary>
        internal static void LookAt(Vector3 at, Vector3? from = null)
        {
            if (from != null) _pos = from.Value;
            var d = at - _pos;
            if (d.sqrMagnitude < 1e-6f) return;
            var e = Quaternion.LookRotation(d, Vector3.up).eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180f ? e.x - 360f : e.x;
        }

        // --- her input is held ------------------------------------------------------------------------------------------------

        private static PropertyInfo[] _flags;

        /// <summary>From the input postfix: while aiming, the game gets no input at all (she stands, the game camera rests, Escape
        /// does not open the pause menu - this mode reads the keys itself).</summary>
        public static void Hold(InputData d)
        {
            if (!_on || d == null) return;
            _flags ??= typeof(InputData).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(bool) && p.CanWrite).ToArray();
            foreach (var p in _flags) p.SetValue(d, false);
            d.Move = Vector3.zero;
            d.CameraMove = Vector2.zero;
        }

        // --- per frame --------------------------------------------------------------------------------------------------------

        public static void Tick()
        {
            if (!_on) return;
            try
            {
                var player = PlayerController.Instance;
                if (player == null || Placements.Stage == null) { Stop("she left the stage"); return; }
                bool menu = FmfScreen.IsOpen || Hub.MenuOpen;
                if (!_armed)
                {
                    if (menu) { if (Time.unscaledTime - _startTime > 3f) Stop("a menu stayed open"); return; }
                    _armed = true;
                }
                else if (menu) { Stop("a menu opened"); return; }
                Fly(player.transform.position);
                var kb = Keyboard.current;
                var mouse = Mouse.current;
                if (kb != null && kb.escapeKey.wasPressedThisFrame) { Stop("left", back: true); return; }
                if ((kb != null && kb.backspaceKey.wasPressedThisFrame) || (mouse != null && mouse.rightButton.wasPressedThisFrame))
                {
                    if (_first != null) { _first = null; Say("First end put back."); }
                    else { Stop("left", back: true); return; }
                }
                if (kb != null && kb.kKey.wasPressedThisFrame) Kind = (LinkKind)(((int)Kind + 1) % 3);
                if (Time.unscaledTime >= _nextPoints) { _nextPoints = Time.unscaledTime + 0.25f; Gather(); }
                Aim();
                Draw();
                bool pick = (mouse != null && mouse.leftButton.wasPressedThisFrame) ||
                            (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.fKey.wasPressedThisFrame));
                if (pick) Pick();
            }
            catch (Exception e) { Plugin.Fail("link mode", e); Stop("it failed (see the log)", back: false); }
        }

        private static void Fly(Vector3 her)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 d = mouse.delta.ReadValue();
                _yaw += d.x * Sensitivity;
                _pitch = Mathf.Clamp(_pitch - d.y * Sensitivity, -85f, 85f);
            }
            var kb = Keyboard.current;
            if (kb == null) return;
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 move = Vector3.zero;
            if (kb.wKey.isPressed) move += rot * Vector3.forward;
            if (kb.sKey.isPressed) move -= rot * Vector3.forward;
            if (kb.dKey.isPressed) move += rot * Vector3.right;
            if (kb.aKey.isPressed) move -= rot * Vector3.right;
            if (kb.spaceKey.isPressed) move += Vector3.up;
            if (kb.cKey.isPressed || kb.leftCtrlKey.isPressed) move -= Vector3.up;
            if (move.sqrMagnitude > 1f) move.Normalize();
            _pos += move * ((kb.leftShiftKey.isPressed ? Fast : Speed) * dt);
            Vector3 off = _pos - (her + Vector3.up * 1.2f);
            if (off.magnitude > Reach) _pos = her + Vector3.up * 1.2f + off.normalized * Reach;
        }

        private static void OnPreCull(Camera cam)
        {
            if (!_on || cam == null || cam != Camera.main) return;
            try { cam.transform.SetPositionAndRotation(_pos, Quaternion.Euler(_pitch, _yaw, 0f)); }
            catch (Exception) { }
        }

        // --- the points ---------------------------------------------------------------------------------------------------------

        private static void Gather()
        {
            _points.Clear();
            var links = LinkSystem.Links.ToList();
            foreach (var c in LiveConnectors.All)
            {
                if (!c.Valid) continue;
                var p = c.Position;
                if ((p - _pos).magnitude > Reach * 2f) continue;
                _points.Add(new Point
                {
                    Key = c.Info.Key, Name = c.Info.Name, Position = p, OnBody = c.Info.OnBody, Live = c,
                    Used = links.Count(l => l.Has(c.Info.Key)), Capacity = c.Info.Capacity, Seen = Seen(p),
                });
            }
        }

        /// <summary>Why <paramref name="p"/> can't be picked now (as the first or the second end); null if it can.</summary>
        private static string Refusal(Point p)
        {
            var links = LinkSystem.Links.ToList();
            if (_first == null)
            {
                if (links.Count >= LinkRules.MaxLinks) return "at most " + LinkRules.MaxLinks + " links";
                return p.Used >= p.Capacity ? "full (" + p.Used + " of " + p.Capacity + ")" : null;
            }
            if (p.Key == _first.Key) return "the first end";
            string why = LinkRules.CanLink(Info(_first), Info(p), links);
            if (why != null) return why;
            float d = Vector3.Distance(_first.Position, p.Position);
            if (d > LinkRules.MaxLength) return "too far apart (" + M(d) + "; " + M(LinkRules.MaxLength) + " at most)";
            return LinkSystem.Between(_first.Position, p.Position);
        }

        /// <summary>Nothing of the level between the camera and <paramref name="p"/> (her body does not count).</summary>
        private static bool Seen(Vector3 p)
        {
            Vector3 d = p - _pos;
            float dist = d.magnitude - 0.04f;
            if (dist <= 0f) return true;
            var her = PlayerController.Instance?.transform;
            foreach (var h in Physics.RaycastAll(_pos, d.normalized, dist, MapAnchors.Mask, QueryTriggerInteraction.Ignore))
                if (h.collider != null && (her == null || !h.collider.transform.IsChildOf(her))) return false;
            return true;
        }

        private static ConnectorInfo Info(Point p) => p.Live?.Info ?? new ConnectorInfo
        {
            Key = p.Key, Name = p.Name, OnBody = false, Pull = PullEffect.None, Capacity = MapAnchors.Capacity, Stage = Placements.Stage,
        };

        private static void Aim()
        {
            var cam = Camera.main;
            _aimed = null;
            if (cam == null) return;
            Vector2 centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            float scale = Screen.height / 1080f, best = PickPixels * scale;
            foreach (var p in _points)
            {
                Vector3 s = cam.WorldToScreenPoint(p.Position);
                if (s.z <= 0.05f) continue;
                float d = Vector2.Distance(new Vector2(s.x, s.y), centre);
                if (d < best) { best = d; _aimed = p; }
            }
            if (_aimed != null) return;
            // A pole or railing under the cross.
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var her = PlayerController.Instance.transform;
            var hits = Physics.RaycastAll(ray, Reach, MapAnchors.Mask, QueryTriggerInteraction.Ignore);
            RaycastHit first = default;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.transform.IsChildOf(her)) continue;
                if (!found || h.distance < first.distance) { first = h; found = true; }
            }
            if (!found) return;
            string why = MapAnchors.Check(first);
            if (why != null) { _mapWhy = why; return; }
            _mapWhy = null;
            Vector3 at = first.point + first.normal * 0.01f;
            string key = ConnectorKey.Map(Placements.Stage, at.x, at.y, at.z);
            _aimed = new Point
            {
                Key = key, Name = "Pole / railing", Position = at, Map = true, Capacity = MapAnchors.Capacity,
                Used = LinkSystem.Links.Count(l => l.Has(key)),
            };
        }

        private static string _mapWhy;

        /// <summary>Diagnostics: every point, where it is on the screen and why it can't be picked.</summary>
        public static string Points()
        {
            var cam = Camera.main;
            return string.Join(" | ", _points.Select(p =>
            {
                Vector3 s = cam == null ? Vector3.zero : cam.WorldToScreenPoint(p.Position);
                return p.Key + " screen " + s.x.ToString("0") + "," + s.y.ToString("0") + "," + s.z.ToString("0.0") + (p.Seen ? "" : " hidden") + " -> " + (Refusal(p) ?? "ok");
            }));
        }

        private static void Pick()
        {
            if (_aimed == null) { Say(_mapWhy != null ? "Not there: " + _mapWhy + "." : "Aim at a marked point, a pole or a railing."); return; }
            string why = Refusal(_aimed);
            if (why != null) { Say("Not that one: " + why + "."); return; }
            if (_first == null)
            {
                _first = _aimed;
                Say("First end: " + _first.Name + ". Now the other end.");
                Plugin.Logger.LogInfo("[SFM-ACCEPT] link mode: first end " + _first.Key);
                return;
            }
            float length = LinkRules.ForDistance(Vector3.Distance(_first.Position, _aimed.Position), Slack);
            string result = LinkSystem.Hook(_first.Key, _aimed.Key, Kind, length, "player");
            if (result != null) { Say("Not hooked: " + result + "."); return; }
            Hooked = (_first.Key, _aimed.Key);
            Hub.Message("Hooked: " + _first.Name + " to " + _aimed.Name + " (" + Kind.ToString().ToLowerInvariant() + ", " + M(length) + ").");
            Stop("hooked", back: true);
        }

        private static void Say(string text)
        {
            if (_line != null) _line.text = text;
            Status = "aiming: " + text;
        }

        // --- the overlay --------------------------------------------------------------------------------------------------------

        private static readonly Color BodyColour = new Color(1f, 0.45f, 0.7f, 1f), WorldColour = new Color(0.35f, 0.75f, 1f, 1f),
                                      MapColour = new Color(1f, 0.85f, 0.35f, 1f), Off = new Color(0.6f, 0.6f, 0.6f, 0.6f);

        private static void Draw()
        {
            var cam = Camera.main;
            if (cam == null || _canvas == null) return;
            float toCanvas = 1080f / Screen.height;
            int used = 0;
            foreach (var p in _points)
            {
                Vector3 s = cam.WorldToScreenPoint(p.Position);
                if (s.z <= 0.05f) continue;
                var (rt, img) = Marker(used++);
                bool ok = Refusal(p) == null;
                bool first = _first != null && p.Key == _first.Key;
                float size = Mathf.Clamp(26f / Mathf.Max(0.5f, s.z) * 1.6f, 12f, 30f) * (p.Seen ? 1f : 0.7f);
                rt.anchoredPosition = new Vector2(s.x, s.y) * toCanvas;
                rt.sizeDelta = new Vector2(size, size);
                var colour = first ? MapColour : !ok ? Off : p.OnBody ? BodyColour : WorldColour;
                if (!p.Seen) colour.a *= 0.45f; // behind a wall: dimmer
                img.color = colour;
            }
            for (int i = used; i < _pool.Count; i++) _pool[i].Rt.gameObject.SetActive(false);

            Point a = _aimed;
            bool show = a != null;
            _ring.gameObject.SetActive(show);
            _label.gameObject.SetActive(show);
            if (show)
            {
                Vector3 s = cam.WorldToScreenPoint(a.Position);
                _ring.anchoredPosition = new Vector2(s.x, s.y) * toCanvas;
                string why = Refusal(a);
                _label.rectTransform.anchoredPosition = new Vector2(s.x, s.y) * toCanvas + new Vector2(0f, 34f);
                _label.text = a.Name + "  <size=80%>(" + a.Used + " of " + a.Capacity + " used)</size>" + (why != null ? "\n<color=#ffb0a0><size=80%>" + why + "</size></color>" : "");
                _label.color = a.Map ? MapColour : a.OnBody ? BodyColour : WorldColour;
            }
            if (_first != null)
            {
                Vector3 to = a != null ? a.Position : _pos + Quaternion.Euler(_pitch, _yaw, 0f) * Vector3.forward * 2f;
                _preview.gameObject.SetActive(true);
                _preview.SetPosition(0, _first.Position);
                _preview.SetPosition(1, to);
                float d = Vector3.Distance(_first.Position, to);
                _title.text = "From " + _first.Name + "  ·  " + M(d) + " apart  ·  " + Kind + " (K)  ·  click the other end  ·  right click: back";
            }
            else
            {
                _preview.gameObject.SetActive(false);
                _title.text = "Hook a link: " + Kind + " (K)  ·  mouse look, W A S D fly, Space / C up / down, Shift faster  ·  click the first end  ·  Esc back";
            }
            if (_line.text.Length == 0) _line.text = "Pink: on her · blue: placed · yellow: poles and railings (aim at one) · grey: can't";
            Status = (_first == null ? "first end" : "second end, from " + _first.Key) + "; aimed " + (a?.Key ?? "-") + "; points " + _points.Count;
        }

        private static (RectTransform, Image) Marker(int i)
        {
            while (_pool.Count <= i)
            {
                var rt = UiKit.Rect(_markers, "Point");
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 0.5f);
                UiKit.Fill(rt, new Color(0f, 0f, 0f, 0.75f)).sprite = Sprite(false);
                var inner = UiKit.Stretch(UiKit.Rect(rt, "Colour"), 3, 3, 3, 3);
                var img = UiKit.Fill(inner, Color.white);
                img.sprite = Sprite(false);
                _pool.Add((rt, img));
            }
            var m = _pool[i];
            if (!m.Item1.gameObject.activeSelf) m.Item1.gameObject.SetActive(true);
            return m;
        }

        private static Sprite _dot, _ringSprite;

        /// <summary>A round dot, or a ring (64 px, soft edges).</summary>
        private static Sprite Sprite(bool ring)
        {
            if (!ring && _dot != null) return _dot;
            if (ring && _ringSprite != null) return _ringSprite;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = ring ? "FMF ring" : "FMF dot", hideFlags = HideFlags.DontUnloadUnusedAsset };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                    float a = Mathf.Clamp01((1f - d) * 12f);
                    if (ring) a = Mathf.Min(a, Mathf.Clamp01((d - 0.8f) * 12f));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            var s = UnityEngine.Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (ring) _ringSprite = s; else _dot = s;
            return s;
        }

        private static void BuildHud()
        {
            _canvas = new GameObject("FMF link mode");
            UnityEngine.Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            _markers = UiKit.Rect(_canvas.transform, "Markers");
            _markers.anchorMin = _markers.anchorMax = Vector2.zero;
            _markers.pivot = Vector2.zero;
            _markers.anchoredPosition = Vector2.zero;

            _ring = UiKit.Rect(_canvas.transform, "Aimed");
            _ring.anchorMin = _ring.anchorMax = Vector2.zero;
            _ring.pivot = new Vector2(0.5f, 0.5f);
            _ring.sizeDelta = new Vector2(44f, 44f);
            UiKit.Fill(_ring, Color.white).sprite = Sprite(true);
            _label = UiKit.Label(_canvas.transform, "AimedName", "", 20, UiKit.Text, TextAlignmentOptions.Bottom);
            _label.rectTransform.anchorMin = _label.rectTransform.anchorMax = Vector2.zero;
            _label.rectTransform.pivot = new Vector2(0.5f, 0f);
            _label.rectTransform.sizeDelta = new Vector2(600f, 60f);
            _label.outlineWidth = 0.25f;
            _label.outlineColor = new Color32(0, 0, 0, 255);

            var cross = UiKit.Rect(_canvas.transform, "Crosshair");
            cross.anchorMin = cross.anchorMax = cross.pivot = new Vector2(0.5f, 0.5f);
            cross.sizeDelta = new Vector2(24f, 24f);
            foreach (var (w, h) in new[] { (24f, 2f), (2f, 24f) })
            {
                var bar = UiKit.Rect(cross, "Bar");
                bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0.5f, 0.5f);
                bar.sizeDelta = new Vector2(w, h);
                UiKit.Fill(bar, new Color(1f, 1f, 1f, 0.8f));
            }

            var box = UiKit.Rect(_canvas.transform, "Box");
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0f);
            box.pivot = new Vector2(0.5f, 0f);
            box.anchoredPosition = new Vector2(0f, 120f);
            box.sizeDelta = new Vector2(1240f, 92f);
            UiKit.Fill(box, new Color(0.055f, 0.075f, 0.12f, 0.85f));
            UiKit.Frame(box.gameObject, new Color(0.63f, 0.75f, 0.9f, 0.25f), 1f);
            _title = UiKit.Label(box, "Title", "", 18, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(_title.rectTransform, 10, 8, 1220, 36);
            _line = UiKit.Label(box, "Line", "", 18, UiKit.Muted, TextAlignmentOptions.Center);
            UiKit.Place(_line.rectTransform, 10, 46, 1220, 38);

            var go = new GameObject("FMF link mode line");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _preview = go.AddComponent<LineRenderer>();
            _preview.positionCount = 2;
            _preview.startWidth = _preview.endWidth = 0.012f;
            _preview.material = new Material(Shader.Find("Sprites/Default"));
            _preview.startColor = _preview.endColor = MapColour;
            _preview.gameObject.SetActive(false);
            go.transform.SetParent(_canvas.transform, false);
        }

        private static string M(float m) => m.ToString("0.0", CultureInfo.InvariantCulture) + " m";
    }
}
