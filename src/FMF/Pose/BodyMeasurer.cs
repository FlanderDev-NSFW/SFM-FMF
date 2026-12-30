using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using FMF.Logic.Pose;
using UnityEngine;
using NV = System.Numerics.Vector3;

namespace FMF.Pose
{
    /// <summary>
    /// Bakes her skinned meshes in world space and labels their vertices with body parts, for <see cref="BodyMeasure"/> and the
    /// put-on check. Her body mesh <c>Selestia_body</c> is readable with readable bone weights (L3 2026-12-29), so skin vertices
    /// take their heaviest bone's human ancestor; clothes take the nearest skin vertex's part. Meshes are baked with
    /// <c>BakeMesh(mesh, true)</c> and moved with the renderer's <c>localToWorldMatrix</c> (L3, AgentProbe <c>pose clip</c>).
    /// Nothing is written to disk.
    /// </summary>
    internal static class BodyMeasurer
    {
        /// <summary>Her meshes the body model leaves out (by renderer name): hair, the internal organs, props and the face's parts.</summary>
        public const string DefaultIgnore = @"hair|bob|bang|pony|otinpo|tama|anal|pussy|zouki|eye|lash|brow|tooth|teeth|tongue";
        /// <summary>Her meshes that are skin (by renderer name): the body and the face; everything else counts as clothes.</summary>
        public const string DefaultSkin = @"^(Selestia_body|Body\.\d+)$";

        public static Regex Ignore = new Regex(DefaultIgnore, RegexOptions.IgnoreCase);
        public static Regex SkinNames = new Regex(DefaultSkin, RegexOptions.IgnoreCase);

        private static Mesh _bake;

        private sealed class Cached { public IntPtr Mesh; public int Verts; public int[] Tri; public Region[] Label; public bool FromWeights; }
        private static readonly Dictionary<IntPtr, Cached> _cache = new Dictionary<IntPtr, Cached>();

        // ------------------------------------------------------------------ the body model

        /// <summary>Each segment's bone line and start bone's rotation now.</summary>
        public static SegLine[] Lines(HerRig r)
        {
            var l = new SegLine[(int)Seg.Count];
            for (int s = 0; s < l.Length; s++)
            {
                var (a, b) = Bones(r, (Seg)s);
                if (a != null && b != null) l[s] = new SegLine { A = HerRig.N(a.position), B = HerRig.N(b.position), Rot = HerRig.Q(a.rotation), Ok = true };
            }
            return l;
        }

        /// <summary>Each hand's and foot's line now: its joint, its tip bone (middle finger's base, toes), its rotation.</summary>
        public static SegLine[] EndLines(HerRig r)
        {
            var l = new SegLine[4];
            for (int i = 0; i < 4; i++)
            {
                var e = r.End[i];
                var t = r.Tip[i];
                if (e != null && t != null) l[i] = new SegLine { A = HerRig.N(e.position), B = HerRig.N(t.position), Rot = HerRig.Q(e.rotation), Ok = true };
            }
            return l;
        }

        /// <summary>A segment's start and end bones.</summary>
        public static (Transform A, Transform B) Bones(HerRig r, Seg s) => s switch
        {
            Seg.Neck => (r.Neck, r.Head),
            Seg.UpperArmL => (r.Upper[0], r.Lower[0]),
            Seg.UpperArmR => (r.Upper[1], r.Lower[1]),
            Seg.ForearmL => (r.Lower[0], r.End[0]),
            Seg.ForearmR => (r.Lower[1], r.End[1]),
            Seg.ThighL => (r.Upper[2], r.Lower[2]),
            Seg.ThighR => (r.Upper[3], r.Lower[3]),
            Seg.ShinL => (r.Lower[2], r.End[2]),
            Seg.ShinR => (r.Lower[3], r.End[3]),
            _ => (null, null),
        };

        /// <summary>Measures her now. <paramref name="exclude"/>: roots whose meshes are not hers (the running restraints' models).</summary>
        /// <summary>The last measurement's cost (ms): baking and copying (main thread), labelling the clothes and cutting the
        /// sections (pure, may run on a worker thread).</summary>
        public static double BakeMs, LabelMs, ProfileMs;

        /// <summary>Her meshes baked and her bone lines read at one moment: all <see cref="Finish"/> needs, no game objects.</summary>
        public sealed class Job
        {
            public SegLine[] Lines, Ends;
            public List<BakedMesh> Meshes;
            public BakedMesh Body;
            public string Used;
        }

        /// <summary>Bakes her now (main thread). <paramref name="exclude"/>: roots whose meshes are not hers (the running restraints'
        /// models). Null when she has no skin mesh (<paramref name="how"/> says why).</summary>
        public static Job Prepare(HerRig rig, List<IntPtr> exclude, out string how)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var job = new Job { Meshes = new List<BakedMesh>() };
            var used = new StringBuilder();
            int skipped = 0;
            foreach (var smr in rig.Anim.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!Use(smr, exclude)) { if (smr != null && smr.enabled) skipped++; continue; }
                bool skin = SkinNames.IsMatch(smr.name);
                var bm = Bake(rig, smr, skin, false, out _);
                if (bm == null) continue;
                job.Meshes.Add(bm);
                if (used.Length > 0) used.Append(", ");
                used.Append(smr.name).Append(skin ? " (skin)" : "");
                if (skin && (job.Body == null || bm.P.Length > job.Body.P.Length)) job.Body = bm;
            }
            job.Lines = Lines(rig);
            job.Ends = EndLines(rig);
            job.Used = used + (skipped > 0 ? "; " + skipped + " left out" : "");
            BakeMs = sw.Elapsed.TotalMilliseconds;
            how = job.Used;
            if (job.Body == null) { how = "no skin mesh among her renderers"; return null; }
            return job;
        }

        /// <summary>Labels the clothes and cuts the sections (pure: safe off the main thread).</summary>
        public static BodyProfile Finish(Job job)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var m in job.Meshes) if (!m.Skin) m.Label = BodyMeasure.LabelByNearest(m.P, job.Body);
            LabelMs = sw.Elapsed.TotalMilliseconds;
            var prof = BodyMeasure.Measure(job.Lines, job.Meshes, job.Ends);
            ProfileMs = sw.Elapsed.TotalMilliseconds - LabelMs;
            prof.Sources = job.Used;
            return prof;
        }

        public static string Cost() => "bake " + BakeMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms, labels "
            + LabelMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms, sections " + ProfileMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms";

        /// <summary>Her skin for the check: skin meshes' vertices, normals and parts.</summary>
        public static SkinCloud Skin(HerRig rig, List<IntPtr> exclude) =>
            SkinRaw(rig, exclude, out var p, out var n, out var lab) ? new SkinCloud(p, n, lab) : null;

        /// <summary>Her skin baked (main thread): positions, normals and labels, copies a worker may keep.</summary>
        public static bool SkinRaw(HerRig rig, List<IntPtr> exclude, out NV[] points, out NV[] normals, out Region[] labels)
        {
            var p = new List<NV>();
            var n = new List<NV>();
            var lab = new List<Region>();
            foreach (var smr in rig.Anim.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!Use(smr, exclude) || !SkinNames.IsMatch(smr.name)) continue;
                var bm = Bake(rig, smr, true, true, out var nrm);
                if (bm == null) continue;
                p.AddRange(bm.P);
                n.AddRange(nrm);
                lab.AddRange(bm.Label);
            }
            points = p.ToArray();
            normals = n.ToArray();
            labels = lab.ToArray();
            return points.Length > 0;
        }

        /// <summary>A renderer of hers the body model uses: shown, not left out by name, not under a restraint's model.</summary>
        public static bool Use(SkinnedMeshRenderer smr, List<IntPtr> exclude)
        {
            if (smr == null || !smr.enabled || smr.sharedMesh == null) return false;
            if (Ignore.IsMatch(smr.name)) return false;
            if (exclude != null && exclude.Count > 0)
                for (var t = smr.transform; t != null; t = t.parent)
                    if (exclude.Contains(t.Pointer)) return false;
            return true;
        }

        // ------------------------------------------------------------------ baking

        private static BakedMesh Bake(HerRig rig, SkinnedMeshRenderer smr, bool skin, bool normals, out NV[] nrm)
        {
            nrm = null;
            if (_bake == null) _bake = new Mesh { name = "FMF.PoseBake", hideFlags = HideFlags.HideAndDontSave };
            smr.BakeMesh(_bake, true);
            var lv = Floats(_bake.vertices);
            int n = lv.Length / 3;
            if (n == 0) return null;
            var m = smr.transform.localToWorldMatrix;
            var p = new NV[n];
            for (int i = 0; i < n; i++)
            {
                float x = lv[3 * i], y = lv[3 * i + 1], z = lv[3 * i + 2];
                p[i] = new NV(m.m00 * x + m.m01 * y + m.m02 * z + m.m03, m.m10 * x + m.m11 * y + m.m12 * z + m.m13, m.m20 * x + m.m21 * y + m.m22 * z + m.m23);
            }
            if (normals)
            {
                var ln = Floats(_bake.normals);
                int nn = ln.Length / 3;
                nrm = new NV[n];
                for (int i = 0; i < n; i++)
                {
                    float x = i < nn ? ln[3 * i] : 0f, y = i < nn ? ln[3 * i + 1] : 1f, z = i < nn ? ln[3 * i + 2] : 0f;
                    var w = new NV(m.m00 * x + m.m01 * y + m.m02 * z, m.m10 * x + m.m11 * y + m.m12 * z, m.m20 * x + m.m21 * y + m.m22 * z);
                    nrm[i] = w.LengthSquared() > 1e-12f ? NV.Normalize(w) : NV.UnitY;
                }
            }
            var c = CacheFor(rig, smr, n, skin, p);
            return new BakedMesh { Name = smr.name, Skin = skin, P = p, Tri = c.Tri, Label = skin ? c.Label : new Region[n] };
        }

        /// <summary>Triangles and (for skin) labels change only with the mesh: kept per renderer.</summary>
        private static Cached CacheFor(HerRig rig, SkinnedMeshRenderer smr, int verts, bool skin, NV[] p)
        {
            var mesh = smr.sharedMesh;
            IntPtr key = smr.Pointer;
            if (_cache.TryGetValue(key, out var c) && c.Mesh == mesh.Pointer && c.Verts == verts && (!skin || c.Label != null)) return c;
            c = new Cached { Mesh = mesh.Pointer, Verts = verts };
            c.Tri = Ints(_bake.triangles);
            if (skin)
            {
                c.Label = LabelsFromWeights(rig, smr, mesh, verts);
                c.FromWeights = c.Label != null;
                if (c.Label == null) c.Label = LabelsByBones(rig, p);
            }
            _cache[key] = c;
            return c;
        }

        // ------------------------------------------------------------------ labels

        public static Region RegionOf(HumanBodyBones b)
        {
            int i = (int)b;
            if (i >= 24 && i <= 38) return Region.HandL;
            if (i >= 39 && i <= 53) return Region.HandR;
            switch (b)
            {
                case HumanBodyBones.Neck: return Region.Neck;
                case HumanBodyBones.Head: case HumanBodyBones.LeftEye: case HumanBodyBones.RightEye: case HumanBodyBones.Jaw: return Region.Head;
                case HumanBodyBones.LeftUpperArm: return Region.UpperArmL;
                case HumanBodyBones.RightUpperArm: return Region.UpperArmR;
                case HumanBodyBones.LeftLowerArm: return Region.ForearmL;
                case HumanBodyBones.RightLowerArm: return Region.ForearmR;
                case HumanBodyBones.LeftHand: return Region.HandL;
                case HumanBodyBones.RightHand: return Region.HandR;
                case HumanBodyBones.LeftUpperLeg: return Region.ThighL;
                case HumanBodyBones.RightUpperLeg: return Region.ThighR;
                case HumanBodyBones.LeftLowerLeg: return Region.ShinL;
                case HumanBodyBones.RightLowerLeg: return Region.ShinR;
                case HumanBodyBones.LeftFoot: case HumanBodyBones.LeftToes: return Region.FootL;
                case HumanBodyBones.RightFoot: case HumanBodyBones.RightToes: return Region.FootR;
                default: return Region.Torso; // hips, spine, chest, upper chest, shoulders (clavicles)
            }
        }

        private static Dictionary<IntPtr, Region> HumanMap(Animator anim)
        {
            var m = new Dictionary<IntPtr, Region>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var t = anim.GetBoneTransform((HumanBodyBones)i);
                if (t != null) m[t.Pointer] = RegionOf((HumanBodyBones)i);
            }
            return m;
        }

        /// <summary>Each vertex's part from its heaviest bone (its nearest human ancestor); null when the weights cannot be read.</summary>
        private static Region[] LabelsFromWeights(HerRig rig, SkinnedMeshRenderer smr, Mesh mesh, int verts)
        {
            if (!mesh.isReadable || mesh.vertexCount != verts) return null;
            var bones = smr.bones;
            if (bones == null || bones.Length == 0) return null;
            var map = HumanMap(rig.Anim);
            var boneRegion = new Region[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                boneRegion[i] = Region.Torso;
                for (var t = bones[i]; t != null; t = t.parent)
                    if (map.TryGetValue(t.Pointer, out var r)) { boneRegion[i] = r; break; }
            }
            var bw = mesh.boneWeights;
            if (bw == null || bw.Length != verts) return null;
            var lab = new Region[verts];
            for (int i = 0; i < verts; i++)
            {
                var w = bw[i];
                int b = w.boneIndex0;
                float best = w.weight0;
                if (w.weight1 > best) { best = w.weight1; b = w.boneIndex1; }
                if (w.weight2 > best) { best = w.weight2; b = w.boneIndex2; }
                if (w.weight3 > best) b = w.boneIndex3;
                lab[i] = b >= 0 && b < boneRegion.Length ? boneRegion[b] : Region.Torso;
            }
            return lab;
        }

        /// <summary>Fallback: the nearest bone segment, scaled by a typical radius per part.</summary>
        private static Region[] LabelsByBones(HerRig rig, NV[] p)
        {
            var anim = rig.Anim;
            var segs = new List<(NV A, NV B, Region R, float Rad)>();
            void S(HumanBodyBones a, HumanBodyBones b, float rad)
            {
                var ta = anim.GetBoneTransform(a);
                var tb = anim.GetBoneTransform(b);
                if (ta != null && tb != null) segs.Add((HerRig.N(ta.position), HerRig.N(tb.position), RegionOf(a), rad));
            }
            void Tip(HumanBodyBones a, HumanBodyBones from, float len, float rad)
            {
                var ta = anim.GetBoneTransform(a);
                var tf = anim.GetBoneTransform(from);
                if (ta == null || tf == null) return;
                NV d = HerRig.N(ta.position - tf.position);
                if (d.LengthSquared() > 1e-10f) segs.Add((HerRig.N(ta.position), HerRig.N(ta.position) + NV.Normalize(d) * len, RegionOf(a), rad));
            }
            S(HumanBodyBones.Hips, HumanBodyBones.Spine, 0.13f);
            S(HumanBodyBones.Spine, HumanBodyBones.Chest, 0.12f);
            S(HumanBodyBones.Chest, HumanBodyBones.Neck, 0.12f);
            S(HumanBodyBones.Neck, HumanBodyBones.Head, 0.05f);
            Tip(HumanBodyBones.Head, HumanBodyBones.Neck, 0.2f, 0.09f);
            S(HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, 0.06f);
            S(HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, 0.06f);
            S(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.045f);
            S(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.045f);
            S(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.035f);
            S(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.035f);
            S(HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, 0.025f);
            S(HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, 0.025f);
            S(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.075f);
            S(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.075f);
            S(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.05f);
            S(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.05f);
            S(HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, 0.04f);
            S(HumanBodyBones.RightFoot, HumanBodyBones.RightToes, 0.04f);
            var lab = new Region[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                float best = float.MaxValue;
                Region r = Region.Torso;
                foreach (var s in segs)
                {
                    float d = NV.Distance(p[i], s.A + (s.B - s.A) * PoseMath.Nearest(p[i], s.A, s.B)) / s.Rad;
                    if (d < best) { best = d; r = s.R; }
                }
                lab[i] = r;
            }
            return lab;
        }

        /// <summary>How the skin was labelled (diagnostics).</summary>
        public static string LabelHow()
        {
            int w = 0, b = 0;
            foreach (var c in _cache.Values) if (c.Label != null) { if (c.FromWeights) w++; else b++; }
            return w + " skin mesh(es) by bone weights" + (b > 0 ? ", " + b + " by the nearest bone" : "");
        }

        // ------------------------------------------------------------------ restraint models

        /// <summary>The meshes under a restraint's model, baked in world space (renderers that are shown; meshes that can be read).</summary>
        public static List<SolidMesh> Model(Transform root, StringBuilder notes)
        {
            var list = new List<SolidMesh>();
            foreach (var m in ModelRaw(root, notes)) list.Add(SolidMesh.From(m.Name, m.P, m.T));
            return list;
        }

        /// <summary>One of a restraint's meshes in world space, as baked on the main thread (cleaned up by <see cref="SolidMesh.From"/> later).</summary>
        public struct RawMesh
        {
            public string Name;
            public NV[] P;
            public int[] T;
        }

        /// <summary>The meshes under a restraint's model root (main thread): MeshFilters with an enabled renderer and a readable
        /// mesh, skinned ones baked.</summary>
        public static List<RawMesh> ModelRaw(Transform root, StringBuilder notes)
        {
            var list = new List<RawMesh>();
            if (root == null) return list;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(false))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                var mesh = mf.sharedMesh;
                if (!mesh.isReadable) { notes?.Append(mf.name).Append(": not readable; "); continue; }
                list.Add(Raw(mf.name, mesh.vertices, mesh.triangles, mf.transform.localToWorldMatrix));
            }
            foreach (var sm in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (sm == null || !sm.enabled || sm.sharedMesh == null) continue;
                var tmp = new Mesh();
                try
                {
                    sm.BakeMesh(tmp, true);
                    list.Add(Raw(sm.name, tmp.vertices, tmp.triangles, sm.transform.localToWorldMatrix));
                }
                finally { UnityEngine.Object.Destroy(tmp); }
            }
            return list;
        }

        private static RawMesh Raw(string name, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> v,
                                   Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> tri, Matrix4x4 m)
        {
            var f = Floats(v);
            var p = new NV[f.Length / 3];
            for (int i = 0; i < p.Length; i++)
            {
                float x = f[3 * i], y = f[3 * i + 1], z = f[3 * i + 2];
                p[i] = new NV(m.m00 * x + m.m01 * y + m.m02 * z + m.m03, m.m10 * x + m.m11 * y + m.m12 * z + m.m13, m.m20 * x + m.m21 * y + m.m22 * z + m.m23);
            }
            return new RawMesh { Name = name, P = p, T = Ints(tri) };
        }

        // ------------------------------------------------------------------ il2cpp arrays in one copy

        private static bool _bulk = true;

        /// <summary>Where an il2cpp array's elements start: after its header (object header, bounds, length: 4 pointers).</summary>
        private static IntPtr Start(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase a) => IntPtr.Add(a.Pointer, 4 * IntPtr.Size);

        /// <summary>An il2cpp Vector3 array as floats (x, y, z each), in one copy: the interop indexer asks il2cpp for the length on
        /// every read (67 ms for a spreader bar's meshes [observed 2026-12-29]). Read one by one if the copy does not match.</summary>
        private static float[] Floats(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> a)
        {
            int n = a == null ? 0 : a.Length;
            var f = new float[n * 3];
            if (n == 0) return f;
            if (_bulk)
            {
                System.Runtime.InteropServices.Marshal.Copy(Start(a), f, 0, n * 3);
                Vector3 first = a[0], last = a[n - 1];
                if (Same(f[0], first.x) && Same(f[2], first.z) && Same(f[3 * n - 3], last.x) && Same(f[3 * n - 1], last.z)) return f;
                NotBulk();
            }
            for (int i = 0; i < n; i++)
            {
                Vector3 v = a[i];
                f[3 * i] = v.x;
                f[3 * i + 1] = v.y;
                f[3 * i + 2] = v.z;
            }
            return f;
        }

        /// <summary>An il2cpp int array, in one copy (see <see cref="Floats"/>).</summary>
        private static int[] Ints(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> a)
        {
            int n = a == null ? 0 : a.Length;
            var t = new int[n];
            if (n == 0) return t;
            if (_bulk)
            {
                System.Runtime.InteropServices.Marshal.Copy(Start(a), t, 0, n);
                if (t[0] == a[0] && t[n - 1] == a[n - 1]) return t;
                NotBulk();
            }
            for (int i = 0; i < n; i++) t[i] = a[i];
            return t;
        }

        private static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        private static void NotBulk()
        {
            _bulk = false;
            Plugin.Logger.LogWarning("[SFM] pose: il2cpp arrays are not laid out as expected; reading meshes one value at a time");
        }
    }
}
