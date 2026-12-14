using ExposureUnnoticed2.Object3D.Player.Scripts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// A live picture of her inside an FMF screen: a second camera that sees only her layers (Player 6, PlayerFace 7), renders into
    /// a RenderTexture shown by a RawImage, and orbits her (<see cref="Turn"/>). The game's main camera is not touched; the camera
    /// lives only while the screen is open. (Built-in pipeline: <c>GraphicsSettings.currentRenderPipeline</c> is null.)
    /// Mouse on the picture: drag turns her (and looks from above / below), the wheel zooms, a right drag moves the view (kept on her
    /// body, so she can't get lost), a middle click puts the view back.
    /// </summary>
    internal sealed class Preview
    {
        public const int HerLayers = (1 << 6) | (1 << 7);
        private GameObject _cameraObject;
        private Camera _camera;
        private RenderTexture _texture;
        private const float StartDistance = 4.2f, MinDistance = 1.0f, MaxDistance = 6.5f;
        private const float StartPitch = 2f, MinPitch = -15f, MaxPitch = 70f;
        private const float TargetHeight = 0.82f; // whole body with raised arms (a yoke) in a 536 x 376 box
        // How far a right drag may move the point looked at: across her +-0.6 m, from her feet to above her head.
        private const float PanSide = 0.6f, PanDown = -0.8f, PanUp = 0.95f;
        private float _yaw; // 0 = in front of her
        private float _pitch = StartPitch, _distance = StartDistance;
        private Vector2 _pan; // x: along the camera's right, y: up (metres)
        private int _drag; // 0 none, 1 turning (left button), 2 moving (right button)
        private Vector2 _last;
        public RawImage Image { get; private set; }
        /// <summary>A drag on the picture is going on (a right button press there is not a right click on an item).</summary>
        public bool Dragging => _drag != 0;

        public static Preview Create(Transform parent, Vector2 position, Vector2 size)
        {
            var p = new Preview();
            p._texture = new RenderTexture((int)size.x * 2, (int)size.y * 2, 24, RenderTextureFormat.ARGB32) { name = "FMF Preview", antiAliasing = 4 };
            p._texture.Create();
            var go = new GameObject("FMF Preview");
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            p.Image = go.AddComponent<RawImage>();
            p.Image.texture = p._texture;
            p.Image.raycastTarget = true; // to tell whether the mouse is on the picture (not on a button above it)
            var hint = UiKit.Label(rt, "MouseHint", "drag turn  ·  wheel zoom  ·  right drag move  ·  middle click reset", 12, new Color(0.66f, 0.71f, 0.78f, 0.55f), TMPro.TextAlignmentOptions.Bottom);
            UiKit.Stretch(hint.rectTransform, 70, 0, 70, 6);
            hint.raycastTarget = false;

            p._cameraObject = new GameObject("FMF Preview Camera");
            p._camera = p._cameraObject.AddComponent<Camera>();
            p._camera.targetTexture = p._texture;
            p._camera.cullingMask = HerLayers;
            p._camera.clearFlags = CameraClearFlags.SolidColor;
            p._camera.backgroundColor = new Color(0.12f, 0.13f, 0.17f, 1f);
            p._camera.fieldOfView = 26f;
            p._camera.nearClipPlane = 0.1f;
            p._camera.farClipPlane = 30f;
            p._camera.depth = -50f;
            p.Tick();
            return p;
        }

        public void Turn(float degrees) => _yaw += degrees;

        /// <summary>The view as it starts: in front of her, the whole body.</summary>
        public void ResetView()
        {
            _yaw = 0f;
            _pitch = StartPitch;
            _distance = StartDistance;
            _pan = Vector2.zero;
        }

        /// <summary>Keeps the camera on her (called every frame while the screen is open).</summary>
        public void Tick()
        {
            if (_camera == null) return;
            try { MouseInput(); }
            catch (System.Exception e) { Plugin.Fail("preview mouse", e); _drag = 0; }
            Place();
        }

        /// <summary>Puts the camera where the view says.</summary>
        private void Place()
        {
            if (_camera == null) return;
            var player = PlayerController.Instance;
            var avatar = player == null || player.Pca == null ? null : player.Pca.Animator;
            if (avatar == null) return;
            var her = avatar.transform;
            var orbit = Quaternion.Euler(-_pitch, her.eulerAngles.y + _yaw, 0f);
            var right = orbit * Vector3.left; // the camera looks back along -forward, so its right is the orbit's left
            var target = her.position + Vector3.up * (TargetHeight + _pan.y) + right * _pan.x;
            _camera.transform.position = target + orbit * Vector3.forward * _distance;
            _camera.transform.LookAt(target);
        }

        private void MouseInput()
        {
            var mouse = Mouse.current;
            if (mouse == null || Image == null) return;
            var pos = mouse.position.ReadValue();
            if (_drag == 0)
            {
                _last = pos;
                if (!Over(pos)) return;
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f) _distance = Mathf.Clamp(_distance * (wheel > 0f ? 0.88f : 1f / 0.88f), MinDistance, MaxDistance);
                if (mouse.leftButton.wasPressedThisFrame) _drag = 1;
                else if (mouse.rightButton.wasPressedThisFrame) _drag = 2;
                else if (mouse.middleButton.wasPressedThisFrame) ResetView();
                return;
            }
            bool held = _drag == 1 ? mouse.leftButton.isPressed : mouse.rightButton.isPressed;
            if (!held) { _drag = 0; return; }
            var d = pos - _last;
            _last = pos;
            if (_drag == 1)
            {
                _yaw += d.x * 0.4f;
                _pitch = Mathf.Clamp(_pitch - d.y * 0.3f, MinPitch, MaxPitch);
            }
            else
            {
                // Metres per screen pixel at her distance, so she follows the mouse.
                float height = ScreenHeight();
                float perPixel = height <= 1f ? 0.004f : 2f * _distance * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / height;
                _pan.x = Mathf.Clamp(_pan.x - d.x * perPixel, -PanSide, PanSide);
                _pan.y = Mathf.Clamp(_pan.y - d.y * perPixel, PanDown, PanUp);
            }
        }

        /// <summary>The mouse is on the picture itself (the topmost UI there), not on a button drawn over it.</summary>
        private bool Over(Vector2 screen)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || !Image.isActiveAndEnabled) return false;
            var data = new UnityEngine.EventSystems.PointerEventData(es) { position = screen };
            var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(data, hits);
            return hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.Pointer == Image.gameObject.Pointer;
        }

        /// <summary>The picture's height in screen pixels.</summary>
        private float ScreenHeight()
        {
            var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
            Image.rectTransform.GetWorldCorners(corners);
            var canvas = Image.canvas;
            var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return Mathf.Abs(RectTransformUtility.WorldToScreenPoint(cam, corners[1]).y - RectTransformUtility.WorldToScreenPoint(cam, corners[0]).y);
        }

        /// <summary>The picture from the start view (in front of her, the whole body - however the player turned or zoomed it), as a new
        /// texture (the caller destroys it); null without a camera. The player's view is put back afterwards.</summary>
        public Texture2D Snapshot()
        {
            if (_texture == null || _camera == null) return null;
            var previous = RenderTexture.active;
            float yaw = _yaw, pitch = _pitch, distance = _distance;
            var pan = _pan;
            try
            {
                ResetView();
                Place();
                _camera.Render();
                RenderTexture.active = _texture;
                var tex = new Texture2D(_texture.width, _texture.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, _texture.width, _texture.height), 0, 0);
                tex.Apply();
                return tex;
            }
            finally
            {
                RenderTexture.active = previous;
                _yaw = yaw; _pitch = pitch; _distance = distance; _pan = pan;
                Place();
            }
        }

        public void Destroy()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (_cameraObject != null) Object.Destroy(_cameraObject);
            if (_texture != null) { _texture.Release(); Object.Destroy(_texture); }
            _camera = null;
        }
    }
}
