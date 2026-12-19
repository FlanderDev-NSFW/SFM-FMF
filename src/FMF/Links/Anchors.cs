using System;
using System.Collections.Generic;
using RestraintHub;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// FMF's anchors (the user, 2026-12-19: FMF ships the anchors): a floor ring, a wall eye and a post, placed with the placing
    /// mode (Placed tab) like the restraint mods' placeables. Each has connectors; nothing happens at them with F - links are
    /// hooked in the Links tab. Models are built in code from brushed steel.
    /// </summary>
    internal static class Anchors
    {
        public const string FloorRing = "FMF.FloorRing", WallEye = "FMF.WallEye", Post = "FMF.Post";

        public static void Register()
        {
            Hub.Register(new Placeable
            {
                Id = FloorRing, Label = () => "Floor ring", MaxPerMap = 6, AreaRadius = 0.3f,
                FindSpot = () => PlaceSpot.InFront(0.8f),
                FindSpotAt = aim => aim.OnFloor ? aim.OnTheFloor() : PlaceSpot.No("a floor ring goes on the floor", aim.Point, Quaternion.identity),
                Show = p => BuildFloorRing(p.Root),
                Use = _ => "Hook a link to it in FMF's Links tab.",
                UseText = _ => "Floor ring",
                Connectors = new[] { new Connector { Id = "ring", Label = () => "Floor ring", Offset = new Vector3(0f, 0.075f, 0f), Capacity = 3 } },
            });
            Hub.Register(new Placeable
            {
                Id = WallEye, Label = () => "Wall eye", MaxPerMap = 6, AreaRadius = 0.3f,
                FindSpotAt = OnWall,
                Show = p => BuildWallEye(p.Root),
                Use = _ => "Hook a link to it in FMF's Links tab.",
                UseText = _ => "Wall eye",
                Connectors = new[] { new Connector { Id = "eye", Label = () => "Wall eye", Offset = new Vector3(0f, 0f, 0.07f), Capacity = 2 } },
            });
            Hub.Register(new Placeable
            {
                Id = Post, Label = () => "Post", MaxPerMap = 4, AreaRadius = 0.35f,
                FindSpot = () => PlaceSpot.InFront(1f),
                FindSpotAt = aim => aim.OnFloor ? aim.OnTheFloor() : PlaceSpot.No("a post stands on the floor", aim.Point, Quaternion.identity),
                Show = p => BuildPost(p.Root),
                Use = _ => "Hook a link to it in FMF's Links tab.",
                UseText = _ => "Post",
                Connectors = new[]
                {
                    new Connector { Id = "top", Label = () => "Post (top ring)", Offset = new Vector3(0f, 1.06f, 0.075f), Capacity = 2 },
                    new Connector { Id = "low", Label = () => "Post (low ring)", Offset = new Vector3(0f, 0.18f, 0.075f), Capacity = 2 },
                },
            });
        }

        private static PlaceSpot OnWall(PlaceAim aim)
        {
            var n = Vector3.ProjectOnPlane(aim.Normal, Vector3.up);
            if (Mathf.Abs(aim.Normal.y) > 0.5f || n.sqrMagnitude < 0.25f)
                return PlaceSpot.No("a wall eye goes on a wall", aim.Point, Quaternion.identity);
            if (aim.Point.y - FloorBelow(aim.Point) > 2.2f) return PlaceSpot.No("too high to reach", aim.Point, Quaternion.LookRotation(n.normalized));
            return new PlaceSpot { Position = aim.Point, Rotation = Quaternion.LookRotation(n.normalized, Vector3.up) };
        }

        private static float FloorBelow(Vector3 p) =>
            Physics.Raycast(p + Vector3.up * 0.05f, Vector3.down, out RaycastHit hit, 5f, MapAnchors.Mask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y - 1f;

        // --- models ------------------------------------------------------------------------------------------------------------

        private static Material _steel;

        private static Material Steel()
        {
            if (_steel != null) return _steel;
            _steel = Toon.Metal("FMF anchor steel");
            return _steel;
        }

        private static void Part(Transform root, string name, Mesh mesh, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Steel();
        }

        private static void BuildFloorRing(Transform root)
        {
            Part(root, "Plate", Cylinder(0.07f, 0.012f, 24), Vector3.zero, Quaternion.identity);
            Part(root, "Eye", Cylinder(0.012f, 0.035f, 12), new Vector3(0f, 0.012f, 0f), Quaternion.identity);
            Part(root, "Ring", Torus(0.035f, 0.0065f, 28, 10), new Vector3(0f, 0.075f, 0f), Quaternion.Euler(0f, 0f, 0f) * Quaternion.Euler(0f, 90f, 0f));
        }

        private static void BuildWallEye(Transform root)
        {
            var toWall = Quaternion.Euler(90f, 0f, 0f); // a cylinder's axis (y) out of the wall (z)
            Part(root, "Plate", Cylinder(0.05f, 0.01f, 24), Vector3.zero, toWall);
            Part(root, "Shank", Cylinder(0.01f, 0.035f, 12), new Vector3(0f, 0f, 0.01f), toWall);
            Part(root, "Ring", Torus(0.03f, 0.006f, 28, 10), new Vector3(0f, 0f, 0.07f), Quaternion.Euler(0f, 0f, 90f) * Quaternion.Euler(90f, 0f, 0f));
        }

        private static void BuildPost(Transform root)
        {
            Part(root, "Base", Cylinder(0.16f, 0.03f, 32), Vector3.zero, Quaternion.identity);
            Part(root, "Pole", Cylinder(0.04f, 1.15f, 20), new Vector3(0f, 0.03f, 0f), Quaternion.identity);
            Part(root, "Cap", Cylinder(0.05f, 0.025f, 20), new Vector3(0f, 1.18f, 0f), Quaternion.identity);
            foreach (float y in new[] { 1.06f, 0.18f })
            {
                Part(root, "Eye", Cylinder(0.01f, 0.04f, 12), new Vector3(0f, y, 0.035f), Quaternion.Euler(90f, 0f, 0f));
                Part(root, "Ring", Torus(0.03f, 0.006f, 28, 10), new Vector3(0f, y, 0.075f), Quaternion.Euler(0f, 0f, 90f) * Quaternion.Euler(90f, 0f, 0f));
            }
        }

        /// <summary>A ring in the x-z plane around the y axis... built in x-y (axis z), turned by the caller.</summary>
        public static Mesh Torus(float major, float minor, int around, int tube)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            for (int i = 0; i < around; i++)
            {
                float a = i * Mathf.PI * 2f / around;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                for (int j = 0; j < tube; j++)
                {
                    float b = j * Mathf.PI * 2f / tube;
                    var nn = dir * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    v.Add(dir * major + nn * minor);
                    n.Add(nn);
                }
            }
            var t = new List<int>();
            for (int i = 0; i < around; i++)
                for (int j = 0; j < tube; j++)
                {
                    int i2 = (i + 1) % around, j2 = (j + 1) % tube;
                    int a = i * tube + j, b = i2 * tube + j, c = i2 * tube + j2, d = i * tube + j2;
                    t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d); // clockwise seen from outside (Unity's front)
                }
            return Make("FMF torus", v, n, t);
        }

        /// <summary>A closed cylinder standing on the origin along +y.</summary>
        public static Mesh Cylinder(float r, float h, int sides)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * r); n.Add(d);
                v.Add(d * r + Vector3.up * h); n.Add(d);
            }
            for (int i = 0; i < sides; i++)
            {
                int a = i * 2, b = ((i + 1) % sides) * 2;
                t.Add(a); t.Add(a + 1); t.Add(b + 1); t.Add(a); t.Add(b + 1); t.Add(b);
            }
            foreach (var (y, up) in new[] { (0f, -1f), (h, 1f) })
            {
                int centre = v.Count;
                v.Add(new Vector3(0f, y, 0f)); n.Add(Vector3.up * up);
                for (int i = 0; i < sides; i++)
                {
                    float a = i * Mathf.PI * 2f / sides;
                    v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r)); n.Add(Vector3.up * up);
                }
                for (int i = 0; i < sides; i++)
                {
                    int a = centre + 1 + i, b = centre + 1 + (i + 1) % sides;
                    if (up > 0) { t.Add(centre); t.Add(b); t.Add(a); }
                    else { t.Add(centre); t.Add(a); t.Add(b); }
                }
            }
            return Make("FMF cylinder", v, n, t);
        }

        private static Mesh Make(string name, List<Vector3> v, List<Vector3> n, List<int> t)
        {
            var mesh = new Mesh { name = name };
            var lv = new Il2CppSystem.Collections.Generic.List<Vector3>();
            foreach (var x in v) lv.Add(x);
            var ln = new Il2CppSystem.Collections.Generic.List<Vector3>();
            foreach (var x in n) ln.Add(x);
            var lt = new Il2CppSystem.Collections.Generic.List<int>();
            foreach (var x in t) lt.Add(x);
            mesh.SetVertices(lv);
            mesh.SetNormals(ln);
            mesh.SetTriangles(lt, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
