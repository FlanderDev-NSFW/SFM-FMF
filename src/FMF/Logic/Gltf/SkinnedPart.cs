using System;
using System.Collections.Generic;

namespace FMF.Logic.Gltf
{
    /// <summary>
    /// One skinned primitive of a glTF model, read and checked, still in glTF's axes (convert with <see cref="UnityAxes"/>):
    /// vertices, UVs, 4 joints and weights per vertex (weights scaled to sum 1), triangles, the skin's joints by name with
    /// their parents and rest pose, and the inverse bind matrices. Strips and fans become triangle lists.
    /// <see cref="FirstSkinned"/> picks the part the way Cosplay Loader 2.2.1 does (docs/knowledge/cosplay-loader.md: the first
    /// node with a mesh and a skin, its mesh's first primitive; POSITION, JOINTS_0, WEIGHTS_0 required).
    /// Verified: unit tests (a hand-built skinned triangle with a two-joint chain, broken files; the installed packs PetCollar
    /// with 68 joints and ChainCollar with 39, as the knowledge file records them).
    /// </summary>
    public sealed class SkinnedPart
    {
        public int Node, Mesh, Primitive, Material = -1;
        public string NodeName, MeshName;
        public int VertexCount;

        /// <summary>3 floats per vertex.</summary>
        public float[] Positions;
        /// <summary>3 per vertex, or null (Cosplay Loader recalculates normals anyway).</summary>
        public float[] Normals;
        /// <summary>4 per vertex (w = bitangent sign), or null.</summary>
        public float[] Tangents;
        /// <summary>2 per vertex (glTF: v = 0 at the image's top row), or null.</summary>
        public float[] Uv0;
        /// <summary>4 per vertex: indices into <see cref="JointNames"/>.</summary>
        public int[] Joints;
        /// <summary>4 per vertex, each vertex's sum 1.</summary>
        public float[] Weights;
        /// <summary>3 vertex indices per triangle, glTF winding (counter-clockwise front faces).</summary>
        public int[] Triangles;

        public string[] JointNames;
        public int[] JointNodes;
        /// <summary>Each joint's parent as an index into the joint list; -1 when its parent node is not a joint.</summary>
        public int[] JointParents;
        /// <summary>16 per joint: the rest pose's world matrix (from the node hierarchy).</summary>
        public float[] JointRestWorld;
        /// <summary>16 per joint: the skin's inverse bind matrices (identity when the file has none).</summary>
        public float[] InverseBind;

        /// <summary>Morph targets: name (or "target N") and 3 position deltas per vertex.</summary>
        public List<KeyValuePair<string, float[]>> Targets = new List<KeyValuePair<string, float[]>>();

        public static SkinnedPart FirstSkinned(GltfData data)
        {
            var m = data.Model;
            for (int i = 0; i < m.Nodes.Count; i++)
                if (m.Nodes[i].Mesh >= 0 && m.Nodes[i].Skin >= 0) return From(data, i, 0);
            throw new GltfException("no node with a mesh and a skin");
        }

        public static SkinnedPart From(GltfData data, int nodeIndex, int primitiveIndex)
        {
            var m = data.Model;
            var node = m.Nodes[nodeIndex];
            if (node.Mesh < 0 || node.Skin < 0) throw new GltfException("nodes[" + nodeIndex + "] has no mesh and skin");
            var mesh = m.Meshes[node.Mesh];
            if (primitiveIndex < 0 || primitiveIndex >= mesh.Primitives.Count) throw new GltfException("meshes[" + node.Mesh + "] has no primitive " + primitiveIndex);
            var prim = mesh.Primitives[primitiveIndex];
            var skin = m.Skins[node.Skin];
            string at = "meshes[" + node.Mesh + "].primitives[" + primitiveIndex + "]";
            string label = "the skinned mesh" + (mesh.Name != null ? " '" + mesh.Name + "'" : "");

            var part = new SkinnedPart
            {
                Node = nodeIndex,
                Mesh = node.Mesh,
                Primitive = primitiveIndex,
                Material = prim.Material,
                NodeName = node.Name,
                MeshName = mesh.Name,
            };

            int Required(string name)
            {
                if (!prim.Attributes.TryGetValue(name, out int acc)) throw new GltfException(label + " has no " + name);
                return acc;
            }
            int position = Required("POSITION"), joints = Required("JOINTS_0"), weights = Required("WEIGHTS_0");
            var posAcc = m.Accessors[position];
            part.VertexCount = posAcc.Count;
            Expect(m, position, "VEC3", part.VertexCount, at + ".attributes.POSITION");
            Expect(m, joints, "VEC4", part.VertexCount, at + ".attributes.JOINTS_0");
            Expect(m, weights, "VEC4", part.VertexCount, at + ".attributes.WEIGHTS_0");
            part.Positions = data.Floats(position);
            part.Joints = data.Ints(joints);
            part.Weights = data.Floats(weights);
            if (prim.Attributes.TryGetValue("NORMAL", out int normal)) { Expect(m, normal, "VEC3", part.VertexCount, at + ".attributes.NORMAL"); part.Normals = data.Floats(normal); }
            if (prim.Attributes.TryGetValue("TANGENT", out int tangent)) { Expect(m, tangent, "VEC4", part.VertexCount, at + ".attributes.TANGENT"); part.Tangents = data.Floats(tangent); }
            if (prim.Attributes.TryGetValue("TEXCOORD_0", out int uv)) { Expect(m, uv, "VEC2", part.VertexCount, at + ".attributes.TEXCOORD_0"); part.Uv0 = data.Floats(uv); }

            // Joints and weights.
            int jointCount = skin.Joints.Length;
            if (jointCount == 0) throw new GltfException("skins[" + node.Skin + "] has no joints");
            for (int v = 0; v < part.VertexCount; v++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = part.Weights[v * 4 + k];
                    int j = part.Joints[v * 4 + k];
                    if (w < 0 || float.IsNaN(w)) throw new GltfException(label + ": vertex " + v + " has a negative weight");
                    if (w > 0 && (j < 0 || j >= jointCount)) throw new GltfException(label + ": vertex " + v + " uses joint " + j + ", but the skin has " + jointCount);
                    if (j < 0 || j >= jointCount) part.Joints[v * 4 + k] = 0; // unweighted slot: any valid joint
                    sum += w;
                }
                if (sum <= 0) throw new GltfException(label + ": vertex " + v + " has no weight");
                for (int k = 0; k < 4; k++) part.Weights[v * 4 + k] = (float)(part.Weights[v * 4 + k] / sum);
            }

            part.Triangles = ReadTriangles(data, prim, part.VertexCount, at, label);
            ReadSkin(data, node.Skin, part);

            for (int t = 0; t < prim.Targets.Count; t++)
            {
                if (!prim.Targets[t].TryGetValue("POSITION", out int delta)) continue;
                Expect(m, delta, "VEC3", part.VertexCount, at + ".targets[" + t + "].POSITION");
                string name = mesh.TargetNames != null && t < mesh.TargetNames.Length && mesh.TargetNames[t] != null ? mesh.TargetNames[t] : "target " + t;
                part.Targets.Add(new KeyValuePair<string, float[]>(name, data.Floats(delta)));
            }
            return part;
        }

        private static void Expect(GltfModel m, int accessor, string type, int count, string at)
        {
            var a = m.Accessors[accessor];
            if (a.Type != type) throw new GltfException(at + " is " + a.Type + ", not " + type);
            if (a.Count != count) throw new GltfException(at + " has " + a.Count + " elements, POSITION has " + count);
        }

        private static int[] ReadTriangles(GltfData data, GltfPrimitive prim, int vertexCount, string at, string label)
        {
            int[] idx;
            if (prim.Indices >= 0)
            {
                var a = data.Model.Accessors[prim.Indices];
                if (a.Type != "SCALAR") throw new GltfException(at + ".indices is " + a.Type + ", not SCALAR");
                idx = data.Ints(prim.Indices);
                foreach (int i in idx)
                    if (i < 0 || i >= vertexCount) throw new GltfException(label + " uses vertex " + i + ", but has " + vertexCount);
            }
            else
            {
                idx = new int[vertexCount];
                for (int i = 0; i < vertexCount; i++) idx[i] = i;
            }
            switch (prim.Mode)
            {
                case 4: // triangles
                    if (idx.Length % 3 != 0) throw new GltfException(label + ": " + idx.Length + " indices is not a whole number of triangles");
                    return idx;
                case 5: // strip: triangle i = (v[i], v[i + 1 + i % 2], v[i + 2 - i % 2]) keeps the winding
                {
                    var list = new List<int>();
                    for (int i = 0; i + 2 < idx.Length; i++)
                    {
                        list.Add(idx[i]);
                        list.Add(idx[i + 1 + i % 2]);
                        list.Add(idx[i + 2 - i % 2]);
                    }
                    return list.ToArray();
                }
                case 6: // fan: triangle i = (v[i + 1], v[i + 2], v[0])
                {
                    var list = new List<int>();
                    for (int i = 0; i + 2 < idx.Length; i++)
                    {
                        list.Add(idx[i + 1]);
                        list.Add(idx[i + 2]);
                        list.Add(idx[0]);
                    }
                    return list.ToArray();
                }
                default:
                    throw new GltfException(label + " is drawn as " + ModeName(prim.Mode) + ", not as triangles");
            }
        }

        private static string ModeName(int mode)
        {
            switch (mode)
            {
                case 0: return "points";
                case 1: return "lines";
                case 2: return "a line loop";
                case 3: return "a line strip";
                default: return "mode " + mode;
            }
        }

        private static void ReadSkin(GltfData data, int skinIndex, SkinnedPart part)
        {
            var m = data.Model;
            var skin = m.Skins[skinIndex];
            int n = skin.Joints.Length;
            part.JointNodes = (int[])skin.Joints.Clone();
            part.JointNames = new string[n];
            for (int j = 0; j < n; j++) part.JointNames[j] = m.Nodes[skin.Joints[j]].Name ?? "joint " + j;

            // Parents of every node (a node with two parents or a cycle is not a tree).
            var parent = new int[m.Nodes.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = -1;
            for (int i = 0; i < m.Nodes.Count; i++)
                foreach (int c in m.Nodes[i].Children)
                {
                    if (parent[c] != -1) throw new GltfException("nodes[" + c + "] has two parents (nodes " + parent[c] + " and " + i + ")");
                    parent[c] = i;
                }
            var world = new float[m.Nodes.Count][];
            float[] World(int node, int depth)
            {
                if (world[node] != null) return world[node];
                if (depth > m.Nodes.Count) throw new GltfException("the node hierarchy has a cycle (at nodes[" + node + "])");
                var nd = m.Nodes[node];
                var local = nd.Matrix ?? Mat4.FromTrs(nd.Translation, nd.Rotation, nd.Scale);
                return world[node] = parent[node] < 0 ? local : Mat4.Multiply(World(parent[node], depth + 1), local);
            }

            var jointOf = new Dictionary<int, int>();
            for (int j = 0; j < n; j++) jointOf[skin.Joints[j]] = j;
            part.JointParents = new int[n];
            part.JointRestWorld = new float[n * 16];
            for (int j = 0; j < n; j++)
            {
                int p = parent[skin.Joints[j]];
                part.JointParents[j] = p >= 0 && jointOf.TryGetValue(p, out int pj) ? pj : -1;
                Array.Copy(World(skin.Joints[j], 0), 0, part.JointRestWorld, j * 16, 16);
            }

            if (skin.InverseBindMatrices >= 0)
            {
                var a = m.Accessors[skin.InverseBindMatrices];
                if (a.Type != "MAT4") throw new GltfException("skins[" + skinIndex + "].inverseBindMatrices is " + a.Type + ", not MAT4");
                if (a.Count < n) throw new GltfException("skins[" + skinIndex + "] has " + n + " joints but " + a.Count + " inverse bind matrices");
                var all = data.Floats(skin.InverseBindMatrices);
                part.InverseBind = new float[n * 16];
                Array.Copy(all, part.InverseBind, n * 16);
            }
            else
            {
                part.InverseBind = new float[n * 16];
                for (int j = 0; j < n; j++) Array.Copy(Mat4.Identity(), 0, part.InverseBind, j * 16, 16);
            }
        }

        /// <summary>The smallest box around the vertices as stored (bind space): min x, y, z, max x, y, z.</summary>
        public float[] Bounds() => BoundsOf(Positions, VertexCount);

        /// <summary>
        /// The vertices where the file's own rest pose puts them (linear blend skinning with each joint's rest world matrix
        /// times its inverse bind matrix) - what a glTF viewer shows, in the file's world units.
        /// </summary>
        public float[] RestPosed()
        {
            int n = JointNames.Length;
            var skinMats = new float[n][];
            for (int j = 0; j < n; j++) skinMats[j] = Mat4.Multiply(Mat4.At(JointRestWorld, j), Mat4.At(InverseBind, j));
            var r = new float[VertexCount * 3];
            for (int v = 0; v < VertexCount; v++)
            {
                float px = Positions[v * 3], py = Positions[v * 3 + 1], pz = Positions[v * 3 + 2];
                double x = 0, y = 0, z = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = Weights[v * 4 + k];
                    if (w == 0) continue;
                    Mat4.TransformPoint(skinMats[Joints[v * 4 + k]], px, py, pz, out float ox, out float oy, out float oz);
                    x += w * ox; y += w * oy; z += w * oz;
                }
                r[v * 3] = (float)x;
                r[v * 3 + 1] = (float)y;
                r[v * 3 + 2] = (float)z;
            }
            return r;
        }

        public static float[] BoundsOf(float[] xyz, int count)
        {
            var b = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
            for (int v = 0; v < count; v++)
                for (int k = 0; k < 3; k++)
                {
                    float p = xyz[v * 3 + k];
                    if (p < b[k]) b[k] = p;
                    if (p > b[k + 3]) b[k + 3] = p;
                }
            return b;
        }
    }
}
