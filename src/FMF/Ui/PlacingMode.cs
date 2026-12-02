using System;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using RestraintHub;
using RestraintHub.Logic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// FMF's placing mode (user request 2026-11-28, replacing "it appears in front of her"): after "Place" on the Placed tab the
    /// screen closes and a see-through copy of the placeable follows where the player looks - the ray through a cross at the view's centre (passing through her) onto the floor
    /// or a wall (<see cref="PlaceAim"/>, asked from the mod's <see cref="Placeable.FindSpotAt"/>; a mod without it: its
    /// <see cref="Placeable.FindSpot"/> in front of her). Green where it fits, red with the reason where it doesn't. She can walk and
    /// look around meanwhile. Enter places it there, ← / → turn it, Backspace cancels; opening any menu cancels too.
    /// The copy is the mod's own model (<see cref="Placeable.Show"/> on a temporary object): parts drawn with the game's toon shader
    /// keep their look and get a thick green / red outline (that shader's outline pass), other parts a see-through tint.
    /// </summary>
    internal static class PlacingMode
    {
        public const float MaxDistance = 6f; // from her, along the floor
        private const float TurnStep = 15f;
        private const int IgnoreRaycast = 2;
        private static string _aimHit = "-"; // what the ray hit (for Status)

        private static Placeable _item;
        private static Placed _preview;
        private static string _previewData;
        private static Material _ghost;
        private static GameObject _canvas;
        private static TextMeshProUGUI _title, _line;
        private static PlaceSpot _spot;
        private static float _turn, _nextAim, _nextFallback;
        private static float _startTime;
        private static bool _armed; // no menu was open since the start (the screen that started it closes over a few frames)
        public static string Status = "off";

        public static bool Active => _item != null;

        /// <summary>From the Placed tab: null when the mode started (the screen should close), else why not.</summary>
        public static string Start(Placeable p)
        {
            string why = Placements.PreCheck(p);
            if (why != null) return why;
            Stop(null);
            _item = p;
            _turn = 0f;
            _spot = null;
            _nextAim = 0f;
            _startTime = Time.unscaledTime;
            _armed = false;
            BuildHud();
            Status = "placing " + p.Id;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] placing: " + p.Id + " - aim, Enter places, Backspace cancels");
            return null;
        }

        /// <summary>Every frame in game (after FMF's screen).</summary>
        public static void Tick()
        {
            if (_item == null) return;
            try
            {
                if (PlayerController.Instance == null) { Stop("she left the stage"); return; }
                // Any menu (FMF's screen, the TAB menu, the pause menu ...) ends it - once the screen that started it has closed
                // (that takes a few frames: the mode arms itself when no menu is open any more).
                bool menu = FmfScreen.IsOpen || RestraintHub.Hub.MenuOpen;
                if (!_armed)
                {
                    if (menu) { if (Time.unscaledTime - _startTime > 3f) Stop("a menu stayed open"); return; }
                    _armed = true;
                }
                else if (menu) { Stop("a menu opened"); return; }
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.backspaceKey.wasPressedThisFrame) { Stop("cancelled"); return; }
                    if (kb.leftArrowKey.wasPressedThisFrame) { _turn -= TurnStep; _nextAim = 0f; }
                    if (kb.rightArrowKey.wasPressedThisFrame) { _turn += TurnStep; _nextAim = 0f; }
                    if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) { Confirm(); return; }
                }
                if (Time.unscaledTime >= _nextAim)
                {
                    _nextAim = Time.unscaledTime + 0.1f;
                    _spot = FindSpot();
                    ShowSpot();
                }
            }
            catch (Exception e) { Plugin.Fail("placing mode", e); Stop("it failed (see the log)"); }
        }

        private static void Confirm()
        {
            var p = _item;
            if (_spot == null || _spot.Refused != null)
            {
                Hub.Message("Can't place the " + p.Name + " here" + (_spot?.Refused != null ? ": " + _spot.Refused : "") + ".");
                return; // stay in the mode
            }
            var spot = _spot;
            Stop(null);
            string why = Placements.Place(p, spot);
            Hub.Message(why == null ? "Placed: " + p.Name + ". Walk up to it and press F." : "Can't place the " + p.Name + " here: " + why + ".");
        }

        /// <summary>Ends the mode (and says why, when given).</summary>
        public static void Stop(string why)
        {
            DropPreview();
            if (_canvas != null) UnityEngine.Object.Destroy(_canvas);
            _canvas = null;
            if (_item != null && why != null)
            {
                Plugin.Logger.LogInfo("[SFM-ACCEPT] placing: " + _item.Id + " ended (" + why + ")");
                if (why != "a menu opened") Hub.Message("Placing ended: " + why + ".");
            }
            _item = null;
            _spot = null;
            Status = "off";
        }

        // --- where -------------------------------------------------------------------------------------------------------------

        private static PlaceSpot FindSpot()
        {
            var p = _item;
            // The copy must not be part of what the mod measures (WallRestraint's depth probe saw it as a bump in the wall); it is
            // shown again in the same frame (ShowSpot).
            if (_preview != null && _preview.Root != null) _preview.Root.gameObject.SetActive(false);
            if (p.FindSpotAt == null)
            {
                // A mod without the aim API: its own spot in front of her (asked less often: it may log every call).
                if (_spot != null && Time.unscaledTime < _nextFallback) return _spot;
                _nextFallback = Time.unscaledTime + 0.5f;
                return p.FindSpot != null ? p.FindSpot() : PlaceSpot.InFront(1f);
            }
            if (!Aim(out var aim, out string why)) return PlaceSpot.No(why);
            aim.Turn = _turn;
            var spot = p.FindSpotAt(aim) ?? PlaceSpot.No("not here");
            if (spot.Refused != null && !spot.HasPosition)
            {
                // Refused without a position: the red copy at the aimed point - on the floor facing her, on a wall facing out at
                // the floor's height below it (where wall devices start).
                var at = aim.OnFloor ? aim.OnTheFloor() : OnTheWall(aim);
                return PlaceSpot.No(spot.Refused, at.Position, at.Rotation);
            }
            return spot;
        }

        private static PlaceSpot OnTheWall(PlaceAim aim)
        {
            Vector3 n = FlatOr(aim.Normal, -aim.Forward);
            Vector3 at = aim.Point;
            int mask = ~((1 << 6) | (1 << 7) | (1 << IgnoreRaycast) | (1 << Icons.Layer));
            if (Physics.Raycast(at + n * 0.3f, Vector3.down, out RaycastHit floor, 3f, mask, QueryTriggerInteraction.Ignore)) at.y = floor.point.y;
            return new PlaceSpot { Position = at, Rotation = Quaternion.LookRotation(n, Vector3.up) };
        }

        private static Vector3 FlatOr(Vector3 v, Vector3 fallback)
        {
            Vector3 flat = Vector3.ProjectOnPlane(v, Vector3.up);
            return flat.sqrMagnitude > 0.01f ? flat.normalized : fallback;
        }

        /// <summary>The point the ray through the view's centre hits, within <see cref="MaxDistance"/> of her. She is ignored (the
        /// game's third-person camera keeps her at the centre; the user: "just ignore her"): every collider under her object is
        /// skipped, as are the preview (Ignore Raycast) and triggers.</summary>
        private static bool Aim(out PlaceAim aim, out string why)
        {
            aim = null;
            why = null;
            var cam = Camera.main;
            var her = PlayerController.Instance.transform;
            if (cam == null) { why = "no view"; return false; }
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            int mask = ~((1 << 6) | (1 << 7) | (1 << IgnoreRaycast) | (1 << Icons.Layer));
            if (!FirstHitNotHer(ray, MaxDistance + 10f, mask, her, out RaycastHit hit)) { _aimHit = "-"; why = "look at the floor or a wall nearby"; return false; }
            _aimHit = hit.collider.name;
            Vector3 flat = Vector3.ProjectOnPlane(hit.point - her.position, Vector3.up);
            if (flat.magnitude > MaxDistance) { why = "too far from her (at most " + MaxDistance.ToString("0") + " m)"; return false; }
            Vector3 forward = flat.sqrMagnitude > 0.04f ? flat.normalized : Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            aim = new PlaceAim { Point = hit.point, Normal = hit.normal, Forward = forward };
            return true;
        }

        private static bool FirstHitNotHer(Ray ray, float distance, int mask, Transform her, out RaycastHit first)
        {
            first = default;
            var hits = Physics.RaycastAll(ray, distance, mask, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider.transform.IsChildOf(her)) continue;
                if (!found || h.distance < first.distance) { first = h; found = true; }
            }
            return found;
        }

        // --- the preview ------------------------------------------------------------------------------------------------------

        private static void ShowSpot()
        {
            bool ok = _spot != null && _spot.Refused == null;
            _line.text = ok ? "Fits here" : "Not here: " + (_spot?.Refused ?? "-");
            _line.color = ok ? new Color(0.55f, 0.95f, 0.6f, 1f) : new Color(1f, 0.55f, 0.5f, 1f);
            Status = "placing " + _item.Id + ": " + _line.text + " (aim: " + _aimHit + ")";
            // No position (nothing aimed at, too far): no copy.
            bool shown = _spot != null && (_spot.Refused == null || _spot.HasPosition);
            if (!shown) { if (_preview != null) _preview.Root.gameObject.SetActive(false); return; }
            // A refusal keeps the last copy's model (its data may need a good spot) and turns it red.
            if (_preview == null || (ok && _previewData != (_spot.Data ?? ""))) BuildPreview(_spot);
            if (_preview == null) return;
            _preview.Root.gameObject.SetActive(true);
            _preview.Root.SetPositionAndRotation(_spot.Position, _spot.Rotation);
            Tint(ok);
        }

        private static void BuildPreview(PlaceSpot spot)
        {
            DropPreview();
            var record = new PlacedRecord { Kind = _item.Id, Stage = Placements.Stage ?? "", Data = spot.Data ?? "" };
            var q = spot.Rotation.normalized;
            record.Position[0] = spot.Position.x; record.Position[1] = spot.Position.y; record.Position[2] = spot.Position.z;
            record.Rotation[0] = q.x; record.Rotation[1] = q.y; record.Rotation[2] = q.z; record.Rotation[3] = q.w;
            var placed = new Placed(_item, record);
            var root = new GameObject("FMF placing preview " + _item.Id);
            root.transform.SetPositionAndRotation(spot.Position, spot.Rotation);
            placed.Root = root.transform;
            try { _item.Show(placed); }
            catch (Exception e)
            {
                Plugin.Fail(_item.Id + ".Show (preview)", e);
                UnityEngine.Object.Destroy(root);
                return;
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = IgnoreRaycast;
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials;
                int n = Math.Max(1, src.Length);
                var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(n);
                for (int i = 0; i < n; i++) mats[i] = PreviewMaterial(i < src.Length ? src[i] : null);
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            _preview = placed;
            _previewData = spot.Data ?? "";
            _tinted = null;
        }

        private static void DropPreview()
        {
            if (_preview == null) return;
            try { _item?.Hide?.Invoke(_preview); }
            catch (Exception e) { Plugin.Fail("preview hide", e); }
            if (_preview.Root != null)
            {
                _preview.Root.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(_preview.Root.gameObject);
            }
            foreach (var (m, _) in _outlined) if (m != null) UnityEngine.Object.Destroy(m);
            _outlined.Clear();
            _preview = null;
            _previewData = null;
        }

        // --- the look: an outline where the material has one, else see-through -------------------------------------------------

        private const float OutlineWidth = 12f; // Unity-Chan Toon Shader units (mm at close range); the game's handcuffs use 0.4
        private static readonly System.Collections.Generic.List<(Material Copy, Color Base)> _outlined = new System.Collections.Generic.List<(Material, Color)>();
        private static bool? _tinted;

        /// <summary>A part drawn with the game's toon shader (its handcuff material - what the restraint mods copy) keeps its look
        /// and gets a thick red / green outline (the shader's own outline pass, colour <c>_Outline_Color</c>). Anything else: a
        /// see-through tint (<c>Particles/Standard Unlit</c>, alpha blended - the Standard shader's fade mode drew magenta at
        /// some places).</summary>
        private static Material PreviewMaterial(Material source)
        {
            if (source != null && source.HasProperty("_Outline_Color") && source.HasProperty("_Outline_Width"))
            {
                var copy = new Material(source) { name = "FMF placing preview (outline)" };
                copy.SetFloat("_Outline_Width", Math.Max(source.GetFloat("_Outline_Width"), OutlineWidth));
                Color baseColor = copy.HasProperty("_BaseColor") ? copy.GetColor("_BaseColor") : Color.white;
                _outlined.Add((copy, baseColor));
                return copy;
            }
            if (_ghost == null) _ghost = GhostMaterial();
            return _ghost;
        }

        private static Material GhostMaterial()
        {
            var shader = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            var m = new Material(shader) { name = "FMF placing preview", hideFlags = HideFlags.DontUnloadUnusedAsset };
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_ALPHABLEND_ON");
            m.renderQueue = 3000;
            return m;
        }

        private static void Tint(bool ok)
        {
            if (_tinted == ok) return;
            _tinted = ok;
            var c = ok ? new Color(0.2f, 1f, 0.3f, 1f) : new Color(1f, 0.15f, 0.1f, 1f);
            if (_ghost != null) _ghost.color = new Color(c.r, c.g, c.b, 0.45f);
            foreach (var (m, baseColor) in _outlined)
            {
                if (m == null) continue;
                m.SetColor("_Outline_Color", c);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.Lerp(baseColor, c, 0.35f));
            }
        }

        // --- the hint line -----------------------------------------------------------------------------------------------------

        private static void BuildHud()
        {
            _canvas = new GameObject("FMF placing hud");
            UnityEngine.Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            var box = UiKit.Rect(_canvas.transform, "Box");
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0f);
            box.pivot = new Vector2(0.5f, 0f);
            box.anchoredPosition = new Vector2(0f, 150f);
            box.sizeDelta = new Vector2(900f, 92f);
            UiKit.Fill(box, new Color(0.055f, 0.075f, 0.12f, 0.85f));
            UiKit.Frame(box.gameObject, new Color(0.63f, 0.75f, 0.9f, 0.25f), 1f);
            // The crosshair where the aim is.
            var cross = UiKit.Rect(_canvas.transform, "Crosshair");
            cross.anchorMin = cross.anchorMax = new Vector2(0.5f, 0.5f);
            cross.pivot = new Vector2(0.5f, 0.5f);
            cross.anchoredPosition = Vector2.zero;
            cross.sizeDelta = new Vector2(30f, 30f);
            foreach (var (w, h) in new[] { (30f, 3f), (3f, 30f) })
            {
                var bar = UiKit.Rect(cross, "Bar");
                bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0.5f, 0.5f);
                bar.anchoredPosition = Vector2.zero;
                bar.sizeDelta = new Vector2(w, h);
                UiKit.Fill(bar, new Color(1f, 1f, 1f, 0.85f));
                UiKit.Frame(bar.gameObject, new Color(0f, 0f, 0f, 0.6f), 1f);
            }
            _title = UiKit.Label(box, "Title", "Placing " + _item.Name + ":  aim with the cross  ·  ← / → turn  ·  Enter place  ·  Backspace cancel", 18, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(_title.rectTransform, 10, 8, 880, 36);
            _line = UiKit.Label(box, "Line", "", 20, UiKit.Text, TextAlignmentOptions.Center);
            UiKit.Place(_line.rectTransform, 10, 46, 880, 38);
        }
    }
}
