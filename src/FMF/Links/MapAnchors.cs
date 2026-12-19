using System;
using FMF.Logic.Links;
using RestraintHub;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// Poles and railings of the game's maps as link ends (the user, 2026-12-19: only thin, solid, static things). A candidate is
    /// a non-trigger collider on a level layer (not hers, NPCs, UI, invisible blockers - as <see cref="EnvironmentProbe"/>), not
    /// moved by physics, whose shape is a bar: a capsule up to <see cref="Thin"/> thick; a box (its own axes) thin in two
    /// directions and long in the third, or the top edge of a thin, long panel (a railing's collider is often one panel); any other
    /// collider by its world bounds, as a vertical or horizontal bar. The end is the aimed point on it; its key keeps the map and
    /// the point (<see cref="ConnectorKey.Map"/>).
    /// </summary>
    internal static class MapAnchors
    {
        public const float Thin = 0.16f, Long = 0.35f, PanelTop = 0.15f;
        public const int Capacity = 2;
        private static int _mask = -1;

        public static int Mask
        {
            get
            {
                if (_mask != -1) return _mask;
                int excluded = 0;
                foreach (string name in new[] { "Player", "PlayerFace", "PlayerBlocker", "UI", "Npc", "Ignore Raycast", "CensorFaceCamera", "LensFlareBlocker" })
                {
                    int layer = LayerMask.NameToLayer(name);
                    if (layer >= 0) excluded |= 1 << layer;
                }
                excluded |= 1 << Ui.Icons.Layer;
                _mask = ~excluded;
                return _mask;
            }
        }

        public static LiveConnector Resolve(string key)
        {
            string stage = ConnectorKey.StageOf(key);
            if (stage.Length == 0 || stage != Placements.Stage) return null;
            if (!ConnectorKey.TryPosition(key, out float x, out float y, out float z)) return null;
            return new LiveConnector
            {
                HasFixed = true,
                Fixed = new Vector3(x, y, z),
                Info = new ConnectorInfo { Key = key, Name = "Pole / railing", OnBody = false, Pull = PullEffect.None, Capacity = Capacity, Stage = stage },
            };
        }

        /// <summary>Whether the aimed collider is a pole or a railing: null if yes, else why not (shown in the link mode).</summary>
        public static string Check(RaycastHit hit)
        {
            var c = hit.collider;
            if (c == null) return "nothing there";
            if (c.isTrigger) return "not solid";
            var rb = c.attachedRigidbody;
            if (rb != null && !rb.isKinematic) return "it moves";
            for (Transform t = c.transform; t != null; t = t.parent)
                if (t.name.IndexOf("PlayerBlocker", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("Npc", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "not a solid object";
            if ((Mask & (1 << c.gameObject.layer)) == 0) return "not part of the map";

            if (!Visible(c)) return "nothing to see there (an invisible wall)";

            var shape = Shape(c, hit, out string why);
            if (shape == PoleShape.None) return why;
            var b = c.bounds;
            // An upright's foot is often sunk into the terrain: look for the ground from a metre above its foot.
            float from = shape == PoleShape.Upright ? Mathf.Min(b.min.y + 1f, b.max.y) : b.min.y;
            return PoleRules.Accept(shape, b.min.y, b.max.y, Ground(c, hit.point, from), hit.point.y);
        }

        /// <summary>A capsule up to <see cref="Thin"/> thick; a box thin in two directions and long in the third, or (thin in one) the top
        /// edge of a panel; anything else by its world bounds. Upright or lying by the long direction.</summary>
        private static PoleShape Shape(Collider c, RaycastHit hit, out string why)
        {
            why = "not a pole or railing";
            var bounds = c.bounds.size;
            bool upright = bounds.y >= Mathf.Max(bounds.x, bounds.z);
            if (c is CapsuleCollider cap)
            {
                var s = cap.transform.lossyScale;
                float r = cap.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
                if (r * 2f > Thin) { why = "too thick for a chain (a pole or railing is up to " + Cm(Thin) + " cm)"; return PoleShape.None; }
                return upright ? PoleShape.Upright : PoleShape.Bar;
            }
            if (c is BoxCollider box)
            {
                var s = box.transform.lossyScale;
                var size = new Vector3(Mathf.Abs(box.size.x * s.x), Mathf.Abs(box.size.y * s.y), Mathf.Abs(box.size.z * s.z));
                float[] d = { size.x, size.y, size.z };
                Array.Sort(d);
                if (d[0] <= Thin && d[1] <= Thin && d[2] >= Long) return upright ? PoleShape.Upright : PoleShape.Bar;
                if (d[0] <= Thin && d[2] >= Long)
                {
                    // A thin panel: only its top edge (a railing's handrail).
                    float top = c.bounds.max.y;
                    if (top - hit.point.y <= PanelTop && Vector3.Dot(hit.normal, Vector3.up) < 0.9f || top - hit.point.y <= 0.03f) return PoleShape.PanelTop;
                    why = "aim at the top of the railing";
                    return PoleShape.None;
                }
                return PoleShape.None;
            }
            if (bounds.x <= Thin * 1.5f && bounds.z <= Thin * 1.5f && bounds.y >= Long) return PoleShape.Upright;
            if (bounds.y <= Thin && Mathf.Min(bounds.x, bounds.z) <= Thin * 1.5f && Mathf.Max(bounds.x, bounds.z) >= Long) return PoleShape.Bar;
            return PoleShape.None;
        }

        /// <summary>The height of the highest solid thing below <paramref name="bottom"/> at the aimed point (not the collider itself);
        /// null when there is none within <see cref="PoleRules.Probe"/>.</summary>
        private static float? Ground(Collider c, Vector3 at, float bottom)
        {
            var from = new Vector3(at.x, bottom + 0.02f, at.z);
            float? best = null;
            foreach (var h in Physics.RaycastAll(from, Vector3.down, PoleRules.Probe, Mask, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || h.collider.Pointer == c.Pointer) continue;
                if (best == null || h.point.y > best.Value) best = h.point.y;
            }
            return best;
        }

        /// <summary>Whether something is drawn there: a renderer or LOD group on the collider's object, a parent (3 up) or a child.</summary>
        private static bool Visible(Collider c)
        {
            Transform t = c.transform;
            for (int i = 0; i < 4 && t != null; i++, t = t.parent)
            {
                var r = t.GetComponent<Renderer>();
                if (r != null && r.enabled) return true;
                if (t.GetComponent<LODGroup>() != null) return true;
            }
            var child = c.GetComponentInChildren<Renderer>();
            return child != null && child.enabled;
        }

        private static string Cm(float m) => (m * 100f).ToString("0");
    }
}
