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
    /// <summary>One mesh of an icon's subject: its materials (one per submesh) and its place in the subject's space. Meshes made
    /// for the icon (<see cref="Owned"/>) are destroyed after rendering.</summary>
    internal sealed class IconPiece
    {
        public Mesh Mesh;
        public Il2CppReferenceArray<Material> Materials;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
        public bool Owned;
    }

    internal static class Icons
    {
        public const int Layer = 31;
        public const int Size = 128;
        private static readonly Dictionary<string, Texture2D> _loaded = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        public static string Status = "-";

        public static string Folder => Path.Combine(Paths.CachePath, "FMF", "icons");

        /// <param name="build">makes the subject (mesh in its own space, front towards +Z) when no fresh cached icon exists</param>
        public static Texture2D Get(string itemId, string sourceFile, Func<(Mesh Mesh, Material Material, Vector3 Focus, float Radius)> build) =>
            Get(itemId, sourceFile, () =>
            {
                var (mesh, material, focus, radius) = build();
                var pieces = new List<IconPiece>();
                if (mesh != null) pieces.Add(new IconPiece { Mesh = mesh, Materials = new Il2CppReferenceArray<Material>(new[] { material }) });
                return (pieces, focus, radius);
            });

        /// <param name="build">the subject as pieces (front towards +Z), the point to frame and how much around it must fit</param>
        public static Texture2D Get(string itemId, string sourceFile, Func<(List<IconPiece> Pieces, Vector3 Focus, float Radius)> build)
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
                var (pieces, focus, radius) = build();
                if (pieces == null || pieces.Count == 0) return _loaded[itemId] = null;
                Texture2D tex;
                try { tex = Render(pieces, focus, radius); }
                finally { foreach (var piece in pieces) if (piece.Owned && piece.Mesh != null) UnityEngine.Object.Destroy(piece.Mesh); }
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
        private static Texture2D Render(List<IconPiece> pieces, Vector3 focus, float radius)
        {
            var subject = new GameObject("FMF icon subject") { layer = Layer };
            subject.transform.position = new Vector3(0f, -500f, 0f);
            foreach (var piece in pieces)
            {
                var go = new GameObject("piece") { layer = Layer };
                go.transform.SetParent(subject.transform, false);
                go.transform.localPosition = piece.Position;
                go.transform.localRotation = piece.Rotation;
                go.transform.localScale = piece.Scale;
                go.AddComponent<MeshFilter>().sharedMesh = piece.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = piece.Materials;
            }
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
                // Off at once: Destroy waits for the end of the frame, and the next icon of the same frame would be drawn with this
                // subject and light still there (observed 2026-11-27: a ribbon's icon showed the scarf and necktie rendered before it,
                // and the added lights washed the clothes out).
                camObject.SetActive(false);
                lightObject.SetActive(false);
                subject.SetActive(false);
                UnityEngine.Object.Destroy(camObject);
                UnityEngine.Object.Destroy(lightObject);
                UnityEngine.Object.Destroy(subject);
            }
        }

        /// <summary>Live reload: the item's icon is made again when next asked for (memory and disk cache dropped).</summary>
        public static void Forget(string itemId)
        {
            _loaded.Remove(itemId);
            try
            {
                string file = Path.Combine(Folder, Sanitize(itemId) + ".png");
                if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("icon: " + itemId + " cache not removed: " + e.Message); }
        }

        /// <summary>Settings > FMF "Redraw item pictures": every icon is made again when next shown (memory and disk cache dropped).
        /// Returns how many cached files were removed.</summary>
        public static int ForgetAll()
        {
            _loaded.Clear();
            int n = 0;
            try
            {
                if (Directory.Exists(Folder))
                    foreach (string f in Directory.GetFiles(Folder, "*.png")) { File.Delete(f); n++; }
            }
            catch (Exception e) { Plugin.Logger.LogWarning("icon: cache not fully removed: " + e.Message); }
            Plugin.Logger.LogInfo("[SFM-ACCEPT] icon: all pictures forgotten (" + n + " files)");
            return n;
        }

        /// <summary>A soft light spot behind item pictures, so dark clothes (black latex, a dark jacket) stand out from the dark card.</summary>
        public static Texture2D Backdrop
        {
            get
            {
                if (_backdrop != null) return _backdrop;
                const int n = 64;
                var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "FMF icon backdrop", wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                        float a = 0.30f * (1f - r * r) * (1f - r * r);
                        pixels[y * n + x] = new Color(0.80f, 0.85f, 0.95f, a);
                    }
                tex.SetPixels(pixels);
                tex.Apply();
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return _backdrop = tex;
            }
        }
        private static Texture2D _backdrop;

        private static string Sanitize(string id)
        {
            var chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), chars[i]) >= 0 || chars[i] == '/') chars[i] = '_';
            return new string(chars);
        }
    }
}
