using System;
using System.Collections.Generic;
using System.Numerics;

namespace FMF.Logic.Pose
{
    /// <summary>Body parts a vertex belongs to (by its heaviest bone's human ancestor).</summary>
    internal enum Region : byte
    {
        Torso = 0, Neck, Head, UpperArmL, UpperArmR, ForearmL, ForearmR, HandL, HandR, ThighL, ThighR, ShinL, ShinR, FootL, FootR,
        Count, None = 255,
    }

    /// <summary>The segments FMF measures; the same order as RestraintHub's <c>Segment</c>.</summary>
    internal enum Seg : byte { Neck = 0, UpperArmL, UpperArmR, ForearmL, ForearmR, ThighL, ThighR, ShinL, ShinR, Count }

    /// <summary>A segment's bone line now (world: start joint, end joint) and its start bone's rotation (the profile is kept in
    /// that bone's frame, so it turns with it).</summary>
    internal struct SegLine
    {
        public Vector3 A, B;
        public Quaternion Rot;
        public bool Ok;
    }

    /// <summary>A mesh baked in world space, each vertex labelled with its body part (<see cref="Region.None"/>: unknown).</summary>
    internal sealed class BakedMesh
    {
        public string Name;
        /// <summary>Her body (skin); otherwise clothes, shoes, accessories.</summary>
        public bool Skin;
        public Vector3[] P;
        public int[] Tri;
        public Region[] Label;
    }

    /// <summary>
    /// One segment's cross-sections: at stations 5 %, 10 % ... 95 % along it, how far her outline reaches from the bone line in
    /// each of 36 directions (10 degree sectors about the segment in its start bone's frame), skin alone and with clothes.
    /// </summary>
    internal sealed class SegProfile
    {
        public const int Stations = 19, Bins = 36;
        public readonly float[] Skin = new float[Stations * Bins], Outer = new float[Stations * Bins];
        public readonly bool[] Ok = new bool[Stations];
        /// <summary>The segment's axis and the sectors' zero direction (and the one square to both) in the start bone's frame.</summary>
        public Vector3 Axis, X, Y;
        public float Length;
        public int Points;

        /// <summary>
        /// How far her neighbouring parts come along the segment, by distance from its bone line (rings 0.5 cm wide out to 15 cm):
        /// the part it starts from (her shoulders up the neck, her upper arm over the elbow, her thigh over the knee) as the
        /// farthest along-value, and the part it ends in (her jaw and head, her hand, her foot) as the nearest. Each ring keeps its
        /// third farthest / nearest vertex, so a stray one does not count; NaN = none at that distance.
        /// </summary>
        public const int Rings = 30;
        public const float RingWidth = 0.005f;
        public readonly float[] RootReach = new float[Rings], EndReach = new float[Rings];

        public static float AlongOf(int station) => 0.05f * (station + 1);

        private float[] _typical;

        /// <summary>A station's typical skin reach: the 70th percentile of its sectors (an oval limb's middle, not its widest
        /// side); NaN when not measured.</summary>
        public float Typical(int station)
        {
            if (_typical == null)
            {
                var t = new float[Stations];
                var tmp = new float[Bins];
                for (int s = 0; s < Stations; s++)
                {
                    if (!Ok[s]) { t[s] = float.NaN; continue; }
                    Array.Copy(Skin, s * Bins, tmp, 0, Bins);
                    Array.Sort(tmp);
                    t[s] = tmp[(int)(0.7f * (Bins - 1))];
                }
                _typical = t;
            }
            return _typical[station];
        }
        public bool Any { get { foreach (bool b in Ok) if (b) return true; return false; } }

        /// <summary>The stations covering [from, to] (at least the nearest measured one); -1, -1 when none is.</summary>
        public (int First, int Last) Covering(float from, float to)
        {
            if (to < from) (from, to) = (to, from);
            int first = -1, last = -1;
            for (int s = 0; s < Stations; s++)
            {
                if (!Ok[s]) continue;
                float a = AlongOf(s);
                if (a < from - 0.026f || a > to + 0.026f) continue;
                if (first < 0) first = s;
                last = s;
            }
            if (first >= 0) return (first, last);
            float mid = (from + to) / 2f, best = float.MaxValue;
            for (int s = 0; s < Stations; s++)
                if (Ok[s] && Math.Abs(AlongOf(s) - mid) < best) { best = Math.Abs(AlongOf(s) - mid); first = last = s; }
            return (first, last);
        }
    }

    /// <summary>The measured body: a profile per segment, and the queries RestraintHub's <c>Hub.Body</c> answers.</summary>
    internal sealed class BodyProfile
    {
        public readonly SegProfile[] Segs = new SegProfile[(int)Seg.Count];
        /// <summary>The hands' and feet's shapes (index: limb 0 arm L .. 3 leg R), in their end bones' frames.</summary>
        public readonly EndShape[] Ends = new EndShape[4];
        public string Sources = "";

        /// <summary>The segment's typical skin reach near <paramref name="along"/> (the nearest measured station; m; 0 = not
        /// measured): FMF's collision capsules.</summary>
        public float Typical(Seg seg, float along)
        {
            var p = Segs[(int)seg];
            if (p == null) return 0f;
            float best = float.MaxValue, r = 0f;
            for (int s = 0; s < SegProfile.Stations; s++)
            {
                if (!p.Ok[s]) continue;
                float d = Math.Abs(SegProfile.AlongOf(s) - along);
                if (d < best) { best = d; r = p.Typical(s); }
            }
            return float.IsNaN(r) ? 0f : r;
        }

        /// <summary>
        /// Where along the segment a ring reaching from <paramref name="inner"/> to <paramref name="outer"/> (m from the bone line)
        /// is clear of her neighbouring parts: <paramref name="from"/> = how far the part it starts from comes up it (her shoulders
        /// on the neck), <paramref name="to"/> = where the part it ends in begins (her jaw, hand, foot); -0.5 / 1.5 when nothing of
        /// hers is there. The upper arm's and thigh's start sides are not measured (her torso there moves with the pose). False
        /// when the segment was not measured.
        /// </summary>
        public bool Free(Seg seg, float inner, float outer, out float from, out float to)
        {
            from = -0.5f;
            to = 1.5f;
            var p = Segs[(int)seg];
            if (p == null) return false;
            if (outer < inner) (inner, outer) = (outer, inner);
            int k0 = Math.Max(0, (int)(inner / SegProfile.RingWidth)), k1 = Math.Min(SegProfile.Rings - 1, (int)(outer / SegProfile.RingWidth));
            for (int k = k0; k <= k1; k++)
            {
                if (!float.IsNaN(p.RootReach[k])) from = Math.Max(from, p.RootReach[k]);
                if (!float.IsNaN(p.EndReach[k])) to = Math.Min(to, p.EndReach[k]);
            }
            return true;
        }

        /// <summary>The farthest her outline reaches from the bone line over [from, to] (m; 0 = not measured).</summary>
        public float Radius(Seg seg, float from, float to, bool skin)
        {
            var p = Segs[(int)seg];
            if (p == null) return 0f;
            var (first, last) = p.Covering(from, to);
            if (first < 0) return 0f;
            float r = 0f;
            float[] bins = skin ? p.Skin : p.Outer;
            for (int s = first; s <= last; s++)
                for (int b = 0; b < SegProfile.Bins; b++) r = Math.Max(r, bins[s * SegProfile.Bins + b]);
            return r;
        }

        private readonly Dictionary<(int, float, float, bool), (Vector3 Offset, float Radius)> _holes = new Dictionary<(int, float, float, bool), (Vector3, float)>();

        /// <summary>
        /// The smallest round hole that clears her outline over [from, to], centred where it fits best rather than on the bone
        /// line (a bone is rarely in the middle of its limb): its centre's offset from the bone line in the start bone's frame
        /// (square to the segment) and its radius (m). False when not measured. Kept per range: cheap to ask every frame.
        /// </summary>
        public bool Hole(Seg seg, float from, float to, bool skin, out Vector3 offsetLocal, out float radius)
        {
            offsetLocal = Vector3.Zero;
            radius = 0f;
            var p = Segs[(int)seg];
            if (p == null) return false;
            var key = ((int)seg, from, to, skin);
            if (_holes.TryGetValue(key, out var h)) { offsetLocal = h.Offset; radius = h.Radius; return radius > 0f; }
            var (first, last) = p.Covering(from, to);
            if (first < 0) return false;
            float[] bins = skin ? p.Skin : p.Outer;
            var pts = new List<Vector2>();
            for (int s = first; s <= last; s++)
                for (int b = 0; b < SegProfile.Bins; b++)
                {
                    float r = bins[s * SegProfile.Bins + b];
                    if (r <= 0f) continue;
                    // the sector's far corner side: a point anywhere in the 10 deg sector is within r of the bone, so both edges
                    float w = 2f * MathF.PI / SegProfile.Bins;
                    pts.Add(new Vector2(r * MathF.Cos(b * w), r * MathF.Sin(b * w)));
                    pts.Add(new Vector2(r * MathF.Cos((b + 1) * w), r * MathF.Sin((b + 1) * w)));
                }
            if (pts.Count == 0) return false;
            var (c, rad) = PoseMath.Enclose(pts);
            offsetLocal = p.X * c.X + p.Y * c.Y;
            radius = rad;
            _holes[key] = (offsetLocal, radius);
            return true;
        }

        /// <summary>
        /// The smallest oval centred on the bone line that clears her outline over [from, to], with its axes along
        /// <paramref name="across"/> (world, its part along the segment dropped) and square to it, the aspect of her outline's
        /// box: half-widths (m). <paramref name="rot"/> = the start bone's rotation now. False when not measured.
        /// </summary>
        public bool Oval(Seg seg, float from, float to, Vector3 across, Quaternion rot, bool skin, out float half, out float halfOther)
        {
            half = halfOther = 0f;
            var p = Segs[(int)seg];
            if (p == null) return false;
            var (first, last) = p.Covering(from, to);
            if (first < 0) return false;
            Vector3 local = Vector3.Transform(across, Quaternion.Inverse(rot));
            local = PoseMath.Across(local, p.Axis);
            float phi = local.LengthSquared() < 1e-12f ? 0f : MathF.Atan2(Vector3.Dot(local, p.Y), Vector3.Dot(local, p.X));
            float[] bins = skin ? p.Skin : p.Outer;
            float hx = 0f, hy = 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                float k = 0f;
                for (int s = first; s <= last; s++)
                    for (int b = 0; b < SegProfile.Bins; b++)
                    {
                        float r = bins[s * SegProfile.Bins + b];
                        if (r <= 0f) continue;
                        float th = (b + 0.5f) * (2f * MathF.PI / SegProfile.Bins) - phi;
                        float x = r * MathF.Cos(th), y = r * MathF.Sin(th);
                        if (pass == 0) { hx = Math.Max(hx, Math.Abs(x)); hy = Math.Max(hy, Math.Abs(y)); }
                        else k = Math.Max(k, MathF.Sqrt((x / hx) * (x / hx) + (y / hy) * (y / hy)));
                    }
                if (pass == 0)
                {
                    if (hx <= 1e-5f || hy <= 1e-5f) return false;
                    continue;
                }
                half = hx * k;
                halfOther = hy * k;
            }
            return true;
        }
    }

    /// <summary>Measures <see cref="BodyProfile"/>s from baked meshes (pure: the meshes come in world space with labels).</summary>
    internal static class BodyMeasure
    {
        /// <summary>Points farther than this from the bone line never count (m): the other leg, the torso, a skirt.</summary>
        public static readonly float[] MaxRadius = { 0.08f, 0.09f, 0.09f, 0.07f, 0.07f, 0.13f, 0.13f, 0.09f, 0.09f };

        /// <summary>Clothes count where they lie at most this far outside her skin (m); farther cloth hangs loose.</summary>
        public const float ClothMax = 0.03f;

        /// <summary>A segment's own body part, and the parts next to it whose skin may continue it (counted only up to 1.25x the
        /// own part's reach in the same cut: the skin blends across a joint).</summary>
        public static Region Own(Seg s) => s switch
        {
            Seg.Neck => Region.Neck, Seg.UpperArmL => Region.UpperArmL, Seg.UpperArmR => Region.UpperArmR,
            Seg.ForearmL => Region.ForearmL, Seg.ForearmR => Region.ForearmR, Seg.ThighL => Region.ThighL, Seg.ThighR => Region.ThighR,
            Seg.ShinL => Region.ShinL, _ => Region.ShinR,
        };

        public static bool Neighbour(Seg s, Region r) => s switch
        {
            Seg.Neck => r == Region.Torso || r == Region.Head,
            Seg.UpperArmL => r == Region.ForearmL, Seg.UpperArmR => r == Region.ForearmR,
            Seg.ForearmL => r == Region.UpperArmL || r == Region.HandL, Seg.ForearmR => r == Region.UpperArmR || r == Region.HandR,
            Seg.ThighL => r == Region.ShinL, Seg.ThighR => r == Region.ShinR,
            Seg.ShinL => r == Region.ThighL || r == Region.FootL, Seg.ShinR => r == Region.ThighR || r == Region.FootR,
            _ => false,
        };

        /// <summary>The neighbour a segment starts from (the rest of its neighbours are where it ends); None for the upper arm and
        /// thigh, whose torso side moves with the pose.</summary>
        public static Region Root(Seg s) => s switch
        {
            Seg.Neck => Region.Torso, Seg.ForearmL => Region.UpperArmL, Seg.ForearmR => Region.UpperArmR,
            Seg.ShinL => Region.ThighL, Seg.ShinR => Region.ThighR, _ => Region.None,
        };

        /// <summary>A triangle's part: the label two or three of its corners share, else its first corner's.</summary>
        public static Region TriangleRegion(Region[] label, int a, int b, int c)
        {
            Region la = label[a], lb = label[b], lc = label[c];
            return la == lb || la == lc ? la : lb == lc ? lb : la;
        }

        /// <summary>Labels for an unlabelled mesh (clothes) from the nearest labelled skin vertex within <paramref name="reach"/>
        /// (m), else <see cref="Region.None"/>.</summary>
        public static Region[] LabelByNearest(Vector3[] points, BakedMesh skin, float reach = 0.06f)
        {
            // a flat grid of 3 cm cells (sorted keys, no lists); the 27 cells round a point hold every skin vertex within 3 cm,
            // the next shell is searched only for points farther out
            const float cell = 0.03f;
            long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
            int C(float v) => (int)MathF.Floor(v / cell);
            int n = 0;
            var keys = new long[skin.P.Length];
            var idx = new int[skin.P.Length];
            for (int i = 0; i < skin.P.Length; i++)
            {
                if (skin.Label[i] == Region.None) continue;
                keys[n] = Key(C(skin.P[i].X), C(skin.P[i].Y), C(skin.P[i].Z));
                idx[n++] = i;
            }
            Array.Sort(keys, idx, 0, n);
            var start = new Dictionary<long, int>(n / 4 + 1);
            for (int i = 0; i < n; i++) if (i == 0 || keys[i] != keys[i - 1]) start[keys[i]] = i;
            var result = new Region[points.Length];
            int span = Math.Max(1, (int)MathF.Ceiling(reach / cell));
            float reach2 = reach * reach;
            for (int i = 0; i < points.Length; i++)
            {
                Vector3 p = points[i];
                int cx = C(p.X), cy = C(p.Y), cz = C(p.Z);
                float best = reach2;
                Region r = Region.None;
                for (int shell = 1; shell <= span; shell++)
                {
                    for (int dx = -shell; dx <= shell; dx++)
                        for (int dy = -shell; dy <= shell; dy++)
                            for (int dz = -shell; dz <= shell; dz++)
                            {
                                if (shell > 1 && Math.Abs(dx) < shell && Math.Abs(dy) < shell && Math.Abs(dz) < shell) continue; // searched already
                                long k = Key(cx + dx, cy + dy, cz + dz);
                                if (!start.TryGetValue(k, out int s0)) continue;
                                for (int j = s0; j < n && keys[j] == k; j++)
                                {
                                    float d2 = Vector3.DistanceSquared(p, skin.P[idx[j]]);
                                    if (d2 < best) { best = d2; r = skin.Label[idx[j]]; }
                                }
                            }
                    if (best <= (shell * cell) * (shell * cell)) break; // nothing nearer can lie beyond the cells searched
                }
                result[i] = r;
            }
            return result;
        }

        /// <summary>The whole body: every segment whose line is known, from the skin and clothes meshes given.</summary>
        public static BodyProfile Measure(SegLine[] lines, IReadOnlyList<BakedMesh> meshes, SegLine[] ends = null)
        {
            var body = new BodyProfile();
            // triangles by part, once
            var byRegion = new List<(BakedMesh Mesh, int Tri)>[(int)Region.Count];
            for (int r = 0; r < byRegion.Length; r++) byRegion[r] = new List<(BakedMesh, int)>();
            foreach (var m in meshes)
            {
                if (m?.P == null || m.Tri == null || m.Label == null || m.Label.Length != m.P.Length) continue;
                for (int t = 0; t + 2 < m.Tri.Length; t += 3)
                {
                    int a = m.Tri[t], b = m.Tri[t + 1], c = m.Tri[t + 2];
                    if ((uint)a >= (uint)m.P.Length || (uint)b >= (uint)m.P.Length || (uint)c >= (uint)m.P.Length) continue;
                    Region reg = TriangleRegion(m.Label, a, b, c);
                    if (reg < Region.Count) byRegion[(int)reg].Add((m, t));
                }
            }
            for (int s = 0; s < (int)Seg.Count && s < lines.Length; s++)
                if (lines[s].Ok) body.Segs[s] = MeasureSegment((Seg)s, lines[s], byRegion);
            if (ends != null)
                for (int i = 0; i < 4 && i < ends.Length; i++)
                    if (ends[i].Ok) body.Ends[i] = MeasureEnd(EndRegion(i), ends[i], byRegion);
            return body;
        }

        /// <summary>The hand's or foot's body part for limb <paramref name="limb"/> (0 arm L .. 3 leg R).</summary>
        public static Region EndRegion(int limb) => limb switch { 0 => Region.HandL, 1 => Region.HandR, 2 => Region.FootL, _ => Region.FootR };

        /// <summary>
        /// A hand's or foot's slab from its skin vertices, in the end bone's frame: <paramref name="line"/> runs from the joint (wrist,
        /// ankle) towards the tip bone (middle finger's base, toes). Its extent along that axis (3rd to 97th percentile), its centre
        /// off the bone line, its flat side (the widest spread across the axis) and its half width and thickness (92nd
        /// percentile). Not <see cref="EndShape.Measured"/> with fewer than 30 vertices.
        /// </summary>
        public static EndShape MeasureEnd(Region region, SegLine line, List<(BakedMesh Mesh, int Tri)>[] byRegion)
        {
            Quaternion inv = Quaternion.Inverse(line.Rot);
            Vector3 axis = PoseMath.Unit(Vector3.Transform(line.B - line.A, inv));
            var pts = new List<Vector3>();
            var seen = new Dictionary<BakedMesh, bool[]>();
            foreach (var (m, t) in byRegion[(int)region])
            {
                if (!m.Skin) continue;
                if (!seen.TryGetValue(m, out var done)) seen[m] = done = new bool[m.P.Length];
                for (int c = 0; c < 3; c++)
                {
                    int v = m.Tri[t + c];
                    if (done[v] || m.Label[v] != region) continue;
                    done[v] = true;
                    pts.Add(Vector3.Transform(m.P[v] - line.A, inv));
                }
            }
            float tip = Vector3.Distance(line.A, line.B);
            var shape = EndShape.Estimate(region >= Region.FootL, axis, tip);
            int n = pts.Count;
            if (n < 30) return shape;
            var along = new float[n];
            Vector3 centre = Vector3.Zero;
            for (int i = 0; i < n; i++)
            {
                along[i] = Vector3.Dot(pts[i], axis);
                centre += pts[i] - axis * along[i];
            }
            centre /= n;
            // the flat side: the main direction of the spread across the axis (2 x 2 covariance in a basis square to it)
            Vector3 u = PoseMath.AnyPerpendicular(axis), w = Vector3.Cross(axis, u);
            double cuu = 0, cww = 0, cuw = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3 r = pts[i] - axis * along[i] - centre;
                double a = Vector3.Dot(r, u), b = Vector3.Dot(r, w);
                cuu += a * a;
                cww += b * b;
                cuw += a * b;
            }
            double angle = 0.5 * Math.Atan2(2 * cuw, cuu - cww);
            Vector3 width = PoseMath.Unit(u * (float)Math.Cos(angle) + w * (float)Math.Sin(angle));
            Vector3 thick = Vector3.Cross(axis, width);
            var half = new float[n];
            var thin = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 r = pts[i] - axis * along[i] - centre;
                half[i] = Math.Abs(Vector3.Dot(r, width));
                thin[i] = Math.Abs(Vector3.Dot(r, thick));
            }
            Array.Sort(along);
            Array.Sort(half);
            Array.Sort(thin);
            float P(float[] a, float q) => a[Math.Clamp((int)(q * (a.Length - 1)), 0, a.Length - 1)];
            shape.Centre = centre;
            shape.Width = width;
            shape.From = P(along, 0.03f);
            shape.To = P(along, 0.97f);
            shape.HalfWidth = P(half, 0.92f);
            shape.HalfThick = Math.Min(P(thin, 0.92f), shape.HalfWidth);
            shape.Measured = true;
            return shape;
        }

        private struct Cut { public Vector3 P; public bool Skin, Own; }

        /// <summary>One segment: each station's plane cuts the triangles of its part and its neighbours (each crossing edge gives a
        /// point); the reach of the accepted points per sector is kept.</summary>
        public static SegProfile MeasureSegment(Seg seg, SegLine line, List<(BakedMesh Mesh, int Tri)>[] byRegion)
        {
            var prof = new SegProfile();
            Vector3 axisW = PoseMath.Unit(line.B - line.A);
            prof.Length = Vector3.Distance(line.A, line.B);
            Quaternion inv = Quaternion.Inverse(line.Rot);
            prof.Axis = PoseMath.Unit(Vector3.Transform(axisW, inv));
            prof.X = PoseMath.AnyPerpendicular(prof.Axis);
            prof.Y = Vector3.Cross(prof.Axis, prof.X);
            float maxR = MaxRadius[(int)seg];
            var tris = new List<(BakedMesh Mesh, int Tri, bool Own)>();
            for (int r = 0; r < (int)Region.Count; r++)
            {
                bool own = (Region)r == Own(seg);
                if (!own && !Neighbour(seg, (Region)r)) continue;
                foreach (var (m, t) in byRegion[r]) tris.Add((m, t, own));
            }
            // each triangle's extent along the segment, once (a station's plane only cuts the ones spanning it)
            int n = tris.Count;
            var lo = new float[n];
            var hi = new float[n];
            for (int i = 0; i < n; i++)
            {
                var (m, t, _) = tris[i];
                float da = Vector3.Dot(m.P[m.Tri[t]] - line.A, axisW), db = Vector3.Dot(m.P[m.Tri[t + 1]] - line.A, axisW), dc = Vector3.Dot(m.P[m.Tri[t + 2]] - line.A, axisW);
                lo[i] = Math.Min(da, Math.Min(db, dc));
                hi[i] = Math.Max(da, Math.Max(db, dc));
            }
            var cuts = new List<Cut>();
            float near2 = (maxR + 0.05f) * (maxR + 0.05f);
            for (int st = 0; st < SegProfile.Stations; st++)
            {
                float along = SegProfile.AlongOf(st) * prof.Length;
                Vector3 centre = line.A + axisW * along;
                cuts.Clear();
                for (int i = 0; i < n; i++)
                {
                    if (lo[i] > along || hi[i] < along) continue;
                    var (m, t, own) = tris[i];
                    Vector3 a = m.P[m.Tri[t]], b = m.P[m.Tri[t + 1]], c = m.P[m.Tri[t + 2]];
                    if ((a - centre).LengthSquared() > near2 && (b - centre).LengthSquared() > near2 && (c - centre).LengthSquared() > near2) continue;
                    float da = Vector3.Dot(a - centre, axisW), db = Vector3.Dot(b - centre, axisW), dc = Vector3.Dot(c - centre, axisW);
                    AddCut(a, b, da, db, m.Skin, own, cuts);
                    AddCut(b, c, db, dc, m.Skin, own, cuts);
                    AddCut(c, a, dc, da, m.Skin, own, cuts);
                }
                // her own part's skin decides how far a neighbour's skin may count, and the skin how far clothes may
                float ownReach = 0f;
                int ownCount = 0;
                foreach (var cut in cuts)
                {
                    if (!cut.Skin || !cut.Own) continue;
                    float r = PoseMath.Across(cut.P - centre, axisW).Length();
                    if (r > maxR) continue;
                    ownReach = Math.Max(ownReach, r);
                    ownCount++;
                }
                if (ownCount < 8) continue;
                int o = st * SegProfile.Bins;
                foreach (var cut in cuts)
                {
                    if (!cut.Skin) continue;
                    Vector3 d = PoseMath.Across(cut.P - centre, axisW);
                    float r = d.Length();
                    if (r > maxR || (!cut.Own && r > 1.25f * ownReach)) continue;
                    int bin = Bin(prof, Vector3.Transform(d, inv));
                    prof.Skin[o + bin] = Math.Max(prof.Skin[o + bin], r);
                    prof.Points++;
                }
                FillGaps(prof.Skin, o);
                Array.Copy(prof.Skin, o, prof.Outer, o, SegProfile.Bins);
                foreach (var cut in cuts)
                {
                    if (cut.Skin) continue;
                    Vector3 d = PoseMath.Across(cut.P - centre, axisW);
                    float r = d.Length();
                    int bin = Bin(prof, Vector3.Transform(d, inv));
                    if (r > maxR + ClothMax || r > prof.Skin[o + bin] + ClothMax) continue;
                    prof.Outer[o + bin] = Math.Max(prof.Outer[o + bin], r);
                }
                prof.Ok[st] = true;
            }
            Reaches(seg, line, axisW, prof, byRegion);
            return prof;
        }

        /// <summary>Fills <see cref="SegProfile.RootReach"/> and <see cref="SegProfile.EndReach"/> from her neighbours' skin vertices
        /// (each once).</summary>
        private static void Reaches(Seg seg, SegLine line, Vector3 axisW, SegProfile prof, List<(BakedMesh Mesh, int Tri)>[] byRegion)
        {
            const int keep = 3;
            int n = SegProfile.Rings;
            var root = new float[n * keep];
            var end = new float[n * keep];
            for (int i = 0; i < root.Length; i++) { root[i] = float.NegativeInfinity; end[i] = float.PositiveInfinity; }
            float len = Math.Max(prof.Length, 1e-4f), far = n * SegProfile.RingWidth;
            var seen = new Dictionary<BakedMesh, bool[]>();
            Region rootPart = Root(seg);
            for (int r = 0; r < (int)Region.Count; r++)
            {
                if ((Region)r == Own(seg) || !Neighbour(seg, (Region)r)) continue;
                bool isRoot = (Region)r == rootPart;
                foreach (var (m, t) in byRegion[r])
                {
                    if (!m.Skin) continue;
                    if (!seen.TryGetValue(m, out var done)) seen[m] = done = new bool[m.P.Length];
                    for (int c = 0; c < 3; c++)
                    {
                        int v = m.Tri[t + c];
                        if (done[v]) continue;
                        done[v] = true;
                        Vector3 d = m.P[v] - line.A;
                        float along = Vector3.Dot(d, axisW) / len, dist = PoseMath.Across(d, axisW).Length();
                        if (dist >= far) continue;
                        int o = (int)(dist / SegProfile.RingWidth) * keep;
                        if (isRoot)
                        {
                            if (along < -0.5f || along > 0.75f) continue;
                            // keep the three farthest, largest first
                            for (int k = 0; k < keep; k++)
                                if (along > root[o + k]) { (root[o + k], along) = (along, root[o + k]); }
                        }
                        else
                        {
                            if (along < 0.25f || along > 1.5f) continue;
                            for (int k = 0; k < keep; k++)
                                if (along < end[o + k]) { (end[o + k], along) = (along, end[o + k]); }
                        }
                    }
                }
            }
            for (int k = 0; k < n; k++)
            {
                float a = root[k * keep + keep - 1], b = end[k * keep + keep - 1];
                prof.RootReach[k] = float.IsNegativeInfinity(a) ? float.NaN : a;
                prof.EndReach[k] = float.IsPositiveInfinity(b) ? float.NaN : b;
            }
        }

        private static void AddCut(Vector3 a, Vector3 b, float da, float db, bool skin, bool own, List<Cut> into)
        {
            if ((da > 0f) == (db > 0f) || da == db) return;
            into.Add(new Cut { P = a + (b - a) * (da / (da - db)), Skin = skin, Own = own });
        }

        private static int Bin(SegProfile p, Vector3 local)
        {
            float th = MathF.Atan2(Vector3.Dot(local, p.Y), Vector3.Dot(local, p.X));
            if (th < 0f) th += 2f * MathF.PI;
            return Math.Min(SegProfile.Bins - 1, (int)(th / (2f * MathF.PI) * SegProfile.Bins));
        }

        /// <summary>Empty sectors take the larger of their nearest filled neighbours (a sparse cut stays conservative).</summary>
        private static void FillGaps(float[] bins, int o)
        {
            int n = SegProfile.Bins;
            bool any = false;
            for (int b = 0; b < n; b++) if (bins[o + b] > 0f) { any = true; break; }
            if (!any) return;
            var copy = new float[n];
            Array.Copy(bins, o, copy, 0, n);
            for (int b = 0; b < n; b++)
            {
                if (copy[b] > 0f) continue;
                float left = 0f, right = 0f;
                for (int k = 1; k < n && left <= 0f; k++) left = copy[(b - k + n) % n];
                for (int k = 1; k < n && right <= 0f; k++) right = copy[(b + k) % n];
                bins[o + b] = Math.Max(left, right);
            }
        }
    }
}
