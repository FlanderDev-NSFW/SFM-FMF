using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using FMF.Logic.Gltf;

namespace FMF.Tests
{
    internal static partial class Program
    {
        /// <summary>Builds a GLB: binary views first, then the JSON members after buffers / bufferViews.</summary>
        private sealed class GlbBuilder
        {
            private readonly MemoryStream _bin = new MemoryStream();
            private readonly List<string> _views = new List<string>();
            public int Views => _views.Count;

            public int View(byte[] data, int stride = 0, int extraLength = 0)
            {
                while (_bin.Length % 4 != 0) _bin.WriteByte(0);
                long offset = _bin.Length;
                _bin.Write(data, 0, data.Length);
                _views.Add("{\"buffer\":0,\"byteOffset\":" + offset + ",\"byteLength\":" + (data.Length + extraLength) + (stride > 0 ? ",\"byteStride\":" + stride : "") + "}");
                return _views.Count - 1;
            }

            public byte[] Build(string members, int bufferLengthExtra = 0)
            {
                while (_bin.Length % 4 != 0) _bin.WriteByte(0);
                string json = "{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":" + (_bin.Length + bufferLengthExtra) + "}],\"bufferViews\":[" +
                              string.Join(",", _views) + "]" + (members.Length > 0 ? "," + members : "") + "}";
                return Pack(Encoding.UTF8.GetBytes(json), _bin.ToArray());
            }

            public static byte[] Pack(byte[] json, byte[] bin)
            {
                int jpad = (4 - json.Length % 4) % 4;
                var ms = new MemoryStream();
                var w = new BinaryWriter(ms);
                w.Write(Encoding.ASCII.GetBytes("glTF"));
                w.Write(2u);
                w.Write(12 + 8 + json.Length + jpad + (bin.Length > 0 ? 8 + bin.Length : 0));
                w.Write(json.Length + jpad);
                w.Write(0x4E4F534Au);
                w.Write(json);
                for (int i = 0; i < jpad; i++) w.Write((byte)' ');
                if (bin.Length > 0)
                {
                    w.Write(bin.Length);
                    w.Write(0x004E4942u);
                    w.Write(bin);
                }
                return ms.ToArray();
            }
        }

        private static byte[] F32(params float[] v) { var b = new byte[v.Length * 4]; Buffer.BlockCopy(v, 0, b, 0, b.Length); return b; }
        private static byte[] U16(params int[] v) { var b = new byte[v.Length * 2]; for (int i = 0; i < v.Length; i++) { b[i * 2] = (byte)v[i]; b[i * 2 + 1] = (byte)(v[i] >> 8); } return b; }
        private static byte[] U8(params int[] v) => v.Select(x => (byte)x).ToArray();
        private static bool Near(float a, float b, float eps = 1e-5f) => Math.Abs(a - b) <= eps;

        private static readonly byte[] FakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        /// <summary>A skinned triangle: joints Hips (y 1) -> Spine (y 1.5), vertex 1 shared 128 / 127.</summary>
        private static byte[] SkinnedTriangle(string indicesJson = null, Func<GlbBuilder, string> extraAccessors = null, string primitiveExtra = "",
            int[] indices = null, int[] weights = null, int[] joints = null, string attributes = null)
        {
            var g = new GlbBuilder();
            int pos = g.View(F32(0, 0, 0, 1, 0, 0, 0, 1, 0));
            int uv = g.View(F32(0, 0, 1, 0, 0, 1));
            int jv = g.View(U8(joints ?? new[] { 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0 }));
            int wv = g.View(U8(weights ?? new[] { 255, 0, 0, 0, 128, 127, 0, 0, 255, 0, 0, 0 }));
            int iv = g.View(U16(indices ?? new[] { 0, 1, 2 }));
            int ibm = g.View(F32(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1, 0, 1, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1.5f, 0, 1));
            int img = g.View(FakePng);
            string acc =
                "{\"bufferView\":" + pos + ",\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"}," +
                "{\"bufferView\":" + uv + ",\"componentType\":5126,\"count\":3,\"type\":\"VEC2\"}," +
                "{\"bufferView\":" + jv + ",\"componentType\":5121,\"count\":3,\"type\":\"VEC4\"}," +
                "{\"bufferView\":" + wv + ",\"componentType\":5121,\"normalized\":true,\"count\":3,\"type\":\"VEC4\"}," +
                "{\"bufferView\":" + iv + ",\"componentType\":5123,\"count\":" + (indices?.Length ?? 3) + ",\"type\":\"SCALAR\"}," +
                "{\"bufferView\":" + ibm + ",\"componentType\":5126,\"count\":2,\"type\":\"MAT4\"}" +
                (extraAccessors != null ? "," + extraAccessors(g) : "");
            string attrs = attributes ?? "\"POSITION\":0,\"TEXCOORD_0\":1,\"JOINTS_0\":2,\"WEIGHTS_0\":3";
            return g.Build(
                "\"accessors\":[" + acc + "]," +
                "\"nodes\":[{\"name\":\"Armature\",\"children\":[1,2]},{\"name\":\"Hips\",\"translation\":[0,1,0],\"children\":[3]},{\"name\":\"Body\",\"mesh\":0,\"skin\":0},{\"name\":\"Spine\",\"translation\":[0,0.5,0]}]," +
                "\"skins\":[{\"joints\":[1,3],\"inverseBindMatrices\":5}]," +
                "\"meshes\":[{\"name\":\"Tri\",\"primitives\":[{\"attributes\":{" + attrs + "}," + (indicesJson ?? "\"indices\":4") + ",\"material\":0" + primitiveExtra + "}]}]," +
                "\"materials\":[{\"name\":\"M\",\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,0.5,0.25,1],\"baseColorTexture\":{\"index\":0}}}]," +
                "\"textures\":[{\"source\":0}],\"images\":[{\"bufferView\":" + img + ",\"mimeType\":\"image/png\"}]");
        }

        private static void ThrowsGltf(Action action, string expectedPart, string name)
        {
            try { action(); Console.WriteLine("        no error"); Check(false, name); }
            catch (GltfException e)
            {
                bool ok = e.Message.Contains(expectedPart);
                if (!ok) Console.WriteLine("        message: " + e.Message);
                Check(ok, name);
            }
            catch (Exception other) { Console.WriteLine("        got " + other.GetType().Name + ": " + other.Message); Check(false, name); }
        }

        private static void GltfTests()
        {
            Console.WriteLine("glTF reader");
            var data = GltfData.FromGlb(SkinnedTriangle());
            var part = SkinnedPart.FirstSkinned(data);
            Check(part.VertexCount == 3 && part.NodeName == "Body" && part.MeshName == "Tri" && part.Material == 0, "the first node with a mesh and a skin, its first primitive");
            Check(part.Positions.SequenceEqual(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) && part.Uv0.SequenceEqual(new float[] { 0, 0, 1, 0, 0, 1 }), "positions and UVs read");
            Check(part.Joints.Skip(4).Take(4).SequenceEqual(new[] { 0, 1, 0, 0 }) && Near(part.Weights[4], 128 / 255f) && Near(part.Weights[5], 127 / 255f) && part.Weights[0] == 1,
                "joints; normalized byte weights (128 / 127 of 255)");
            Check(part.JointNames.SequenceEqual(new[] { "Hips", "Spine" }) && part.JointParents.SequenceEqual(new[] { -1, 0 }), "joint names and parents (Armature is not a joint)");
            Check(Near(part.JointRestWorld[16 + 13], 1.5f) && Near(part.JointRestWorld[13], 1f), "rest pose: Spine at y 1.5 through Hips at y 1");
            Check(Near(part.InverseBind[16 + 13], -1.5f) && part.InverseBind.Length == 32, "inverse bind matrices");
            Check(part.Triangles.SequenceEqual(new[] { 0, 1, 2 }), "triangles from ushort indices");
            Check(part.RestPosed().Zip(part.Positions, (a, b) => Near(a, b)).All(ok => ok), "rest pose = bind pose here (rest world x inverse bind = identity): posed = stored");
            {
                var moved = SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle().ToArray()));
                moved.JointRestWorld[13] += 2; // Hips rest raised by 2: vertices weighted to Hips follow
                var p = moved.RestPosed();
                Check(Near(p[1], 2) && Near(p[4], 128 / 255f * 2) && Near(p[7], 1), "posed vertices follow their joints by weight");
            }
            Check(data.ImageBytes(0, null, out string mime).SequenceEqual(FakePng) && mime == "image/png", "an image inside the GLB");
            var mat = data.Model.Materials[0];
            Check(mat.Name == "M" && Near(mat.BaseColorFactor[1], 0.5f) && mat.BaseColorTexture.Index == 0 && mat.AlphaMode == "OPAQUE", "material read, defaults kept");

            // Uneven weights are scaled to sum 1.
            var uneven = SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(weights: new[] { 100, 0, 0, 0, 50, 50, 0, 0, 10, 0, 0, 0 })));
            Check(uneven.Weights[0] == 1 && Near(uneven.Weights[4], 0.5f) && uneven.Weights[8] == 1, "weights scaled to sum 1");

            // Interleaved: POSITION and TEXCOORD_0 in one view, stride 20.
            {
                var g = new GlbBuilder();
                var inter = new List<float>();
                float[] p = { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, t = { 0, 0, 1, 0, 0, 1 };
                for (int v = 0; v < 3; v++) { inter.AddRange(p.Skip(v * 3).Take(3)); inter.AddRange(t.Skip(v * 2).Take(2)); }
                int view = g.View(F32(inter.ToArray()), stride: 20);
                var d = GltfData.FromGlb(g.Build("\"accessors\":[{\"bufferView\":" + view + ",\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"},{\"bufferView\":" + view + ",\"byteOffset\":12,\"componentType\":5126,\"count\":3,\"type\":\"VEC2\"}]"));
                Check(d.Floats(0).SequenceEqual(p) && d.Floats(1).SequenceEqual(t), "interleaved attributes (byteStride 20)");
            }

            // Sparse: element 2 replaced; and a sparse accessor without a bufferView starts from zeros.
            {
                var g = new GlbBuilder();
                int baseView = g.View(F32(0, 0, 0, 1, 0, 0, 0, 1, 0));
                int idx = g.View(U8(2));
                int val = g.View(F32(5, 5, 5));
                string sparse = ",\"sparse\":{\"count\":1,\"indices\":{\"bufferView\":" + idx + ",\"componentType\":5121},\"values\":{\"bufferView\":" + val + "}}";
                var d = GltfData.FromGlb(g.Build("\"accessors\":[{\"bufferView\":" + baseView + ",\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"" + sparse + "},{\"componentType\":5126,\"count\":3,\"type\":\"VEC3\"" + sparse + "}]"));
                Check(d.Floats(0).SequenceEqual(new float[] { 0, 0, 0, 1, 0, 0, 5, 5, 5 }), "sparse values replace an element");
                Check(d.Floats(1).SequenceEqual(new float[] { 0, 0, 0, 0, 0, 0, 5, 5, 5 }), "sparse without a bufferView: zeros + the values");
            }

            // Normalized types and matrix column padding.
            {
                var g = new GlbBuilder();
                int us = g.View(U16(65535, 0, 32768, 0));
                int sb = g.View(U8(0x80, 0x7F, 0, 0));
                int m2 = g.View(U8(1, 2, 0, 0, 3, 4, 0, 0));
                var d = GltfData.FromGlb(g.Build("\"accessors\":[" +
                    "{\"bufferView\":" + us + ",\"componentType\":5123,\"normalized\":true,\"count\":1,\"type\":\"VEC4\"}," +
                    "{\"bufferView\":" + sb + ",\"componentType\":5120,\"normalized\":true,\"count\":1,\"type\":\"VEC2\"}," +
                    "{\"bufferView\":" + m2 + ",\"componentType\":5121,\"count\":1,\"type\":\"MAT2\"}]"));
                var u = d.Floats(0);
                Check(u[0] == 1 && Near(u[2], 32768 / 65535f), "normalized unsigned short");
                var s = d.Floats(1);
                Check(s[0] == -1 && s[1] == 1, "normalized byte: -128 -> -1, 127 -> 1");
                Check(d.Floats(2).SequenceEqual(new float[] { 1, 2, 3, 4 }), "MAT2 of bytes: columns padded to 4 bytes");
                ThrowsGltf(() => d.Ints(0), "normalized values", "Ints refuses a normalized accessor");
            }

            // Strips and fans become triangle lists (no indices: vertices in order).
            {
                byte[] Quad(int mode)
                {
                    var g = new GlbBuilder();
                    int pv = g.View(F32(0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0));
                    int jv = g.View(U8(new int[16]));
                    int wv = g.View(F32(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0));
                    return g.Build("\"accessors\":[{\"bufferView\":" + pv + ",\"componentType\":5126,\"count\":4,\"type\":\"VEC3\"},{\"bufferView\":" + jv + ",\"componentType\":5121,\"count\":4,\"type\":\"VEC4\"},{\"bufferView\":" + wv + ",\"componentType\":5126,\"count\":4,\"type\":\"VEC4\"}]," +
                                   "\"nodes\":[{\"name\":\"J\"},{\"mesh\":0,\"skin\":0}],\"skins\":[{\"joints\":[0]}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"JOINTS_0\":1,\"WEIGHTS_0\":2},\"mode\":" + mode + "}]}]");
                }
                Check(SkinnedPart.FirstSkinned(GltfData.FromGlb(Quad(5))).Triangles.SequenceEqual(new[] { 0, 1, 2, 1, 3, 2 }), "triangle strip -> (0 1 2) (1 3 2)");
                Check(SkinnedPart.FirstSkinned(GltfData.FromGlb(Quad(6))).Triangles.SequenceEqual(new[] { 1, 2, 0, 2, 3, 0 }), "triangle fan -> (1 2 0) (2 3 0)");
                var noIbm = SkinnedPart.FirstSkinned(GltfData.FromGlb(Quad(5)));
                ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(Quad(4))), "4 indices is not a whole number of triangles", "4 vertices as a triangle list refused");
                Check(noIbm.InverseBind.SequenceEqual(Mat4.Identity()) && noIbm.JointParents[0] == -1, "no inverse bind matrices: identity");
                ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(Quad(0))), "drawn as points", "points are refused, said so");
            }

            // Broken files: each says what and where.
            ThrowsGltf(() => GlbFile.Read(Encoding.ASCII.GetBytes("this is not a glb file")), "no 'glTF' header", "not a GLB");
            {
                var v1 = SkinnedTriangle();
                v1[4] = 1;
                ThrowsGltf(() => GlbFile.Read(v1), "version 1", "GLB version 1 refused");
                var cut = SkinnedTriangle();
                ThrowsGltf(() => GlbFile.Read(cut.Take(cut.Length - 8).ToArray()), "cut off", "a cut-off file");
            }
            ThrowsGltf(() => GltfData.FromGlb(GlbBuilder.Pack(Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"1.0\"}}"), Array.Empty<byte>())), "only 2.x", "glTF 1.0 refused");
            ThrowsGltf(() => GltfData.FromGlb(GlbBuilder.Pack(Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"},\"nodes\":[{\"mesh\":7}],\"meshes\":[]}"), Array.Empty<byte>())),
                "nodes[0].mesh = 7, but meshes has 0 entries", "a reference that points nowhere names the property");
            ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(indices: new[] { 0, 1, 5 }))), "uses vertex 5, but has 3", "an index past the vertices");
            ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(joints: new[] { 0, 0, 0, 0, 2, 0, 0, 0, 1, 0, 0, 0 }))), "uses joint 2, but the skin has 2", "a joint past the skin");
            ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(weights: new[] { 255, 0, 0, 0, 0, 0, 0, 0, 255, 0, 0, 0 }))), "vertex 1 has no weight", "a vertex without weight");
            ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(attributes: "\"POSITION\":0,\"JOINTS_0\":2"))), "has no WEIGHTS_0", "missing WEIGHTS_0 named");
            ThrowsGltf(() => SkinnedPart.FirstSkinned(GltfData.FromGlb(SkinnedTriangle(attributes: "\"POSITION\":0,\"JOINTS_0\":2,\"WEIGHTS_0\":3,\"TEXCOORD_0\":0"))), "TEXCOORD_0 is VEC3, not VEC2", "a wrong attribute type named");
            {
                var g = new GlbBuilder();
                int pv = g.View(F32(0, 0, 0, 1, 0, 0, 0, 1, 0));
                ThrowsGltf(() => GltfData.FromGlb(g.Build("\"accessors\":[{\"bufferView\":" + pv + ",\"componentType\":5126,\"count\":4,\"type\":\"VEC3\"}]")).Floats(0),
                    "runs past bufferViews[0]", "an accessor longer than its view");
                var g2 = new GlbBuilder();
                g2.View(F32(1, 2, 3), extraLength: 64);
                ThrowsGltf(() => GltfData.FromGlb(g2.Build("")), "runs past its buffer", "a view longer than its buffer");
                var g3 = new GlbBuilder();
                g3.View(F32(1, 2, 3));
                ThrowsGltf(() => GltfData.FromGlb(g3.Build("", bufferLengthExtra: 64)), "should have", "a buffer longer than the BIN chunk");
            }
            ThrowsGltf(() => GltfData.FromGlb(GlbBuilder.Pack(Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":4,\"uri\":\"../secret.bin\"}]}"), Array.Empty<byte>()), _ => new byte[4]),
                "outside the model's folder", "a uri outside the model's folder refused");
            {
                var d = GltfData.FromGlb(GlbBuilder.Pack(Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"},\"buffers\":[{\"byteLength\":12,\"uri\":\"data:application/octet-stream;base64," +
                    Convert.ToBase64String(F32(1, 2, 3)) + "\"}],\"bufferViews\":[{\"buffer\":0,\"byteLength\":12}],\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":1,\"type\":\"VEC3\"}]}"), Array.Empty<byte>()));
                Check(d.Floats(0).SequenceEqual(new float[] { 1, 2, 3 }), "a buffer as a base64 data URI");
            }

            // Unity's axes.
            {
                float s45 = (float)Math.Sqrt(0.5);
                float[] q = { 0, s45, 0, s45 }; // 90 degrees about +Y
                var m = Mat4.FromTrs(new float[] { 1, 2, 3 }, q, new float[] { 1, 1, 1 });
                Mat4.TransformPoint(m, 1, 0, 0, out float x, out float y, out float z);
                Check(Near(x, 1) && Near(y, 2) && Near(z, 2), "TRS: (1,0,0) turned 90 degrees about Y is (0,0,-1), moved by (1,2,3)");
                var mu = UnityAxes.Matrices(m);
                Mat4.TransformPoint(mu, -1, 0, 0, out float ux, out float uy, out float uz);
                Check(Near(ux, -x) && Near(uy, y) && Near(uz, z), "converted matrix moves the mirrored point to the mirrored result");
                var mq = Mat4.FromTrs(new float[] { 0, 0, 0 }, UnityAxes.Rotation(q), new float[] { 1, 1, 1 });
                var mm = UnityAxes.Matrices(Mat4.FromTrs(new float[] { 0, 0, 0 }, q, new float[] { 1, 1, 1 }));
                Check(mq.Zip(mm, (a, b) => Near(a, b)).All(ok => ok), "converted rotation = converted rotation matrix");
                Check(UnityAxes.Triangles(new[] { 0, 1, 2, 3, 4, 5 }).SequenceEqual(new[] { 0, 2, 1, 3, 5, 4 }) && UnityAxes.Points(new float[] { 1, 2, 3 }).SequenceEqual(new float[] { -1, 2, 3 }),
                    "winding swapped, X mirrored");
                Check(UnityAxes.Tangents(new float[] { 1, 2, 3, 1 }).SequenceEqual(new float[] { -1, 2, 3, -1 }) && UnityAxes.FlipV(new float[] { 0.25f, 0.25f }).SequenceEqual(new float[] { 0.25f, 0.75f }),
                    "tangent sign flipped; v flipped");
            }

            GltfPackTests();
            RebindTests();
            ClMaterialTests();
            CoreTests();
            PackTests();
        }

        /// <summary>The installed Cosplay Loader packs, read where a game folder is found (the kit's dev copy or SFM_GAME_DIR); never copied.</summary>
        private static void GltfPackTests()
        {
            string packs = FindModCosplays();
            if (packs == null)
            {
                Console.WriteLine("  SKIP  installed packs: no game folder with BepInEx/plugins/ModCosplays");
                return;
            }
            foreach (string glb in Directory.GetFiles(packs, "*.glb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(Path.GetDirectoryName(glb));
                var sw = Stopwatch.StartNew();
                SkinnedPart part;
                GltfData data;
                try
                {
                    data = GltfData.FromGlb(File.ReadAllBytes(glb));
                    part = SkinnedPart.FirstSkinned(data);
                }
                catch (GltfException e)
                {
                    Console.WriteLine("        " + name + ": " + e.Message);
                    Check(false, "pack " + name + " reads");
                    continue;
                }
                sw.Stop();
                var b = part.Bounds();
                var posed = SkinnedPart.BoundsOf(part.RestPosed(), part.VertexCount);
                Console.WriteLine("        " + name + " posed (rest pose): x " + Gltf.Number(posed[0]) + ".." + Gltf.Number(posed[3]) + ", y " + Gltf.Number(posed[1]) + ".." +
                                  Gltf.Number(posed[4]) + ", z " + Gltf.Number(posed[2]) + ".." + Gltf.Number(posed[5]));
                bool weightsOk = true;
                for (int v = 0; v < part.VertexCount; v++)
                    weightsOk &= Near(part.Weights[v * 4] + part.Weights[v * 4 + 1] + part.Weights[v * 4 + 2] + part.Weights[v * 4 + 3], 1, 1e-4f);
                Console.WriteLine("        " + name + ": " + part.VertexCount + " vertices, " + part.Triangles.Length / 3 + " triangles, " + part.JointNames.Length +
                                  " joints, size " + Gltf.Number(b[3] - b[0]) + " x " + Gltf.Number(b[4] - b[1]) + " x " + Gltf.Number(b[5] - b[2]) +
                                  ", uv " + (part.Uv0 != null) + ", " + data.Model.Images.Count + " image(s), " + sw.ElapsedMilliseconds + " ms");
                Check(part.VertexCount > 0 && part.Triangles.Length > 0 && weightsOk && part.Uv0 != null, "pack " + name + ": vertices, triangles, UVs, weights summing to 1");
                var guessed = FMF.Logic.Core.SlotGuess.FromWeights(part.JointNames, part.Joints, part.Weights, null);
                Check(guessed == FMF.Logic.Core.Slot.Neck, "pack " + name + ": slot guessed from its skin weights = Neck (got " + guessed + ")");
                if (name == "PetCollar")
                    Check(part.JointNames.Length == 68 && new[] { "Hips", "Spine", "Chest", "Neck", "PetLeashSeg_000" }.All(part.JointNames.Contains),
                        "PetCollar: 68 joints with Hips, Spine, Chest, Neck, PetLeashSeg_000 (as recorded in docs/knowledge/cosplay-loader.md)");
                if (name == "ChainCollar")
                {
                    byte[] img = data.Model.Images.Count == 1 ? data.ImageBytes(0, null, out _) : null;
                    bool picture = img != null && img.Length > 8 && ((img[0] == 0x89 && img[1] == 0x50) || (img[0] == 0xFF && img[1] == 0xD8));
                    Check(part.JointNames.Length == 39 && picture, "ChainCollar: 39 joints, one embedded PNG / JPEG image (as recorded)");
                }
            }
        }

        private static string FindModCosplays()
        {
            string env = Environment.GetEnvironmentVariable("SFM_GAME_DIR");
            if (!string.IsNullOrEmpty(env))
            {
                string p = Path.Combine(env, "BepInEx", "plugins", "ModCosplays");
                if (Directory.Exists(p)) return p;
            }
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string p = Path.Combine(dir.FullName, "game", "BepInEx", "plugins", "ModCosplays");
                if (Directory.Exists(p)) return p;
            }
            return null;
        }
    }
}
