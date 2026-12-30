using System;
using System.Collections.Generic;
using System.Numerics;

namespace FMF.Logic.Pose
{
    /// <summary>Items by grid cell, built once: keys sorted, one run of items per cell (no list per cell).</summary>
    internal sealed class CellIndex
    {
        private readonly int[] _items;
        private readonly Dictionary<long, (int From, int To)> _runs;

        public CellIndex(List<long> keys, List<int> items)
        {
            var k = keys.ToArray();
            _items = items.ToArray();
            Array.Sort(k, _items);
            _runs = new Dictionary<long, (int, int)>(k.Length / 4 + 1);
            for (int i = 0; i < k.Length;)
            {
                int j = i + 1;
                while (j < k.Length && k[j] == k[i]) j++;
                _runs[k[i]] = (i, j);
                i = j;
            }
        }

        public bool Find(long key, out int from, out int to)
        {
            if (_runs.TryGetValue(key, out var r)) { from = r.From; to = r.To; return true; }
            from = to = 0;
            return false;
        }

        public int this[int i] => _items[i];
        public int Cells => _runs.Count;
    }

    /// <summary>Her skin as points with outward normals, in a grid, for depth checks (AgentProbe's <c>pose clip</c> method).</summary>
    internal sealed class SkinCloud
    {
        /// <summary>Cell size: at least the reach the checks use (3 cm), so a point's 27 cells hold every vertex within it.</summary>
        public const float Cell = 0.03f;
        public readonly Vector3[] P, N;
        public readonly Region[] Label;
        private readonly CellIndex _grid;

        public SkinCloud(Vector3[] p, Vector3[] n, Region[] label)
        {
            P = p;
            N = n;
            Label = label;
            var keys = new List<long>(p.Length);
            var items = new List<int>(p.Length);
            for (int i = 0; i < p.Length; i++)
            {
                keys.Add(Key(C(p[i].X), C(p[i].Y), C(p[i].Z)));
                items.Add(i);
            }
            _grid = new CellIndex(keys, items);
        }

        public static long Key(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
        public static int C(float v) => (int)MathF.Floor(v / Cell);

        /// <summary>The nearest skin vertex within <paramref name="reach"/> (m), or -1.</summary>
        public int Nearest(Vector3 p, float reach)
        {
            int span = Math.Max(1, (int)MathF.Ceiling(reach / Cell));
            int cx = C(p.X), cy = C(p.Y), cz = C(p.Z), best = -1;
            float bd = reach * reach;
            for (int shell = 1; shell <= span; shell++)
            {
                for (int dx = -shell; dx <= shell; dx++)
                    for (int dy = -shell; dy <= shell; dy++)
                        for (int dz = -shell; dz <= shell; dz++)
                        {
                            if (shell > 1 && Math.Abs(dx) < shell && Math.Abs(dy) < shell && Math.Abs(dz) < shell) continue; // searched already
                            if (!_grid.Find(Key(cx + dx, cy + dy, cz + dz), out int from, out int to)) continue;
                            for (int k = from; k < to; k++)
                            {
                                int j = _grid[k];
                                float d2 = Vector3.DistanceSquared(p, P[j]);
                                if (d2 < bd) { bd = d2; best = j; }
                            }
                        }
                if (bd <= shell * Cell * shell * Cell) break; // nothing nearer lies beyond the cells searched
            }
            return best;
        }

        /// <summary>How far <paramref name="p"/> is under her skin (m; 0 = outside): behind the nearest skin vertex against its
        /// normal, within <paramref name="tangent"/> sideways of it.</summary>
        public float DepthUnder(Vector3 p, float reach, float tangent, out int vertex)
        {
            vertex = Nearest(p, reach);
            if (vertex < 0) return 0f;
            float s = Vector3.Dot(p - P[vertex], N[vertex]);
            float side2 = Vector3.DistanceSquared(p, P[vertex]) - s * s;
            return s < 0f && side2 < tangent * tangent ? -s : 0f;
        }
    }

    /// <summary>One restraint mesh (world), cleaned up for the check: positions merged, repeated faces dropped (models drawn
    /// double-sided repeat them), closedness found (every edge shared by two faces).</summary>
    internal sealed class SolidMesh
    {
        public string Name;
        public Vector3[] P;
        public int[] Tri;
        public bool[] Unique;   // a position's first copy
        public int Vertices, Dropped;
        public bool Closed;
        /// <summary>+1 when the faces wind outward as Unity draws them (clockwise from outside), -1 when the mesh is inside out.</summary>
        public float Outward = 1f;

        public static SolidMesh From(string name, Vector3[] p, int[] tri)
        {
            var m = new SolidMesh { Name = name, P = p, Unique = new bool[p.Length] };
            var canon = new int[p.Length];
            var byPos = new Dictionary<(int, int, int), int>();
            for (int i = 0; i < p.Length; i++)
            {
                var k = ((int)MathF.Round(p[i].X * 1e5f), (int)MathF.Round(p[i].Y * 1e5f), (int)MathF.Round(p[i].Z * 1e5f));
                if (!byPos.TryGetValue(k, out int ci)) { byPos[k] = ci = i; m.Unique[i] = true; }
                canon[i] = ci;
            }
            m.Vertices = byPos.Count;
            var keep = new List<int>(tri.Length);
            var faces = new HashSet<(int, int, int)>();
            var edges = new Dictionary<(int, int), int>();
            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                if ((uint)tri[t] >= (uint)p.Length || (uint)tri[t + 1] >= (uint)p.Length || (uint)tri[t + 2] >= (uint)p.Length) continue;
                int i0 = canon[tri[t]], i1 = canon[tri[t + 1]], i2 = canon[tri[t + 2]];
                if (i0 == i1 || i1 == i2 || i0 == i2) continue;
                int lo = Math.Min(i0, Math.Min(i1, i2)), hi = Math.Max(i0, Math.Max(i1, i2));
                if (!faces.Add((lo, i0 + i1 + i2 - lo - hi, hi))) continue;
                keep.Add(i0); keep.Add(i1); keep.Add(i2);
                foreach (var (a, b) in new[] { (i0, i1), (i1, i2), (i2, i0) })
                {
                    var e = a < b ? (a, b) : (b, a);
                    edges[e] = edges.TryGetValue(e, out int c) ? c + 1 : 1;
                }
            }
            m.Tri = keep.ToArray();
            m.Dropped = (tri.Length - m.Tri.Length) / 3;
            m.Closed = edges.Count > 0;
            foreach (int c in edges.Values) if (c != 2) { m.Closed = false; break; }
            Vector3 centre = Vector3.Zero;
            foreach (int i in byPos.Values) centre += p[i];
            centre /= Math.Max(1, byPos.Count);
            double vol = 0;
            for (int t = 0; t + 2 < m.Tri.Length; t += 3)
                vol += Vector3.Dot(p[m.Tri[t]] - centre, Vector3.Cross(p[m.Tri[t + 1]] - centre, p[m.Tri[t + 2]] - centre));
            m.Outward = vol < 0 ? -1f : 1f;
            return m;
        }
    }

    /// <summary>What a check found for one restraint mesh.</summary>
    internal struct CheckResult
    {
        public string Name;
        /// <summary>The restraint's vertices under her skin: how many and the deepest (m), at which of her parts.</summary>
        public int IntoSkin;
        public float IntoSkinDepth;
        public Region IntoSkinAt;
        /// <summary>Her skin inside the restraint's solid: how many vertices and the deepest (m).</summary>
        public int SkinInside;
        public float SkinInsideDepth;
        public Region SkinInsideAt;
        public bool Parity;
        public float Worst => Math.Max(IntoSkinDepth, SkinInsideDepth);
    }

    /// <summary>
    /// A restraint mesh's faces for nearest-face and inside queries, built once per check: by 1 cm cell (each face in the cells its
    /// box covers, searched in shells outward), which 3 cm cells hold any face (a quick "nothing within the reach"), and for a closed
    /// mesh by 1 cm cell square to each axis (rays). One thread at a time: the nearest search marks the faces it has seen.
    /// </summary>
    internal sealed class FaceGrid
    {
        public const float Fine = 0.01f;
        public readonly Vector3 Min, Max;
        private readonly SolidMesh _m;
        private readonly Vector3[] _lo, _hi;
        private readonly CellIndex _fine;
        private readonly HashSet<long> _coarse = new HashSet<long>();
        private readonly CellIndex[] _rays;
        private readonly int[] _seen;
        private int _query;

        private static int F(float v) => (int)MathF.Floor(v / Fine);
        private static int C(float v) => (int)MathF.Floor(v / MeshCheck.Reach);
        private static long K2(int a, int b) => ((long)(a & 0x3FFFFFFF) << 32) | (uint)(b & 0x3FFFFFFF);

        public FaceGrid(SolidMesh m)
        {
            _m = m;
            int nt = m.Tri.Length / 3;
            _lo = new Vector3[nt];
            _hi = new Vector3[nt];
            _seen = new int[nt];
            var keys = new List<long>(nt * 4);
            var items = new List<int>(nt * 4);
            var rk = m.Closed ? new[] { new List<long>(nt * 2), new List<long>(nt * 2), new List<long>(nt * 2) } : null;
            var ri = m.Closed ? new[] { new List<int>(nt * 2), new List<int>(nt * 2), new List<int>(nt * 2) } : null;
            Vector3 all0 = new Vector3(float.MaxValue), all1 = new Vector3(float.MinValue);
            for (int f = 0; f < nt; f++)
            {
                int t = f * 3;
                Vector3 a = m.P[m.Tri[t]], b = m.P[m.Tri[t + 1]], c = m.P[m.Tri[t + 2]];
                Vector3 mn = Vector3.Min(Vector3.Min(a, b), c), mx = Vector3.Max(Vector3.Max(a, b), c);
                _lo[f] = mn;
                _hi[f] = mx;
                int x0 = F(mn.X), x1 = F(mx.X), y0 = F(mn.Y), y1 = F(mx.Y), z0 = F(mn.Z), z1 = F(mx.Z);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 40000) continue; // a huge face (a wall plate): left out
                all0 = Vector3.Min(all0, mn);
                all1 = Vector3.Max(all1, mx);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        for (int z = z0; z <= z1; z++) { keys.Add(SkinCloud.Key(x, y, z)); items.Add(f); }
                for (int x = C(mn.X); x <= C(mx.X); x++)
                    for (int y = C(mn.Y); y <= C(mx.Y); y++)
                        for (int z = C(mn.Z); z <= C(mx.Z); z++) _coarse.Add(SkinCloud.Key(x, y, z));
                if (!m.Closed) continue;
                for (int ax = 0; ax < 3; ax++)
                {
                    // the plane square to the ray's axis: (y, z) for x rays, (x, z) for y rays, (x, y) for z rays
                    (float lo1, float hi1, float lo2, float hi2) = ax == 0 ? (mn.Y, mx.Y, mn.Z, mx.Z) : ax == 1 ? (mn.X, mx.X, mn.Z, mx.Z) : (mn.X, mx.X, mn.Y, mx.Y);
                    for (int u = F(lo1); u <= F(hi1); u++)
                        for (int w = F(lo2); w <= F(hi2); w++) { rk[ax].Add(K2(u, w)); ri[ax].Add(f); }
                }
            }
            Min = all0;
            Max = all1;
            _fine = new CellIndex(keys, items);
            if (m.Closed) _rays = new[] { new CellIndex(rk[0], ri[0]), new CellIndex(rk[1], ri[1]), new CellIndex(rk[2], ri[2]) };
        }

        /// <summary>Whether any face may lie within the reach of <paramref name="p"/> (its nearest point is in a 3 cm cell next to p's).</summary>
        public bool Near(Vector3 p)
        {
            int cx = C(p.X), cy = C(p.Y), cz = C(p.Z);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (_coarse.Contains(SkinCloud.Key(cx + dx, cy + dy, cz + dz))) return true;
            return false;
        }

        /// <summary>The squared distance to the nearest face within the reach (else more than the reach squared), and the signed
        /// distance along that face's normal.</summary>
        public float Nearest(Vector3 p, out float along)
        {
            float bd = MeshCheck.Reach * MeshCheck.Reach * 1.0001f;
            along = 0f;
            if (++_query == int.MaxValue) { Array.Clear(_seen, 0, _seen.Length); _query = 1; }
            int cx = F(p.X), cy = F(p.Y), cz = F(p.Z), span = (int)MathF.Ceiling(MeshCheck.Reach / Fine);
            for (int s = 0; s <= span; s++)
            {
                for (int dx = -s; dx <= s; dx++)
                    for (int dy = -s; dy <= s; dy++)
                        for (int dz = -s; dz <= s; dz++)
                        {
                            if (Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz))) != s) continue; // an inner shell: searched
                            if (!_fine.Find(SkinCloud.Key(cx + dx, cy + dy, cz + dz), out int from, out int to)) continue;
                            for (int k = from; k < to; k++)
                            {
                                int f = _fine[k];
                                if (_seen[f] == _query) continue;
                                _seen[f] = _query;
                                Vector3 o = Vector3.Max(Vector3.Max(_lo[f] - p, p - _hi[f]), Vector3.Zero);
                                if (o.LengthSquared() >= bd) continue; // its box is no nearer than the best so far
                                int t = f * 3;
                                Vector3 a = _m.P[_m.Tri[t]], b = _m.P[_m.Tri[t + 1]], c = _m.P[_m.Tri[t + 2]];
                                Vector3 q = MeshCheck.Closest(p, a, b, c);
                                float d2 = Vector3.DistanceSquared(p, q);
                                if (d2 >= bd) continue;
                                bd = d2;
                                Vector3 fn = Vector3.Cross(b - a, c - a);
                                along = fn.LengthSquared() > 1e-14f ? Vector3.Dot(p - q, Vector3.Normalize(fn)) : 0f;
                            }
                        }
                if (bd <= s * Fine * s * Fine) break; // every face not seen yet lies at least s cells away
            }
            return bd;
        }

        /// <summary>Inside a closed mesh by ray parity: 2 of 3 axis rays odd, the third cast only when the first two disagree.</summary>
        public bool Inside(Vector3 p)
        {
            bool o0 = Odd(p, 0), o1 = Odd(p, 1);
            return o0 == o1 ? o0 : Odd(p, 2);
        }

        private bool Odd(Vector3 p, int ax)
        {
            if (_rays == null) return false;
            (float u, float w) = ax == 0 ? (p.Y, p.Z) : ax == 1 ? (p.X, p.Z) : (p.X, p.Y);
            if (!_rays[ax].Find(K2(F(u), F(w)), out int from, out int to)) return false;
            Vector3 dir = ax == 0 ? Vector3.UnitX : ax == 1 ? Vector3.UnitY : Vector3.UnitZ;
            int n = 0;
            for (int k = from; k < to; k++)
            {
                int t = _rays[ax][k] * 3;
                if (MeshCheck.RayHits(p, dir, _m.P[_m.Tri[t]], _m.P[_m.Tri[t + 1]], _m.P[_m.Tri[t + 2]])) n++;
            }
            return (n & 1) == 1;
        }
    }

    /// <summary>
    /// A restraint against her skin, both ways (AgentProbe's <c>pose clip</c>, L3 2026-12-29): its vertices under her skin
    /// (her normals: independent of the restraint's winding), and her vertices inside its solid. For the second, a closed mesh
    /// uses ray parity along the three axes (2 of 3 odd = inside: independent of winding, mixed winding included); an open one
    /// the nearest face's normal, turned by the mesh's signed volume.
    /// </summary>
    internal static class MeshCheck
    {
        public const float Reach = 0.03f, Tangent = 0.012f, Eps = 0.001f;

        public static CheckResult Check(SkinCloud skin, SolidMesh m)
        {
            var r = new CheckResult { Name = m.Name, IntoSkinAt = Region.None, SkinInsideAt = Region.None, Parity = m.Closed };
            for (int i = 0; i < m.P.Length; i++)
            {
                if (!m.Unique[i]) continue;
                float d = skin.DepthUnder(m.P[i], Reach, Tangent, out int v);
                if (d <= Eps) continue;
                r.IntoSkin++;
                if (d > r.IntoSkinDepth) { r.IntoSkinDepth = d; r.IntoSkinAt = skin.Label?[v] ?? Region.None; }
            }
            if (m.Tri.Length < 3) return r;
            var faces = new FaceGrid(m);
            Vector3 lo = faces.Min - new Vector3(Reach), hi = faces.Max + new Vector3(Reach);
            for (int i = 0; i < skin.P.Length; i++)
            {
                Vector3 p = skin.P[i];
                if (p.X < lo.X || p.Y < lo.Y || p.Z < lo.Z || p.X > hi.X || p.Y > hi.Y || p.Z > hi.Z) continue; // far from it
                if (!faces.Near(p)) continue; // no face within the reach
                float depth;
                if (m.Closed)
                {
                    // inside by parity (independent of winding), then only her points inside need their depth
                    if (!faces.Inside(p)) continue;
                    float bd = faces.Nearest(p, out _);
                    if (bd > Reach * Reach) continue; // too deep inside a thick part to say
                    depth = MathF.Sqrt(bd);
                }
                else
                {
                    float bd = faces.Nearest(p, out float bs);
                    if (bd > Reach * Reach) continue;
                    // Unity's front faces wind clockwise seen from outside: cross(b - a, c - a) points out (turned for a mesh wound
                    // inside out); the nearest point must lie nearly along the face's normal.
                    float sgn = bs * m.Outward;
                    if (!(sgn < -Eps && bd - sgn * sgn < 0.002f * 0.002f)) continue;
                    depth = MathF.Sqrt(bd);
                }
                if (depth <= Eps) continue;
                r.SkinInside++;
                if (depth > r.SkinInsideDepth) { r.SkinInsideDepth = depth; r.SkinInsideAt = skin.Label?[i] ?? Region.None; }
            }
            return r;
        }

        /// <summary>Möller-Trumbore, counting hits in front of the origin; an edge or corner hit counts on one side only
        /// (half-open barycentric test), so a ray through a shared edge is counted once.</summary>
        public static bool RayHits(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 e1 = b - a, e2 = c - a, pv = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, pv);
            if (MathF.Abs(det) < 1e-12f) return false;
            float inv = 1f / det;
            Vector3 tv = o - a;
            float u = Vector3.Dot(tv, pv) * inv;
            if (u < 0f || u >= 1f) return false;
            Vector3 qv = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(d, qv) * inv;
            if (v < 0f || u + v >= 1f) return false;
            return Vector3.Dot(e2, qv) * inv > 0f;
        }

        /// <summary>Closest point on triangle abc to p (Ericson, Real-Time Collision Detection 5.1.5).</summary>
        public static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float den = 1f / (va + vb + vc);
            return a + ab * (vb * den) + ac * (vc * den);
        }
    }
}
