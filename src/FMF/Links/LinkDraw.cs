using System;
using System.Collections.Generic;
using FMF.Logic.Links;
using UnityEngine;
using NVector3 = System.Numerics.Vector3;
using NQuaternion = System.Numerics.Quaternion;

namespace FMF.Links
{
    /// <summary>
    /// How a link looks: a chain of oval links (one mesh, drawn instanced each frame), a round rope or a flat leather leash (a
    /// tube rebuilt each frame along the simulated joints). Sizes per kind (<see cref="Pitch"/>, <see cref="Thickness"/>) are also
    /// the simulation's. Drawn on the Default layer with shadows; nothing here is raycast or saved.
    /// </summary>
    internal sealed class LinkDraw
    {
        /// <summary>Joint spacing (a chain: its links' inside length). <paramref name="fine"/>: a link at a breast - a fine chain
        /// (1.2 cm links of 1.6 mm wire, as NippleTether's), a thin cord or strap.</summary>
        public static float Pitch(LinkKind k, bool fine = false) => k == LinkKind.Chain ? (fine ? 0.012f : 0.032f) : (fine ? 0.025f : 0.05f);
        public static float Thickness(LinkKind k, bool fine = false) =>
            (k == LinkKind.Chain ? 0.0045f : k == LinkKind.Rope ? 0.006f : 0.004f) * (fine ? (k == LinkKind.Chain ? 0.36f : 0.5f) : 1f);

        private static Mesh _linkMesh, _fineMesh;
        private static Material _metal, _rope, _leather;
        private readonly LinkKind _kind;
        private readonly bool _fine;
        private GameObject _tube;
        private Mesh _tubeMesh;
        private Matrix4x4[] _matrices;
        private Vector3[] _verts;
        private int[] _tris;

        public LinkDraw(LinkKind kind, bool fine) { _kind = kind; _fine = fine; }

        public void Draw(TetherChain chain, bool visible)
        {
            if (_kind == LinkKind.Chain) DrawChain(chain, visible);
            else DrawTube(chain, visible);
        }

        public void Destroy()
        {
            if (_tube != null) UnityEngine.Object.Destroy(_tube);
            if (_tubeMesh != null) UnityEngine.Object.Destroy(_tubeMesh);
            _tube = null;
            _tubeMesh = null;
        }

        // --- chain ------------------------------------------------------------------------------------------------------------

        private void DrawChain(TetherChain c, bool visible)
        {
            if (!visible || c == null || c.Segments < 1) return;
            EnsureShared();
            int n = c.Segments;
            if (_matrices == null || _matrices.Length < n) _matrices = new Matrix4x4[Math.Max(n, 64)];
            for (int k = 0; k < n; k++)
            {
                var (centre, rot) = c.Link(k);
                _matrices[k] = Matrix4x4.TRS(new Vector3(centre.X, centre.Y, centre.Z), new Quaternion(rot.X, rot.Y, rot.Z, rot.W), Vector3.one);
            }
            // One draw per link: the game's toon shader (outline pass) has no instancing.
            var mesh = _fine ? _fineMesh : _linkMesh;
            for (int k = 0; k < n; k++) Graphics.DrawMesh(mesh, _matrices[k], _metal, 0);
        }

        /// <summary>One oval link: a tube of radius <c>w</c> around a stadium (two half circles joined by straights) lying in the
        /// x-y plane, long axis x; its inside is one pitch long, so neighbours interlock (as <see cref="TetherChain.Link"/> places them).</summary>
        private static Mesh LinkMesh(float pitch, float w)
        {
            float rEnd = pitch * 0.32f;                    // centreline radius of the round ends
            float half = Math.Max(0f, pitch * 0.5f + w - rEnd); // half the straight part (inside length ~ pitch)
            const int around = 28, tube = 8;
            var path = new List<(Vector3 P, Vector3 Out)>();
            for (int i = 0; i < around; i++)
            {
                float t = (float)i / around * 4f; // four quarters: right end, top straight, left end, bottom straight (by angle)
                float a = (float)i / around * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                float cx = dir.x >= 0 ? half : -half;
                path.Add((new Vector3(cx + dir.x * rEnd, dir.y * rEnd, 0f), dir));
            }
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            for (int i = 0; i < around; i++)
            {
                var (p, o) = path[i];
                for (int j = 0; j < tube; j++)
                {
                    float b = (float)j / tube * Mathf.PI * 2f;
                    var n = o * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    verts.Add(p + n * w);
                    norms.Add(n);
                }
            }
            var tris = new List<int>();
            for (int i = 0; i < around; i++)
                for (int j = 0; j < tube; j++)
                {
                    int i2 = (i + 1) % around, j2 = (j + 1) % tube;
                    int a = i * tube + j, b = i2 * tube + j, c = i2 * tube + j2, d = i * tube + j2;
                    tris.Add(a); tris.Add(b); tris.Add(c); // clockwise seen from outside (Unity's front); the other way showed
                    tris.Add(a); tris.Add(c); tris.Add(d); // the inside and the links looked black
                }
            var mesh = new Mesh { name = "FMF link" };
            mesh.SetVertices(ToList(verts));
            mesh.SetNormals(ToList(norms));
            mesh.SetTriangles(ToIntList(tris), 0);
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return mesh;
        }

        // --- rope and leash -------------------------------------------------------------------------------------------------

        private void DrawTube(TetherChain c, bool visible)
        {
            if (_tube == null)
            {
                EnsureShared();
                _tube = new GameObject("FMF link " + _kind);
                UnityEngine.Object.DontDestroyOnLoad(_tube);
                _tubeMesh = new Mesh { name = "FMF link " + _kind };
                _tubeMesh.MarkDynamic();
                _tube.AddComponent<MeshFilter>().sharedMesh = _tubeMesh;
                _tube.AddComponent<MeshRenderer>().sharedMaterial = _kind == LinkKind.Rope ? _rope : _leather;
            }
            bool show = visible && c != null && c.Count >= 2;
            if (_tube.activeSelf != show) _tube.SetActive(show);
            if (!show) return;
            int n = c.Count;
            bool flat = _kind == LinkKind.Leash;
            int sides = flat ? 4 : 8;
            float r = Thickness(_kind, _fine);
            float width = (flat ? 0.011f : r) * (_fine && flat ? 0.5f : 1f); // half width of the strap
            int vCount = n * sides;
            if (_verts == null || _verts.Length != vCount)
            {
                _verts = new Vector3[vCount];
                _tris = new int[(n - 1) * sides * 6];
                int t = 0;
                for (int i = 0; i + 1 < n; i++)
                    for (int j = 0; j < sides; j++)
                    {
                        int j2 = (j + 1) % sides;
                        int a = i * sides + j, b = (i + 1) * sides + j, cc = (i + 1) * sides + j2, d = i * sides + j2;
                        _tris[t++] = a; _tris[t++] = b; _tris[t++] = cc;
                        _tris[t++] = a; _tris[t++] = cc; _tris[t++] = d;
                    }
                _tubeMesh.Clear();
            }
            Vector3 prevSide = Vector3.right;
            for (int i = 0; i < n; i++)
            {
                NVector3 a = c.Joint(Math.Max(0, i - 1)), b = c.Joint(Math.Min(n - 1, i + 1));
                var p = c.Joint(i);
                Vector3 axis = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
                if (axis.sqrMagnitude < 1e-12f) axis = Vector3.down;
                axis.Normalize();
                Vector3 side = Vector3.Cross(axis, Vector3.up);
                if (side.sqrMagnitude < 1e-6f) side = prevSide;
                side.Normalize();
                if (Vector3.Dot(side, prevSide) < 0f) side = -side; // no sudden twist
                prevSide = side;
                Vector3 up = Vector3.Cross(side, axis).normalized;
                var centre = new Vector3(p.X, p.Y, p.Z);
                for (int j = 0; j < sides; j++)
                {
                    float ang = (float)j / sides * Mathf.PI * 2f + (flat ? Mathf.PI / 4f : 0f);
                    float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                    _verts[i * sides + j] = centre + side * (cs * (flat ? width * 1.41f : r)) + up * (sn * (flat ? r * 1.41f * 0.5f : r));
                }
            }
            _tubeMesh.SetVertices(ToList(_verts));
            if (_tubeMesh.GetIndexCount(0) != (uint)_tris.Length) _tubeMesh.SetTriangles(ToIntList(_tris), 0);
            _tubeMesh.RecalculateNormals();
            _tubeMesh.RecalculateBounds();
        }

        // --- shared ---------------------------------------------------------------------------------------------------------

        private static void EnsureShared()
        {
            if (_linkMesh == null) _linkMesh = LinkMesh(Pitch(LinkKind.Chain), Thickness(LinkKind.Chain));
            if (_fineMesh == null) _fineMesh = LinkMesh(Pitch(LinkKind.Chain, true), Thickness(LinkKind.Chain, true));
            if (_metal == null) _metal = Toon.Metal("FMF link metal", 0.08f);
            if (_rope == null) _rope = Toon.Plain("FMF link rope", new Color(0.78f, 0.66f, 0.46f), 0.1f, 0.15f);
            if (_leather == null) _leather = Toon.Plain("FMF link leather", new Color(0.16f, 0.11f, 0.09f), 0.3f, 0.15f);
        }

        private static Il2CppSystem.Collections.Generic.List<Vector3> ToList(IEnumerable<Vector3> v)
        {
            var l = new Il2CppSystem.Collections.Generic.List<Vector3>();
            foreach (var x in v) l.Add(x);
            return l;
        }

        private static Il2CppSystem.Collections.Generic.List<int> ToIntList(IEnumerable<int> v)
        {
            var l = new Il2CppSystem.Collections.Generic.List<int>();
            foreach (var x in v) l.Add(x);
            return l;
        }
    }
}
