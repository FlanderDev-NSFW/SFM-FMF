using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace FMF.Logic.Gltf
{
    // The parts of a glTF 2.0 document that FMF uses (Khronos glTF 2.0 specification, "Properties Reference"). Indices that
    // are not set are -1. Defaults are the specification's.

    public sealed class GltfBuffer { public int ByteLength; public string Uri; }

    public sealed class GltfBufferView { public int Buffer; public int ByteOffset; public int ByteLength; public int ByteStride; }

    public sealed class GltfSparse
    {
        public int Count;
        public int IndicesView, IndicesOffset, IndicesComponentType;
        public int ValuesView, ValuesOffset;
    }

    public sealed class GltfAccessor
    {
        public int BufferView = -1, ByteOffset, ComponentType, Count;
        public bool Normalized;
        public string Type;
        public GltfSparse Sparse;
        public float[] Min, Max;

        /// <summary>Components per element: SCALAR 1, VEC2 2, VEC3 3, VEC4 4, MAT2 4, MAT3 9, MAT4 16.</summary>
        public int Components => Gltf.ComponentsOf(Type);
    }

    public sealed class GltfPrimitive
    {
        public Dictionary<string, int> Attributes = new Dictionary<string, int>();
        public int Indices = -1, Material = -1, Mode = 4;
        public List<Dictionary<string, int>> Targets = new List<Dictionary<string, int>>();
    }

    public sealed class GltfMesh
    {
        public string Name;
        public List<GltfPrimitive> Primitives = new List<GltfPrimitive>();
        /// <summary>Morph target names from <c>extras.targetNames</c> (a common exporter convention, not part of the spec).</summary>
        public string[] TargetNames;
    }

    public sealed class GltfNode
    {
        public string Name;
        public int[] Children = Array.Empty<int>();
        public int Mesh = -1, Skin = -1;
        /// <summary>16 floats, column-major, or null when the node uses translation / rotation / scale.</summary>
        public float[] Matrix;
        public float[] Translation = { 0, 0, 0 }, Rotation = { 0, 0, 0, 1 }, Scale = { 1, 1, 1 };
    }

    public sealed class GltfSkin { public string Name; public int[] Joints = Array.Empty<int>(); public int InverseBindMatrices = -1, Skeleton = -1; }

    public sealed class GltfTextureRef { public int Index = -1, TexCoord; public float Scale = 1; }

    public sealed class GltfMaterial
    {
        public string Name;
        public float[] BaseColorFactor = { 1, 1, 1, 1 };
        public float Metallic = 1, Roughness = 1;
        public GltfTextureRef BaseColorTexture, MetallicRoughnessTexture, NormalTexture, OcclusionTexture, EmissiveTexture;
        public float[] EmissiveFactor = { 0, 0, 0 };
        public string AlphaMode = "OPAQUE";
        public float AlphaCutoff = 0.5f;
        public bool DoubleSided, Unlit;
    }

    public sealed class GltfTexture { public int Source = -1, Sampler = -1; }

    public sealed class GltfImage { public string Name, Uri, MimeType; public int BufferView = -1; }

    public sealed class GltfSampler { public int MagFilter, MinFilter, WrapS = 10497, WrapT = 10497; }

    /// <summary>
    /// A glTF 2.0 document's JSON as plain objects, references checked (an index that points nowhere is an error naming the
    /// property, e.g. "nodes[3].mesh = 7, but there are 2 meshes"). Written from the specification. Verified: unit tests.
    /// </summary>
    public sealed class GltfModel
    {
        public string Version, Generator;
        public List<GltfBuffer> Buffers = new List<GltfBuffer>();
        public List<GltfBufferView> BufferViews = new List<GltfBufferView>();
        public List<GltfAccessor> Accessors = new List<GltfAccessor>();
        public List<GltfMesh> Meshes = new List<GltfMesh>();
        public List<GltfNode> Nodes = new List<GltfNode>();
        public List<GltfSkin> Skins = new List<GltfSkin>();
        public List<GltfMaterial> Materials = new List<GltfMaterial>();
        public List<GltfTexture> Textures = new List<GltfTexture>();
        public List<GltfImage> Images = new List<GltfImage>();
        public List<GltfSampler> Samplers = new List<GltfSampler>();
        public List<int[]> Scenes = new List<int[]>();
        public int Scene = -1;

        public static GltfModel Parse(string json)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException e) { throw new GltfException("the JSON is not valid: " + e.Message); }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new GltfException("the JSON is not an object");
                var m = new GltfModel();
                if (root.TryGetProperty("asset", out var asset) && asset.ValueKind == JsonValueKind.Object)
                {
                    m.Version = Str(asset, "version", "asset");
                    m.Generator = Str(asset, "generator", "asset");
                }
                if (m.Version == null) throw new GltfException("asset.version is missing");
                if (!m.Version.StartsWith("2.", StringComparison.Ordinal)) throw new GltfException("glTF version " + m.Version + " (only 2.x is supported)");

                Each(root, "buffers", (e, at) => m.Buffers.Add(new GltfBuffer { ByteLength = Int(e, "byteLength", at, -1, true), Uri = Str(e, "uri", at) }));
                Each(root, "bufferViews", (e, at) => m.BufferViews.Add(new GltfBufferView
                {
                    Buffer = Int(e, "buffer", at, -1, true),
                    ByteOffset = Int(e, "byteOffset", at, 0),
                    ByteLength = Int(e, "byteLength", at, -1, true),
                    ByteStride = Int(e, "byteStride", at, 0),
                }));
                Each(root, "accessors", (e, at) => m.Accessors.Add(ParseAccessor(e, at)));
                Each(root, "meshes", (e, at) => m.Meshes.Add(ParseMesh(e, at)));
                Each(root, "nodes", (e, at) => m.Nodes.Add(ParseNode(e, at)));
                Each(root, "skins", (e, at) => m.Skins.Add(new GltfSkin
                {
                    Name = Str(e, "name", at),
                    Joints = Ints(e, "joints", at, true),
                    InverseBindMatrices = Int(e, "inverseBindMatrices", at, -1),
                    Skeleton = Int(e, "skeleton", at, -1),
                }));
                Each(root, "materials", (e, at) => m.Materials.Add(ParseMaterial(e, at)));
                Each(root, "textures", (e, at) => m.Textures.Add(new GltfTexture { Source = Int(e, "source", at, -1), Sampler = Int(e, "sampler", at, -1) }));
                Each(root, "images", (e, at) => m.Images.Add(new GltfImage
                {
                    Name = Str(e, "name", at),
                    Uri = Str(e, "uri", at),
                    MimeType = Str(e, "mimeType", at),
                    BufferView = Int(e, "bufferView", at, -1),
                }));
                Each(root, "samplers", (e, at) => m.Samplers.Add(new GltfSampler
                {
                    MagFilter = Int(e, "magFilter", at, 0),
                    MinFilter = Int(e, "minFilter", at, 0),
                    WrapS = Int(e, "wrapS", at, 10497),
                    WrapT = Int(e, "wrapT", at, 10497),
                }));
                Each(root, "scenes", (e, at) => m.Scenes.Add(Ints(e, "nodes", at, false)));
                m.Scene = Int(root, "scene", "", -1);
                m.CheckReferences();
                return m;
            }
        }

        private static GltfAccessor ParseAccessor(JsonElement e, string at)
        {
            var a = new GltfAccessor
            {
                BufferView = Int(e, "bufferView", at, -1),
                ByteOffset = Int(e, "byteOffset", at, 0),
                ComponentType = Int(e, "componentType", at, -1, true),
                Normalized = Bool(e, "normalized", at, false),
                Count = Int(e, "count", at, -1, true),
                Type = Str(e, "type", at) ?? throw new GltfException(at + ".type is missing"),
                Min = Floats(e, "min", at),
                Max = Floats(e, "max", at),
            };
            if (Gltf.ComponentsOf(a.Type) == 0) throw new GltfException(at + ".type '" + a.Type + "' is not a glTF type");
            if (Gltf.SizeOf(a.ComponentType) == 0) throw new GltfException(at + ".componentType " + a.ComponentType + " is not a glTF component type");
            if (e.TryGetProperty("sparse", out var s) && s.ValueKind == JsonValueKind.Object)
            {
                string sat = at + ".sparse";
                var idx = Obj(s, "indices", sat);
                var val = Obj(s, "values", sat);
                a.Sparse = new GltfSparse
                {
                    Count = Int(s, "count", sat, -1, true),
                    IndicesView = Int(idx, "bufferView", sat + ".indices", -1, true),
                    IndicesOffset = Int(idx, "byteOffset", sat + ".indices", 0),
                    IndicesComponentType = Int(idx, "componentType", sat + ".indices", -1, true),
                    ValuesView = Int(val, "bufferView", sat + ".values", -1, true),
                    ValuesOffset = Int(val, "byteOffset", sat + ".values", 0),
                };
            }
            return a;
        }

        private static GltfMesh ParseMesh(JsonElement e, string at)
        {
            var mesh = new GltfMesh { Name = Str(e, "name", at) };
            Each(e, "primitives", (p, pat) =>
            {
                var prim = new GltfPrimitive { Indices = Int(p, "indices", pat, -1), Material = Int(p, "material", pat, -1), Mode = Int(p, "mode", pat, 4) };
                prim.Attributes = IntMap(Obj(p, "attributes", pat), pat + ".attributes");
                Each(p, "targets", (t, tat) => prim.Targets.Add(IntMap(t, tat)), pat);
                mesh.Primitives.Add(prim);
            }, at);
            if (mesh.Primitives.Count == 0) throw new GltfException(at + " has no primitives");
            if (e.TryGetProperty("extras", out var extras) && extras.ValueKind == JsonValueKind.Object &&
                extras.TryGetProperty("targetNames", out var names) && names.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var n in names.EnumerateArray()) list.Add(n.ValueKind == JsonValueKind.String ? n.GetString() : null);
                mesh.TargetNames = list.ToArray();
            }
            return mesh;
        }

        private static GltfNode ParseNode(JsonElement e, string at)
        {
            var n = new GltfNode
            {
                Name = Str(e, "name", at),
                Children = Ints(e, "children", at, false),
                Mesh = Int(e, "mesh", at, -1),
                Skin = Int(e, "skin", at, -1),
                Matrix = Floats(e, "matrix", at),
            };
            n.Translation = Floats(e, "translation", at) ?? n.Translation;
            n.Rotation = Floats(e, "rotation", at) ?? n.Rotation;
            n.Scale = Floats(e, "scale", at) ?? n.Scale;
            if (n.Matrix != null && n.Matrix.Length != 16) throw new GltfException(at + ".matrix has " + n.Matrix.Length + " numbers, not 16");
            if (n.Translation.Length != 3 || n.Scale.Length != 3 || n.Rotation.Length != 4) throw new GltfException(at + ": translation / rotation / scale of the wrong length");
            return n;
        }

        private static GltfMaterial ParseMaterial(JsonElement e, string at)
        {
            var m = new GltfMaterial
            {
                Name = Str(e, "name", at),
                NormalTexture = TexRef(e, "normalTexture", at),
                OcclusionTexture = TexRef(e, "occlusionTexture", at),
                EmissiveTexture = TexRef(e, "emissiveTexture", at),
                AlphaMode = Str(e, "alphaMode", at) ?? "OPAQUE",
                AlphaCutoff = Float(e, "alphaCutoff", at, 0.5f),
                DoubleSided = Bool(e, "doubleSided", at, false),
            };
            m.EmissiveFactor = Floats(e, "emissiveFactor", at) ?? m.EmissiveFactor;
            if (e.TryGetProperty("pbrMetallicRoughness", out var pbr) && pbr.ValueKind == JsonValueKind.Object)
            {
                string pat = at + ".pbrMetallicRoughness";
                m.BaseColorFactor = Floats(pbr, "baseColorFactor", pat) ?? m.BaseColorFactor;
                m.Metallic = Float(pbr, "metallicFactor", pat, 1);
                m.Roughness = Float(pbr, "roughnessFactor", pat, 1);
                m.BaseColorTexture = TexRef(pbr, "baseColorTexture", pat);
                m.MetallicRoughnessTexture = TexRef(pbr, "metallicRoughnessTexture", pat);
            }
            if (e.TryGetProperty("extensions", out var ext) && ext.ValueKind == JsonValueKind.Object)
                m.Unlit = ext.TryGetProperty("KHR_materials_unlit", out _);
            return m;
        }

        private static GltfTextureRef TexRef(JsonElement e, string name, string at)
        {
            if (!e.TryGetProperty(name, out var t) || t.ValueKind != JsonValueKind.Object) return null;
            string tat = at + "." + name;
            float scale = t.TryGetProperty("scale", out _) ? Float(t, "scale", tat, 1) : Float(t, "strength", tat, 1);
            return new GltfTextureRef { Index = Int(t, "index", tat, -1, true), TexCoord = Int(t, "texCoord", tat, 0), Scale = scale };
        }

        private void CheckReferences()
        {
            void Ref(int index, int count, string what, string at, string name)
            {
                if (index != -1 && (index < 0 || index >= count))
                    throw new GltfException((at.Length == 0 ? "" : at + ".") + name + " = " + index + ", but " + what + " has " + count + (count == 1 ? " entry" : " entries"));
            }
            for (int i = 0; i < BufferViews.Count; i++)
            {
                var v = BufferViews[i];
                string at = "bufferViews[" + i + "]";
                if (v.Buffer < 0) throw new GltfException(at + ".buffer = " + v.Buffer);
                Ref(v.Buffer, Buffers.Count, "buffers", at, "buffer");
                if (v.ByteOffset < 0 || v.ByteLength < 0 || (long)v.ByteOffset + v.ByteLength > Buffers[v.Buffer].ByteLength)
                    throw new GltfException(at + " (bytes " + v.ByteOffset + ".." + ((long)v.ByteOffset + v.ByteLength) + ") runs past its buffer (" + Buffers[v.Buffer].ByteLength + " bytes)");
                if (v.ByteStride != 0 && (v.ByteStride < 4 || v.ByteStride > 252 || v.ByteStride % 4 != 0))
                    throw new GltfException(at + ".byteStride " + v.ByteStride + " (must be 4..252, a multiple of 4)");
            }
            for (int i = 0; i < Accessors.Count; i++)
            {
                var a = Accessors[i];
                string at = "accessors[" + i + "]";
                Ref(a.BufferView, BufferViews.Count, "bufferViews", at, "bufferView");
                if (a.Sparse != null)
                {
                    Ref(a.Sparse.IndicesView, BufferViews.Count, "bufferViews", at + ".sparse.indices", "bufferView");
                    Ref(a.Sparse.ValuesView, BufferViews.Count, "bufferViews", at + ".sparse.values", "bufferView");
                }
            }
            for (int i = 0; i < Meshes.Count; i++)
                for (int p = 0; p < Meshes[i].Primitives.Count; p++)
                {
                    var prim = Meshes[i].Primitives[p];
                    string at = "meshes[" + i + "].primitives[" + p + "]";
                    foreach (var kv in prim.Attributes) Ref(kv.Value, Accessors.Count, "accessors", at + ".attributes", kv.Key);
                    Ref(prim.Indices, Accessors.Count, "accessors", at, "indices");
                    Ref(prim.Material, Materials.Count, "materials", at, "material");
                    for (int t = 0; t < prim.Targets.Count; t++)
                        foreach (var kv in prim.Targets[t]) Ref(kv.Value, Accessors.Count, "accessors", at + ".targets[" + t + "]", kv.Key);
                }
            for (int i = 0; i < Nodes.Count; i++)
            {
                var n = Nodes[i];
                string at = "nodes[" + i + "]";
                Ref(n.Mesh, Meshes.Count, "meshes", at, "mesh");
                Ref(n.Skin, Skins.Count, "skins", at, "skin");
                foreach (int c in n.Children) Ref(c, Nodes.Count, "nodes", at, "children");
            }
            for (int i = 0; i < Skins.Count; i++)
            {
                string at = "skins[" + i + "]";
                foreach (int j in Skins[i].Joints) Ref(j, Nodes.Count, "nodes", at, "joints");
                Ref(Skins[i].InverseBindMatrices, Accessors.Count, "accessors", at, "inverseBindMatrices");
                Ref(Skins[i].Skeleton, Nodes.Count, "nodes", at, "skeleton");
            }
            for (int i = 0; i < Textures.Count; i++)
            {
                Ref(Textures[i].Source, Images.Count, "images", "textures[" + i + "]", "source");
                Ref(Textures[i].Sampler, Samplers.Count, "samplers", "textures[" + i + "]", "sampler");
            }
            for (int i = 0; i < Images.Count; i++) Ref(Images[i].BufferView, BufferViews.Count, "bufferViews", "images[" + i + "]", "bufferView");
            for (int i = 0; i < Scenes.Count; i++) foreach (int n in Scenes[i]) Ref(n, Nodes.Count, "nodes", "scenes[" + i + "]", "nodes");
            Ref(Scene, Scenes.Count, "scenes", "", "scene");
        }

        // --- JSON helpers: wrong types are errors that name the property.

        private static void Each(JsonElement e, string name, Action<JsonElement, string> read, string at = "")
        {
            if (!e.TryGetProperty(name, out var arr)) return;
            string full = at.Length == 0 ? name : at + "." + name;
            if (arr.ValueKind != JsonValueKind.Array) throw new GltfException(full + " is not a list");
            int i = 0;
            foreach (var item in arr.EnumerateArray())
            {
                string iat = full + "[" + i++ + "]";
                if (item.ValueKind != JsonValueKind.Object) throw new GltfException(iat + " is not an object");
                read(item, iat);
            }
        }

        private static JsonElement Obj(JsonElement e, string name, string at)
        {
            if (!e.TryGetProperty(name, out var o) || o.ValueKind != JsonValueKind.Object) throw new GltfException(at + "." + name + " is missing");
            return o;
        }

        private static string Str(JsonElement e, string name, string at)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
            if (v.ValueKind != JsonValueKind.String) throw new GltfException(at + "." + name + " is not text");
            return v.GetString();
        }

        private static int Int(JsonElement e, string name, string at, int fallback, bool required = false)
        {
            if (!e.TryGetProperty(name, out var v))
            {
                if (required) throw new GltfException((at.Length == 0 ? "" : at + ".") + name + " is missing");
                return fallback;
            }
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int i)) throw new GltfException((at.Length == 0 ? "" : at + ".") + name + " is not a whole number");
            return i;
        }

        private static float Float(JsonElement e, string name, string at, float fallback)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind != JsonValueKind.Number) throw new GltfException(at + "." + name + " is not a number");
            return v.GetSingle();
        }

        private static bool Bool(JsonElement e, string name, string at, bool fallback)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            throw new GltfException(at + "." + name + " is not true / false");
        }

        private static int[] Ints(JsonElement e, string name, string at, bool required)
        {
            if (!e.TryGetProperty(name, out var arr))
            {
                if (required) throw new GltfException(at + "." + name + " is missing");
                return Array.Empty<int>();
            }
            if (arr.ValueKind != JsonValueKind.Array) throw new GltfException(at + "." + name + " is not a list");
            var list = new List<int>();
            foreach (var v in arr.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int i)) throw new GltfException(at + "." + name + " holds something that is not a whole number");
                list.Add(i);
            }
            return list.ToArray();
        }

        private static float[] Floats(JsonElement e, string name, string at)
        {
            if (!e.TryGetProperty(name, out var arr)) return null;
            if (arr.ValueKind != JsonValueKind.Array) throw new GltfException(at + "." + name + " is not a list");
            var list = new List<float>();
            foreach (var v in arr.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Number) throw new GltfException(at + "." + name + " holds something that is not a number");
                list.Add(v.GetSingle());
            }
            return list.ToArray();
        }

        private static Dictionary<string, int> IntMap(JsonElement e, string at)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in e.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out int i)) throw new GltfException(at + "." + p.Name + " is not a whole number");
                map[p.Name] = i;
            }
            return map;
        }
    }

    /// <summary>glTF constants (specification, "Accessor Data Types").</summary>
    public static class Gltf
    {
        public const int Byte = 5120, UnsignedByte = 5121, Short = 5122, UnsignedShort = 5123, UnsignedInt = 5125, Float = 5126;

        public static int SizeOf(int componentType)
        {
            switch (componentType)
            {
                case Byte: case UnsignedByte: return 1;
                case Short: case UnsignedShort: return 2;
                case UnsignedInt: case Float: return 4;
                default: return 0;
            }
        }

        public static int ComponentsOf(string type)
        {
            switch (type)
            {
                case "SCALAR": return 1;
                case "VEC2": return 2;
                case "VEC3": return 3;
                case "VEC4": return 4;
                case "MAT2": return 4;
                case "MAT3": return 9;
                case "MAT4": return 16;
                default: return 0;
            }
        }

        internal static string Number(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
