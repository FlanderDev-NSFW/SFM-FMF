using ExposureUnnoticed2.Object3D.Player.Scripts;
using UnityEngine;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// A live picture of her inside an FMF screen: a second camera that sees only her layers (Player 6, PlayerFace 7), renders into
    /// a RenderTexture shown by a RawImage, and orbits her (<see cref="Turn"/>). The game's main camera is not touched; the camera
    /// lives only while the screen is open. (Built-in pipeline: <c>GraphicsSettings.currentRenderPipeline</c> is null.)
    /// </summary>
    internal sealed class Preview
    {
        public const int HerLayers = (1 << 6) | (1 << 7);
        private GameObject _cameraObject;
        private Camera _camera;
        private RenderTexture _texture;
        private float _yaw; // 0 = in front of her
        public RawImage Image { get; private set; }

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
            p.Image.raycastTarget = false;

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

        /// <summary>Keeps the camera on her (called every frame while the screen is open).</summary>
        public void Tick()
        {
            if (_camera == null) return;
            var player = PlayerController.Instance;
            var avatar = player == null || player.Pca == null ? null : player.Pca.Animator;
            if (avatar == null) return;
            var her = avatar.transform;
            var target = her.position + Vector3.up * 0.82f; // whole body with raised arms (a yoke) in a 536 x 376 box
            var dir = Quaternion.Euler(0f, her.eulerAngles.y + _yaw, 0f) * Vector3.forward;
            _camera.transform.position = target + dir * 4.2f + Vector3.up * 0.15f;
            _camera.transform.LookAt(target);
        }

        /// <summary>The picture as it was last rendered, as a new texture (the caller destroys it); null without a camera.</summary>
        public Texture2D Snapshot()
        {
            if (_texture == null || _camera == null) return null;
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = _texture;
                var tex = new Texture2D(_texture.width, _texture.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, _texture.width, _texture.height), 0, 0);
                tex.Apply();
                return tex;
            }
            finally { RenderTexture.active = previous; }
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
