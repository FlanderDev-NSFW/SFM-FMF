using System;
using System.Collections.Generic;

namespace FMF.Logic.Gltf
{
    /// <summary>
    /// Puts a skinned part onto her skeleton, using the game's own bind poses (her body renderer's bones and bindposes), the idea
    /// docs/knowledge/cosplay-loader.md records for Cosplay Loader: the model's joints carry the game's bone names.
    /// <list type="bullet">
    /// <item>A joint whose name her body has ("mapped") keeps the body's bind pose B. The model's vertex is moved into the body's
    /// bind space by C = B⁻¹ · IBM (IBM = the model's inverse bind matrix), so B · v' = IBM · v: the vertex sits relative to the
    /// bone exactly as the author bound it. If the model's skeleton is the game's, every C is the same (the "spread" says how far
    /// they differ).</item>
    /// <item>A joint she has not (a leash segment) becomes a proxy bone under its nearest mapped ancestor, placed as the model
    /// places it: bind pose P = IBM · C⁻¹ (C of that ancestor), local matrix = parent's bind pose · P⁻¹ (for a proxy parent:
    /// IBM_parent · IBM⁻¹, the model's own local).</item>
    /// <item>Each vertex is baked with its joints' C blended by weight.</item>
    /// </list>
    /// All matrices in one handedness (convert the part with <see cref="UnityAxes"/> first), column-major 16 floats.
    /// Verified: unit tests (identical skeleton = unchanged; a skeleton moved by an offset = vertices moved by it, spread 0;
    /// proxy locals; skinning the result at bind reproduces the model's own rest pose).
    /// </summary>
    public sealed class Rebind
    {
        /// <summary>Per joint: the body bone's name it is bound to, or null for a proxy.</summary>
        public string[] Target;
        /// <summary>Per proxy joint: its parent - a joint index (another proxy or a mapped joint) or -1 = <see cref="ProxyParentBone"/>.</summary>
        public int[] ProxyParent;
        /// <summary>Per proxy joint whose parent is not a joint: the body bone to hang it from.</summary>
        public string[] ProxyParentBone;
        /// <summary>Per proxy joint: its local matrix under the parent (16 floats each, zeros for mapped joints).</summary>
        public float[] ProxyLocal;
        /// <summary>16 per joint.</summary>
        public float[] Bindposes;
        /// <summary>3 per vertex, in the body's bind space.</summary>
        public float[] Positions;
        public int Mapped, Proxies;
        /// <summary>Largest entry difference between the mapped joints' C and the root's (0 = the model's skeleton is the game's).</summary>
        public float Spread;
        /// <summary>The joint whose body bone is the renderer's root (Hips when mapped), or -1.</summary>
        public int RootJoint = -1;

        /// <param name="bodyBindposes">the body's bone name -> its bind pose (16 floats)</param>
        public static Rebind Plan(SkinnedPart part, IReadOnlyDictionary<string, float[]> bodyBindposes)
        {
            int n = part.JointNames.Length;
            var r = new Rebind
            {
                Target = new string[n],
                ProxyParent = new int[n],
                ProxyParentBone = new string[n],
                ProxyLocal = new float[n * 16],
                Bindposes = new float[n * 16],
            };
            var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in bodyBindposes.Keys) if (!lookup.ContainsKey(name)) lookup[name] = name;

            var c = new float[n][];
            for (int j = 0; j < n; j++)
            {
                r.ProxyParent[j] = -1;
                string name = part.JointNames[j];
                string bone = bodyBindposes.ContainsKey(name) ? name : lookup.TryGetValue(name, out string ci) ? ci : null;
                if (bone == null) continue;
                var b = bodyBindposes[bone];
                var bInv = Mat4.InvertAffine(b);
                if (bInv == null) continue;
                r.Target[j] = bone;
                c[j] = Mat4.Multiply(bInv, Mat4.At(part.InverseBind, j));
                Array.Copy(b, 0, r.Bindposes, j * 16, 16);
                r.Mapped++;
                if (r.RootJoint < 0 || string.Equals(bone, "Hips", StringComparison.OrdinalIgnoreCase)) r.RootJoint = j;
            }
            if (r.Mapped == 0) throw new GltfException("none of the model's " + n + " joints has the name of one of her bones");

            // The reference C: the root's. Spread over the mapped joints.
            var reference = c[r.RootJoint];
            for (int j = 0; j < n; j++) if (c[j] != null) r.Spread = Math.Max(r.Spread, Mat4.MaxDifference(c[j], reference));

            // Proxies: C of the nearest mapped ancestor (the reference when there is none).
            var cOf = new float[n][];
            for (int j = 0; j < n; j++)
            {
                if (c[j] != null) { cOf[j] = c[j]; continue; }
                int a = part.JointParents[j], guard = 0;
                while (a >= 0 && c[a] == null && guard++ < n) a = part.JointParents[a];
                cOf[j] = a >= 0 && c[a] != null ? c[a] : reference;
            }
            // Every proxy's bind pose first (parents may come later in the joint list), then its local matrix:
            // the parent's bind pose (the body's B, or the parent proxy's P) times this proxy's P inverse.
            for (int j = 0; j < n; j++)
            {
                if (r.Target[j] != null) continue;
                r.Proxies++;
                var cInv = Mat4.InvertAffine(cOf[j]) ?? Mat4.Identity();
                Array.Copy(Mat4.Multiply(Mat4.At(part.InverseBind, j), cInv), 0, r.Bindposes, j * 16, 16);
            }
            for (int j = 0; j < n; j++)
            {
                if (r.Target[j] != null) continue;
                var pInv = Mat4.InvertAffine(Mat4.At(r.Bindposes, j)) ?? Mat4.Identity();
                int parent = part.JointParents[j];
                float[] parentBind;
                if (parent >= 0)
                {
                    r.ProxyParent[j] = parent;
                    parentBind = Mat4.At(r.Bindposes, parent);
                }
                else
                {
                    r.ProxyParentBone[j] = r.Target[r.RootJoint];
                    parentBind = bodyBindposes[r.Target[r.RootJoint]];
                }
                Array.Copy(Mat4.Multiply(parentBind, pInv), 0, r.ProxyLocal, j * 16, 16);
            }

            // Vertices: each baked with its joints' C, blended by weight.
            r.Positions = new float[part.VertexCount * 3];
            for (int v = 0; v < part.VertexCount; v++)
            {
                float px = part.Positions[v * 3], py = part.Positions[v * 3 + 1], pz = part.Positions[v * 3 + 2];
                double x = 0, y = 0, z = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = part.Weights[v * 4 + k];
                    if (w == 0) continue;
                    Mat4.TransformPoint(cOf[part.Joints[v * 4 + k]], px, py, pz, out float ox, out float oy, out float oz);
                    x += w * ox; y += w * oy; z += w * oz;
                }
                r.Positions[v * 3] = (float)x;
                r.Positions[v * 3 + 1] = (float)y;
                r.Positions[v * 3 + 2] = (float)z;
            }
            return r;
        }
    }
}
