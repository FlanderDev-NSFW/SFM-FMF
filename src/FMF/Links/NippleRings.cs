using System;
using ExposureUnnoticed2.Master.Cosplay;
using RestraintHub;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// FMF's nipple anchors (the user, 2026-12-19: FMF ships nipple anchors): "Nipple rings", a free piece in the Wardrobe
    /// (Piercings &amp; body). A steel ring hangs through each nipple - at the game's piercing point (<see cref="HerBreasts"/>),
    /// in the plane of the nipple's direction and down - and its bottom is a connector that pulls that breast
    /// (<see cref="ConnectorPull.BreastLeft"/> / Right; through BreastPhysics when installed). The rings hang under her nipple
    /// points (they follow the breasts), placed again each frame, their scale kept at 1 whatever the breast's.
    /// </summary>
    internal static class NippleRings
    {
        public const string Id = "fmf/nipple-rings";
        private const float Major = 0.011f, Minor = 0.0016f, Depth = 0.003f;
        private static Garment _g;
        private static readonly GameObject[] _rings = new GameObject[2];
        private static readonly Transform[] _hooks = new Transform[2];
        private static Mesh _mesh;
        private static Material _metal;

        public static void Register()
        {
            _g = new Garment
            {
                Id = Id,
                Name = "Nipple rings",
                Description = "Steel rings to hook links to (FMF, Links). A link pulls the breast.",
                Set = "FMF",
                Series = CosplayType.GeneralUpperBody,
                Slot = "Piercings & body",
                Connectors = new[]
                {
                    new Connector { Id = "left", Label = () => "Left nipple ring", Bone = () => Hook(0), Pull = ConnectorPull.BreastLeft, Capacity = 1 },
                    new Connector { Id = "right", Label = () => "Right nipple ring", Bone = () => Hook(1), Pull = ConnectorPull.BreastRight, Capacity = 1 },
                },
            };
            Hub.Register(_g);
        }

        private static Transform Hook(int side) =>
            _g != null && _g.Shown && _hooks[side] != null && _hooks[side].gameObject.activeInHierarchy ? _hooks[side] : null;

        /// <summary>Late each frame, before the links: the rings on her nipples while she wears them.</summary>
        public static void Tick()
        {
            if (_g == null) return;
            bool shown = _g.Shown;
            for (int side = 0; side < 2; side++)
            {
                var n = HerBreasts.Nipple(side);
                if (n == null) continue;
                if (_rings[side] == null || _rings[side].transform.parent != n)
                {
                    if (!shown) continue;
                    Build(side, n);
                }
                var ring = _rings[side];
                if (ring.activeSelf != shown) ring.SetActive(shown);
                if (!shown) continue;
                Vector3 f = n.forward;
                Vector3 down = Vector3.ProjectOnPlane(Vector3.down, f);
                down = down.sqrMagnitude > 1e-4f ? down.normalized : -n.up;
                Vector3 side3 = Vector3.Cross(f, down);
                Vector3 pivot = n.position - f * Depth;
                // The torus lies in its x-y plane: its z (the ring's axis) sideways, its y down.
                ring.transform.SetPositionAndRotation(pivot + down * Major, Quaternion.LookRotation(side3, down));
                Vector3 s = n.lossyScale;
                ring.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, Mathf.Abs(s.x)), 1f / Mathf.Max(1e-4f, Mathf.Abs(s.y)), 1f / Mathf.Max(1e-4f, Mathf.Abs(s.z)));
                _hooks[side].position = pivot + down * (2f * Major);
            }
        }

        private static void Build(int side, Transform nipple)
        {
            if (_rings[side] != null) UnityEngine.Object.Destroy(_rings[side]);
            _mesh ??= Anchors.Torus(Major, Minor, 32, 10);
            _metal ??= Toon.Metal("FMF nipple ring", 0.06f);
            var go = new GameObject("FMF nipple ring " + (side == 0 ? "L" : "R"));
            go.transform.SetParent(nipple, false);
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _metal;
            var hook = new GameObject("Hook").transform;
            hook.SetParent(go.transform, false);
            _rings[side] = go;
            _hooks[side] = hook;
        }
    }
}
