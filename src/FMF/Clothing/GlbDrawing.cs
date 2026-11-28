using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BepInEx;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Logic;
using FMF.Logic.Gltf;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace FMF.Clothing
{
    /// <summary>
    /// Draws a Cosplay Loader outfit on her: the GLB's skinned part (<see cref="SkinnedPart.FirstSkinned"/>, Cosplay Loader's rule),
    /// mirrored into Unity's axes, bound to her body renderer's bones by name with the game's own bind poses (<see cref="Rebind"/>;
    /// joints she lacks become proxy bones under her bones), as a <c>SkinnedMeshRenderer</c> under the item's body object (which the
    /// game switches on while she wears it). Material from the pack's spec (ModMaterials): its shader when the game has it, else
    /// <c>Standard</c> as Cosplay Loader falls back (the game has no lilToon; her body uses Unity-Chan Toon Shader). Built when the
    /// item is first shown; the GLB, spec table and textures are cached. Never throws: a failure is logged once, nothing is drawn.
    /// </summary>
    internal static class GlbDrawing
    {
        private sealed class Model
        {
            public SkinnedPart Part; // in Unity's axes, UVs flipped for LoadImage
            public string Error;
            public long ReadMs;
        }

        private static readonly Dictionary<string, Model> _models = new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, ClMaterialSpec> _specs;
        private static readonly List<KeyValuePair<string, SkinnedMeshRenderer>> _drawn = new List<KeyValuePair<string, SkinnedMeshRenderer>>();
        public static string Status = "nothing drawn yet";

        public static string MaterialsRoot => Path.Combine(Paths.PluginPath, "ModMaterials");

        /// <summary>How an item looks: its model and material, whatever its source.</summary>
        internal sealed class Look
        {
            public string ItemId, GlbPath, SpecName, BaseColorPath;
            public ClMaterialSpec Spec;
        }

        private static Look LookOf(ClOutfit outfit)
        {
            ClMaterialSpec spec = null;
            if (outfit.MaterialRef != null) Specs().TryGetValue(outfit.MaterialRef, out spec);
            return new Look
            {
                ItemId = outfit.ItemId,
                GlbPath = GlbPath(outfit),
                SpecName = outfit.MaterialRef,
                Spec = spec,
                BaseColorPath = outfit.BaseColor != null ? Path.GetFullPath(Path.Combine(outfit.FolderPath, outfit.BaseColor)) : null,
            };
        }

        private static Look LookOf(Logic.Packs.PackItem item) =>
            new Look { ItemId = item.Def.Id, GlbPath = item.ModelPath, Spec = item.Material, SpecName = item.Material != null ? "inline" : null };

        public static GameObject Build(Transform bodyObject, ClOutfit outfit) => Build(bodyObject, LookOf(outfit));

        public static GameObject Build(Transform bodyObject, Logic.Packs.PackItem item) => Build(bodyObject, LookOf(item));

        internal static GameObject Build(Transform bodyObject, Look outfit)
        {
            var total = Stopwatch.StartNew();
            var model = Load(outfit.GlbPath);
            if (model.Error != null) return Fail(outfit, model.Error);

            var avatar = bodyObject.GetComponentInParent<PlayerAvatarObjectReferencer>();
            var body = avatar == null ? null : avatar.bodyMeshRenderer;
            if (body == null || body.sharedMesh == null) return Fail(outfit, "her body renderer was not found");
            var bodyBones = body.bones;
            var bodyBind = body.sharedMesh.bindposes;
            var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var binds = new Dictionary<string, float[]>(StringComparer.Ordinal);
            for (int i = 0; i < bodyBones.Length && i < bodyBind.Length; i++)
            {
                var b = bodyBones[i];
                if (b == null || bones.ContainsKey(b.name)) continue;
                bones[b.name] = b;
                binds[b.name] = ToFloats(bodyBind[i]);
            }

            var bindWatch = Stopwatch.StartNew();
            var part = model.Part;
            Rebind plan;
            try { plan = Rebind.Plan(part, binds); }
            catch (GltfException e) { return Fail(outfit, e.Message); }
            int n = part.JointNames.Length;
            var jointBones = new Transform[n];
            Transform BoneOf(int j)
            {
                if (jointBones[j] != null) return jointBones[j];
                if (plan.Target[j] != null) return jointBones[j] = bones[plan.Target[j]];
                var parent = plan.ProxyParent[j] >= 0 ? BoneOf(plan.ProxyParent[j]) : bones[plan.ProxyParentBone[j]];
                var go = new GameObject("FMF " + outfit.ItemId + " " + part.JointNames[j]);
                go.transform.SetParent(parent, false);
                SetLocal(go.transform, Mat4.At(plan.ProxyLocal, j));
                return jointBones[j] = go.transform;
            }
            for (int j = 0; j < n; j++) BoneOf(j);
            bindWatch.Stop();

            var meshWatch = Stopwatch.StartNew();
            var mesh = BuildMesh(outfit, part, plan);
            meshWatch.Stop();

            var materialWatch = Stopwatch.StartNew();
            var material = BuildMaterial(outfit, out string materialNote);
            materialWatch.Stop();

            var draw = new GameObject("FMF draw");
            draw.layer = bodyObject.gameObject.layer;
            draw.transform.SetParent(bodyObject, false);
            var smr = draw.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            var boneArray = new Il2CppReferenceArray<Transform>(n);
            for (int j = 0; j < n; j++) boneArray[j] = jointBones[j];
            smr.bones = boneArray;
            smr.rootBone = jointBones[plan.RootJoint];
            smr.quality = SkinQuality.Bone4;
            smr.updateWhenOffscreen = true;
            smr.sharedMaterial = material;
            total.Stop();
            _drawn.RemoveAll(kv => kv.Value == null);
            _drawn.Add(new KeyValuePair<string, SkinnedMeshRenderer>(outfit.ItemId, smr));

            Status = "drawn " + outfit.ItemId;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] drawn: " + outfit.ItemId + " - " + part.VertexCount + " vertices, " + part.Triangles.Length / 3 + " triangles, " +
                                  plan.Mapped + " joints on her bones + " + plan.Proxies + " proxies (root " + plan.Target[plan.RootJoint] + "), bind spread " +
                                  plan.Spread.ToString("0.0000") + "; material: " + materialNote + "; read " + model.ReadMs + " ms, bind " + bindWatch.ElapsedMilliseconds +
                                  " ms, mesh " + meshWatch.ElapsedMilliseconds + " ms, material " + materialWatch.ElapsedMilliseconds + " ms, total " + total.ElapsedMilliseconds + " ms");
            return draw;
        }

        public static string Follow()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _drawn)
            {
                var smr = kv.Value;
                if (smr == null || !smr.gameObject.activeInHierarchy) continue;
                Transform neck = null;
                foreach (var b in smr.bones) if (b != null && b.name == "Neck") { neck = b; break; }
                if (neck == null) continue;
                var root = smr.rootBone != null ? smr.rootBone.root : smr.transform.root;
                var player = smr.GetComponentInParent<Animator>();
                var frame = player != null ? player.transform : root;
                var offset = Quaternion.Inverse(frame.rotation) * (smr.bounds.center - neck.position);
                var p = neck.position;
                sb.Append(kv.Key).Append(": offset ").Append(offset.x.ToString("0.000")).Append(' ').Append(offset.y.ToString("0.000")).Append(' ').Append(offset.z.ToString("0.000"))
                  .Append(" at neck ").Append(p.x.ToString("0.00")).Append(' ').Append(p.y.ToString("0.00")).Append(' ').Append(p.z.ToString("0.00")).Append("; ");
            }
            return sb.Length == 0 ? "nothing shown" : sb.ToString();
        }

        /// <summary>Her body renderer's bone names, or null outside a stage.</summary>
        public static HashSet<string> HerBones()
        {
            var player = PlayerController.Instance;
            var avatar = player == null || player.Pca == null ? null : player.Pca.Animator;
            var body = avatar == null ? null : avatar.GetComponent<PlayerAvatarObjectReferencer>()?.bodyMeshRenderer;
            if (body == null) return null;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in body.bones) if (b != null) names.Add(b.name);
            return names;
        }

        /// <summary>The outfit's slot, guessed from the body regions its model is skinned to (only joints named like her bones count).</summary>
        public static Logic.Core.Slot SlotOf(ClOutfit outfit)
        {
            var model = Load(GlbPath(outfit));
            if (model.Error != null) return Logic.Core.Slot.Accessories;
            var part = model.Part;
            return Logic.Core.SlotGuess.FromWeights(part.JointNames, part.Joints, part.Weights, null);
        }

        public static string GlbPath(ClOutfit outfit) => Path.GetFullPath(Path.Combine(outfit.FolderPath, outfit.Glb));

        /// <summary>
        /// The outfit in its own rest pose as a plain mesh (Unity axes, front towards +Z) with its material - for icons - and the
        /// part to frame: the vertices whose heaviest joint is one of her bones (a collar, not its leash on proxy bones); all
        /// vertices when none is or her skeleton is not known.
        /// </summary>
        public static (Mesh Mesh, Material Material, Vector3 Focus, float Radius) IconSubject(ClOutfit outfit, ICollection<string> herBones) =>
            IconSubject(LookOf(outfit), herBones);

        public static (Mesh Mesh, Material Material, Vector3 Focus, float Radius) IconSubject(Logic.Packs.PackItem item, ICollection<string> herBones) =>
            IconSubject(LookOf(item), herBones);

        internal static (Mesh Mesh, Material Material, Vector3 Focus, float Radius) IconSubject(Look outfit, ICollection<string> herBones)
        {
            var model = Load(outfit.GlbPath);
            if (model.Error != null) { Plugin.Logger.LogWarning("icon: " + outfit.ItemId + ": " + model.Error); return (null, null, Vector3.zero, 0f); }
            var part = model.Part;
            var posed = part.RestPosed();
            int n = part.VertexCount;
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int pass = 0; pass < 2 && lo.x == float.MaxValue; pass++)
                for (int v = 0; v < n; v++)
                {
                    int heaviest = 0;
                    for (int k = 1; k < 4; k++) if (part.Weights[v * 4 + k] > part.Weights[v * 4 + heaviest]) heaviest = k;
                    if (pass == 0 && (herBones == null || !herBones.Contains(part.JointNames[part.Joints[v * 4 + heaviest]]))) continue;
                    var p = new Vector3(posed[v * 3], posed[v * 3 + 1], posed[v * 3 + 2]);
                    lo = Vector3.Min(lo, p);
                    hi = Vector3.Max(hi, p);
                }
            var focus = (lo + hi) * 0.5f;
            float radius = Mathf.Max((hi - lo).magnitude * 0.5f, 0.01f);
            var mesh = new Mesh { name = "FMF icon " + outfit.ItemId };
            if (n > 65000) mesh.indexFormat = IndexFormat.UInt32;
            var vertices = new Il2CppStructArray<Vector3>(n);
            for (int v = 0; v < n; v++) vertices[v] = new Vector3(posed[v * 3], posed[v * 3 + 1], posed[v * 3 + 2]);
            mesh.vertices = vertices;
            if (part.Uv0 != null)
            {
                var uv = new Il2CppStructArray<Vector2>(n);
                for (int v = 0; v < n; v++) uv[v] = new Vector2(part.Uv0[v * 2], part.Uv0[v * 2 + 1]);
                mesh.uv = uv;
            }
            var triangles = new Il2CppStructArray<int>(part.Triangles.Length);
            for (int i = 0; i < part.Triangles.Length; i++) triangles[i] = part.Triangles[i];
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return (mesh, BuildMaterial(outfit, out _), focus, radius);
        }

        private static GameObject Fail(Look outfit, string why)
        {
            Status = "failed " + outfit.ItemId;
            Plugin.Logger.LogWarning("[SFM-ACCEPT] drawn: " + outfit.ItemId + " not drawn: " + why);
            return null;
        }

        /// <summary>Live reload: models and textures read from under <paramref name="folder"/> are read again next time. (The old
        /// textures stay alive while drawings built before use them.)</summary>
        public static void Forget(string folder)
        {
            string prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var key in _models.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()) _models.Remove(key);
            foreach (var key in _textures.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()) _textures.Remove(key);
        }

        private static Model Load(string glbPath)
        {
            if (_models.TryGetValue(glbPath, out var cached)) return cached;
            var model = new Model();
            var watch = Stopwatch.StartNew();
            try
            {
                string dir = Path.GetDirectoryName(glbPath);
                var data = GltfData.FromGlb(File.ReadAllBytes(glbPath), rel => File.Exists(Path.Combine(dir, rel)) ? File.ReadAllBytes(Path.Combine(dir, rel)) : null);
                var part = SkinnedPart.FirstSkinned(data);
                part.Positions = UnityAxes.Points(part.Positions);
                part.Triangles = UnityAxes.Triangles(part.Triangles);
                part.InverseBind = UnityAxes.Matrices(part.InverseBind);
                part.JointRestWorld = UnityAxes.Matrices(part.JointRestWorld);
                if (part.Uv0 != null) part.Uv0 = UnityAxes.FlipV(part.Uv0);
                part.Normals = null; // recalculated, as Cosplay Loader does
                part.Tangents = null;
                model.Part = part;
            }
            catch (GltfException e) { model.Error = e.Message; }
            catch (IOException e) { model.Error = "cannot read the model: " + e.Message; }
            watch.Stop();
            model.ReadMs = watch.ElapsedMilliseconds;
            _models[glbPath] = model;
            return model;
        }

        private static Mesh BuildMesh(Look outfit, SkinnedPart part, Rebind plan)
        {
            int n = part.VertexCount;
            var mesh = new Mesh { name = "FMF " + outfit.ItemId };
            if (n > 65000) mesh.indexFormat = IndexFormat.UInt32;
            var vertices = new Il2CppStructArray<Vector3>(n);
            for (int v = 0; v < n; v++) vertices[v] = new Vector3(plan.Positions[v * 3], plan.Positions[v * 3 + 1], plan.Positions[v * 3 + 2]);
            mesh.vertices = vertices;
            if (part.Uv0 != null)
            {
                var uv = new Il2CppStructArray<Vector2>(n);
                for (int v = 0; v < n; v++) uv[v] = new Vector2(part.Uv0[v * 2], part.Uv0[v * 2 + 1]);
                mesh.uv = uv;
            }
            var weights = new Il2CppStructArray<BoneWeight>(n);
            var order = new int[4];
            for (int v = 0; v < n; v++)
            {
                for (int k = 0; k < 4; k++) order[k] = k;
                Array.Sort(order, (a, b) => part.Weights[v * 4 + b].CompareTo(part.Weights[v * 4 + a])); // heaviest first
                var w = new BoneWeight
                {
                    m_BoneIndex0 = part.Joints[v * 4 + order[0]], m_Weight0 = part.Weights[v * 4 + order[0]],
                    m_BoneIndex1 = part.Joints[v * 4 + order[1]], m_Weight1 = part.Weights[v * 4 + order[1]],
                    m_BoneIndex2 = part.Joints[v * 4 + order[2]], m_Weight2 = part.Weights[v * 4 + order[2]],
                    m_BoneIndex3 = part.Joints[v * 4 + order[3]], m_Weight3 = part.Weights[v * 4 + order[3]],
                };
                weights[v] = w;
            }
            mesh.boneWeights = weights;
            var triangles = new Il2CppStructArray<int>(part.Triangles.Length);
            for (int i = 0; i < part.Triangles.Length; i++) triangles[i] = part.Triangles[i];
            mesh.triangles = triangles;
            int joints = part.JointNames.Length;
            var bindposes = new Il2CppStructArray<Matrix4x4>(joints);
            for (int j = 0; j < joints; j++) bindposes[j] = ToMatrix(plan.Bindposes, j * 16);
            mesh.bindposes = bindposes;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return mesh;
        }

        private static Material BuildMaterial(Look outfit, out string note)
        {
            var spec = outfit.Spec;
            string wanted = spec?.Shader;
            var shader = string.IsNullOrEmpty(wanted) ? null : Shader.Find(wanted);
            bool fallback = shader == null;
            if (fallback) shader = Shader.Find("Standard");
            var mat = new Material(shader) { name = "FMF " + outfit.ItemId };
            mat.hideFlags = HideFlags.DontUnloadUnusedAsset;
            int textures = 0, values = 0, skipped = 0;
            if (spec != null)
            {
                foreach (var kv in spec.Textures)
                {
                    if (!mat.HasProperty(kv.Key)) { skipped++; continue; }
                    var tex = Texture(kv.Value, linear: kv.Key == "_BumpMap");
                    if (tex == null) { skipped++; continue; }
                    mat.SetTexture(kv.Key, tex);
                    textures++;
                }
                foreach (var kv in spec.Colors)
                    if (mat.HasProperty(kv.Key)) { mat.SetColor(kv.Key, new Color(kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3])); values++; } else skipped++;
                foreach (var kv in spec.Floats)
                    if (mat.HasProperty(kv.Key)) { mat.SetFloat(kv.Key, kv.Value); values++; } else skipped++;
                foreach (var kv in spec.Vectors)
                    if (mat.HasProperty(kv.Key)) { mat.SetVector(kv.Key, new Vector4(kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3])); values++; } else skipped++;
                foreach (string k in spec.Keywords) mat.EnableKeyword(k);
                if (spec.DoubleSided && mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0);
                if (spec.Transparent) mat.renderQueue = spec.RenderQueue > 0 ? spec.RenderQueue : 3000;
                else if (spec.RenderQueue > 0) mat.renderQueue = spec.RenderQueue;
            }
            else if (outfit.BaseColorPath != null)
            {
                var tex = Texture(outfit.BaseColorPath, linear: false);
                if (tex != null) { mat.SetTexture("_MainTex", tex); textures++; }
            }
            // Standard reads its normal map only with this keyword (Cosplay Loader does not set it).
            if (shader.name == "Standard" && mat.HasProperty("_BumpMap") && mat.GetTexture("_BumpMap") != null) mat.EnableKeyword("_NORMALMAP");
            note = (spec == null ? (outfit.SpecName != null ? "spec '" + outfit.SpecName + "' not found, " : "no spec, ") : "") +
                   shader.name + (fallback && wanted != null ? " (" + wanted + " is not in the game)" : "") + ", " + textures + " textures, " + values + " values, " + skipped + " not on the shader";
            return mat;
        }

        private static Dictionary<string, ClMaterialSpec> Specs()
        {
            if (_specs != null) return _specs;
            var files = new List<string>();
            if (Directory.Exists(MaterialsRoot))
            {
                files.AddRange(Directory.GetFiles(MaterialsRoot, "*.json", SearchOption.TopDirectoryOnly));
                foreach (string dir in Directory.GetDirectories(MaterialsRoot, "*", SearchOption.TopDirectoryOnly))
                    files.AddRange(Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly));
            }
            var notes = new List<string>();
            _specs = ClMaterials.Index(files, File.ReadAllText, notes);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] materials: " + _specs.Count + " specs in ModMaterials" + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")" : ""));
            return _specs;
        }

        private static Texture2D Texture(string path, bool linear)
        {
            string key = path + (linear ? "|linear" : "");
            if (_textures.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = null;
            try
            {
                var bytes = File.ReadAllBytes(path);
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = "FMF " + Path.GetFileName(path) };
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes), true))
                {
                    Plugin.Logger.LogWarning("drawn: " + path + " is not a PNG / JPEG the game can read");
                    tex = null;
                }
                else tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            catch (IOException e) { Plugin.Logger.LogWarning("drawn: cannot read " + path + ": " + e.Message); tex = null; }
            _textures[key] = tex;
            return tex;
        }

        private static float[] ToFloats(Matrix4x4 m) => new[]
        {
            m.m00, m.m10, m.m20, m.m30,
            m.m01, m.m11, m.m21, m.m31,
            m.m02, m.m12, m.m22, m.m32,
            m.m03, m.m13, m.m23, m.m33,
        };

        private static Matrix4x4 ToMatrix(float[] f, int at)
        {
            var m = new Matrix4x4();
            m.m00 = f[at + 0]; m.m10 = f[at + 1]; m.m20 = f[at + 2]; m.m30 = f[at + 3];
            m.m01 = f[at + 4]; m.m11 = f[at + 5]; m.m21 = f[at + 6]; m.m31 = f[at + 7];
            m.m02 = f[at + 8]; m.m12 = f[at + 9]; m.m22 = f[at + 10]; m.m32 = f[at + 11];
            m.m03 = f[at + 12]; m.m13 = f[at + 13]; m.m23 = f[at + 14]; m.m33 = f[at + 15];
            return m;
        }

        /// <summary>A transform's local position, rotation and scale from an affine matrix (no shear).</summary>
        private static void SetLocal(Transform t, float[] m)
        {
            var x = new Vector3(m[0], m[1], m[2]);
            var y = new Vector3(m[4], m[5], m[6]);
            var z = new Vector3(m[8], m[9], m[10]);
            float sx = x.magnitude, sy = y.magnitude, sz = z.magnitude;
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) sx = -sx;
            t.localPosition = new Vector3(m[12], m[13], m[14]);
            t.localRotation = sy > 0 && sz > 0 ? Quaternion.LookRotation(z / sz, y / sy) : Quaternion.identity;
            t.localScale = new Vector3(sx, sy, sz);
        }
    }
}
