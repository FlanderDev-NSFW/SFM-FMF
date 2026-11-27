using System;
using System.Collections.Generic;
using System.Linq;
using FMF.Logic;
using FMF.Logic.Gltf;

namespace FMF.Tests
{
    internal static partial class Program
    {
        /// <summary>Hips (y 1) -> Spine (y 1.5) -> Leash (y 1.5, z 0.5); three vertices on Hips, Spine/Leash, Leash.</summary>
        private static SkinnedPart ChainPart()
        {
            var worlds = new[] { Mat4.Translation(0, 1, 0), Mat4.Translation(0, 1.5f, 0), Mat4.Translation(0, 1.5f, 0.5f) };
            var ibm = new float[48];
            for (int j = 0; j < 3; j++) Array.Copy(Mat4.InvertAffine(worlds[j]), 0, ibm, j * 16, 16);
            var rest = new float[48];
            for (int j = 0; j < 3; j++) Array.Copy(worlds[j], 0, rest, j * 16, 16);
            return new SkinnedPart
            {
                VertexCount = 3,
                Positions = new float[] { 0, 1, 0, 0, 1.5f, 0.2f, 0, 1.5f, 0.5f },
                Joints = new[] { 0, 0, 0, 0, 1, 2, 0, 0, 2, 0, 0, 0 },
                Weights = new float[] { 1, 0, 0, 0, 0.5f, 0.5f, 0, 0, 1, 0, 0, 0 },
                Triangles = new[] { 0, 1, 2 },
                JointNames = new[] { "Hips", "Spine", "Leash" },
                JointParents = new[] { -1, 0, 1 },
                JointNodes = new[] { 0, 1, 2 },
                InverseBind = ibm,
                JointRestWorld = rest,
            };
        }

        /// <summary>Her body's bind poses for Hips and Spine: the model's, each multiplied by <paramref name="x"/> (bone world = x⁻¹ · model world).</summary>
        private static Dictionary<string, float[]> Body(SkinnedPart part, float[] x, string hipsName = "Hips") => new Dictionary<string, float[]>
        {
            [hipsName] = Mat4.Multiply(Mat4.At(part.InverseBind, 0), x),
            ["Spine"] = Mat4.Multiply(Mat4.At(part.InverseBind, 1), x),
            ["Head"] = Mat4.Translation(0, -2, 0),
        };

        /// <summary>Skins the planned mesh at her bind pose: mapped bones at B⁻¹, proxies below their parents by their locals.</summary>
        private static float[] SkinAtBind(Rebind r, SkinnedPart part, IReadOnlyDictionary<string, float[]> body)
        {
            int n = part.JointNames.Length;
            var world = new float[n][];
            float[] World(int j)
            {
                if (world[j] != null) return world[j];
                if (r.Target[j] != null) return world[j] = Mat4.InvertAffine(body[r.Target[j]]);
                var parent = r.ProxyParent[j] >= 0 ? World(r.ProxyParent[j]) : Mat4.InvertAffine(body[r.ProxyParentBone[j]]);
                return world[j] = Mat4.Multiply(parent, Mat4.At(r.ProxyLocal, j));
            }
            var result = new float[part.VertexCount * 3];
            for (int v = 0; v < part.VertexCount; v++)
                for (int k = 0; k < 4; k++)
                {
                    float w = part.Weights[v * 4 + k];
                    if (w == 0) continue;
                    int j = part.Joints[v * 4 + k];
                    var m = Mat4.Multiply(World(j), Mat4.At(r.Bindposes, j));
                    Mat4.TransformPoint(m, r.Positions[v * 3], r.Positions[v * 3 + 1], r.Positions[v * 3 + 2], out float x, out float y, out float z);
                    result[v * 3] += w * x; result[v * 3 + 1] += w * y; result[v * 3 + 2] += w * z;
                }
            return result;
        }

        private static bool AllNear(float[] a, float[] b, float eps = 1e-4f) => a.Length == b.Length && a.Zip(b, (x, y) => Math.Abs(x - y) <= eps).All(ok => ok);

        private static float[] Moved(float[] m, float[] xyz)
        {
            var r = new float[xyz.Length];
            for (int i = 0; i < xyz.Length; i += 3)
            {
                Mat4.TransformPoint(m, xyz[i], xyz[i + 1], xyz[i + 2], out float x, out float y, out float z);
                r[i] = x; r[i + 1] = y; r[i + 2] = z;
            }
            return r;
        }

        private static void RebindTests()
        {
            Console.WriteLine("Rebind (a model onto her skeleton)");
            var part = ChainPart();

            var same = Body(part, Mat4.Identity());
            var r = Rebind.Plan(part, same);
            Check(r.Mapped == 2 && r.Proxies == 1 && r.Target.SequenceEqual(new[] { "Hips", "Spine", null }) && r.RootJoint == 0, "Hips and Spine mapped, Leash a proxy, Hips the root");
            Check(r.Spread < 1e-6f && AllNear(r.Positions, part.Positions), "the game's own skeleton: vertices unchanged, spread 0");
            Check(r.ProxyParent[2] == 1 && AllNear(Mat4.At(r.ProxyLocal, 2), Mat4.Translation(0, 0, 0.5f)), "the proxy hangs under Spine with the model's own local (z 0.5)");
            Check(AllNear(SkinAtBind(r, part, same), part.Positions), "skinned at her bind pose: the model as the author bound it");

            var offset = Body(part, Mat4.Translation(0, -0.1f, 0)); // her bones 0.1 higher than the model's
            var ro = Rebind.Plan(part, offset);
            Check(ro.Spread < 1e-6f && AllNear(ro.Positions, Moved(Mat4.Translation(0, 0.1f, 0), part.Positions)), "her skeleton 0.1 higher: vertices baked 0.1 higher, spread 0");
            Check(AllNear(Mat4.At(ro.ProxyLocal, 2), Mat4.Translation(0, 0, 0.5f)), "the proxy's local is still the model's");

            float s = (float)Math.Sin(Math.PI / 12), c = (float)Math.Cos(Math.PI / 12);
            var turn = Mat4.Multiply(Mat4.FromTrs(new float[] { 0.2f, -0.3f, 0.1f }, new[] { 0, 0, s, c }, new float[] { 1, 1, 1 }), Mat4.Identity());
            var turned = Body(part, turn);
            var rt = Rebind.Plan(part, turned);
            var expected = Moved(Mat4.InvertAffine(turn), part.Positions);
            Check(rt.Spread < 1e-5f && AllNear(rt.Positions, expected) && AllNear(SkinAtBind(rt, part, turned), expected), "her skeleton turned 30 degrees and moved: skinning puts the model where her bones say");

            var lower = Rebind.Plan(part, Body(part, Mat4.Identity(), hipsName: "hips"));
            Check(lower.Target[0] == "hips" && lower.Mapped == 2, "bone names matched ignoring case");

            var odd = Body(part, Mat4.Identity());
            odd["Spine"] = Mat4.Multiply(Mat4.At(part.InverseBind, 1), Mat4.Translation(0, 0.05f, 0));
            Check(Rebind.Plan(part, odd).Spread > 0.04f, "a joint bound elsewhere than the model's shows as spread");

            ThrowsGltf(() => Rebind.Plan(part, new Dictionary<string, float[]> { ["Arm"] = Mat4.Identity() }), "none of the model's 3 joints", "no shared bone name: said so");
        }

        private static void ClMaterialTests()
        {
            Console.WriteLine("ClMaterials");
            string json = "{ \"name\": \"Test.Mat\", \"shader\": \"Some/Shader\", \"textures\": { \"_MainTex\": \"a.png\", \"normal\": \"sub/n.png\" }," +
                          " \"colors\": { \"_Color\": [0.5, 0.25, 1] }, \"floats\": { \"_Cull\": 2, \"_Bad\": \"x\" }, \"vectors\": { \"_V\": [1,2,3,4] }," +
                          " \"keywords\": [\"K1\"], \"doubleSided\": true, \"transparent\": false, \"renderQueue\": 2450 }";
            var spec = ClMaterials.Parse(json, @"C:\M\Test", out string err);
            Check(spec != null && spec.Name == "Test.Mat" && spec.Shader == "Some/Shader" && err == null, "name and shader");
            Check(spec.Textures["_MainTex"] == @"C:\M\Test\a.png" && spec.Textures["_BumpMap"] == @"C:\M\Test\sub\n.png", "texture paths from the spec's folder; 'normal' is _BumpMap");
            Check(spec.Colors["_Color"].SequenceEqual(new[] { 0.5f, 0.25f, 1f, 1f }) && spec.Floats["_Cull"] == 2 && !spec.Floats.ContainsKey("_Bad") && spec.Vectors["_V"][3] == 4,
                "colours (alpha 1 when left out), floats (non-numbers skipped), vectors");
            Check(spec.Keywords.SequenceEqual(new[] { "K1" }) && spec.DoubleSided && !spec.Transparent && spec.RenderQueue == 2450, "keywords, flags, render queue");
            Check(ClMaterials.Parse("{\"modelName\":\"X\"}", "C:\\", out err) == null && err == "no 'name'", "a descriptor is not a material");

            var files = new Dictionary<string, string>
            {
                [@"C:\M\A\a.json"] = json,
                [@"C:\M\B\b.json"] = json.Replace("Some/Shader", "Other"),
                [@"C:\M\B\junk.json"] = "not json",
            };
            var notes = new List<string>();
            var table = ClMaterials.Index(files.Keys, f => files[f], notes);
            Check(table.Count == 1 && table["test.mat"].Shader == "Some/Shader" && table["test.mat"].File == @"C:\M\A\a.json", "indexed by name, case-insensitive, the first wins");
            Check(notes.Count == 2 && notes.Any(n => n.Contains("already defined")) && notes.Any(n => n.StartsWith("junk.json")), "the duplicate and the junk file are noted");
        }
    }
}
