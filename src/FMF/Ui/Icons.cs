using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FMF.Ui
{
    /// <summary>
    /// Item icons, rendered off-screen once and cached on disk (<c>BepInEx/cache/FMF/icons/&lt;id&gt;.png</c>; rendered again when the
    /// item's source file is newer). The subject is drawn on layer 31 (unnamed, not in the main camera's mask) far below the map by
    /// a disabled camera with a transparent background, rendered with <c>Camera.Render</c> into a temporary RenderTexture and read
    /// back. Never throws: no icon on failure.
    /// </summary>
    internal static class Icons
    {
        public const int Layer = 31;
        public const int Size = 128;
        private static readonly Dictionary<string, Texture2D> _loaded = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        public static string Status = "-";

        public static string Folder => Path.Combine(Paths.CachePath, "FMF", "icons");

        /// <param name="build">makes the subject (mesh in its own space, front towards +Z) when no fresh cached icon exists</param>
        public static Texture2D Get(string itemId, string sourceFile, Func<(Mesh Mesh, Material Material, Vector3 Focus, float Radius)> build)
        {
            if (_loaded.TryGetValue(itemId, out var known) && known != null) return known;
            string file = Path.Combine(Folder, Sanitize(itemId) + ".png");
            try
            {
                if (File.Exists(file) && (sourceFile == null || File.GetLastWriteTimeUtc(file) >= File.GetLastWriteTimeUtc(sourceFile)))
                {
                    var cached = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "FMF icon " + itemId };
                    if (ImageConversion.LoadImage(cached, new Il2CppStructArray<byte>(File.ReadAllBytes(file)), false))
                    {
                        cached.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        Plugin.Logger.LogInfo("[SFM-ACCEPT] icon: " + itemId + " from the cache");
                        return _loaded[itemId] = cached;
                    }
                }
                var watch = Stopwatch.StartNew();
                var (mesh, material, focus, radius) = build();
                if (mesh == null) return null;
                var tex = Render(mesh, material, focus, radius);
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(file, ImageConversion.EncodeToPNG(tex));
                watch.Stop();
                Status = itemId + " rendered in " + watch.ElapsedMilliseconds + " ms";
                Plugin.Logger.LogInfo("[SFM-ACCEPT] icon: " + itemId + " rendered in " + watch.ElapsedMilliseconds + " ms -> " + file);
                return _loaded[itemId] = tex;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("[SFM-ACCEPT] icon: " + itemId + " failed: " + e.Message);
                return _loaded[itemId] = null;
            }
        }

        /// <param name="focus">the point to frame, in the mesh's space</param>
        /// <param name="radius">how much around it must fit</param>
        private static Texture2D Render(Mesh mesh, Material material, Vector3 focus, float radius)
        {
            var subject = new GameObject("FMF icon subject") { layer = Layer };
            subject.transform.position = new Vector3(0f, -500f, 0f);
            subject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = subject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var center = subject.transform.position + focus;
            radius = Mathf.Max(radius, 0.01f);

            var camObject = new GameObject("FMF icon camera");
            var cam = camObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.fieldOfView = 20f;
            float distance = radius / Mathf.Sin(10f * Mathf.Deg2Rad) * 1.05f;
            cam.nearClipPlane = Mathf.Max(0.01f, distance - radius * 1.5f);
            cam.farClipPlane = distance + 50f; // parts outside the framed one (a leash) may reach far back
            cam.transform.position = center + new Vector3(0.35f, 0.25f, 1f).normalized * distance;
            cam.transform.LookAt(center);

            // Its own light (only layer 31): far below the map no light of the scene reaches it.
            var lightObject = new GameObject("FMF icon light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.cullingMask = 1 << Layer;
            light.shadows = LightShadows.None;
            lightObject.transform.rotation = Quaternion.LookRotation(center - (cam.transform.position + new Vector3(0f, distance * 0.5f, 0f)));

            var rt = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "FMF icon" };
                tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                tex.Apply();
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return tex;
            }
            finally
            {
                RenderTexture.active = previous;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(camObject);
                UnityEngine.Object.Destroy(lightObject);
                UnityEngine.Object.Destroy(subject);
            }
        }

        private static string Sanitize(string id)
        {
            var chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), chars[i]) >= 0 || chars[i] == '/') chars[i] = '_';
            return new string(chars);
        }
    }
}
