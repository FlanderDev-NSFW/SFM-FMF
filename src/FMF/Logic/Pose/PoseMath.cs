using System;
using System.Collections.Generic;
using System.Numerics;

namespace FMF.Logic.Pose
{
    /// <summary>
    /// Vector and rotation helpers for FMF Pose (System.Numerics in Unity's axes and conventions: <c>b * a</c> turns by a, then
    /// by b; <see cref="Vector3.Transform(Vector3, Quaternion)"/> turns a vector).
    /// </summary>
    internal static class PoseMath
    {
        public const float ToDeg = 180f / MathF.PI, ToRad = MathF.PI / 180f;

        public static Vector3 Unit(Vector3 v, Vector3 fallback)
        {
            float l = v.Length();
            return l > 1e-7f && float.IsFinite(l) ? v / l : fallback;
        }

        public static Vector3 Unit(Vector3 v) => Unit(v, Vector3.UnitY);

        /// <summary>The smallest circle around <paramref name="pts"/> (Welzl's incremental method, in the given order:
        /// deterministic). Radius 0 for none.</summary>
        public static (Vector2 Centre, float Radius) Enclose(IReadOnlyList<Vector2> pts)
        {
            if (pts.Count == 0) return (Vector2.Zero, 0f);
            Vector2 c = pts[0];
            float r = 0f;
            bool Out(Vector2 p) => Vector2.Distance(p, c) > r * (1f + 1e-6f) + 1e-7f;
            for (int i = 1; i < pts.Count; i++)
            {
                if (!Out(pts[i])) continue;
                c = pts[i];
                r = 0f;
                for (int j = 0; j < i; j++)
                {
                    if (!Out(pts[j])) continue;
                    c = (pts[i] + pts[j]) / 2f;
                    r = Vector2.Distance(pts[i], pts[j]) / 2f;
                    for (int k = 0; k < j; k++)
                    {
                        if (!Out(pts[k])) continue;
                        (c, r) = Circumcircle(pts[i], pts[j], pts[k]);
                    }
                }
            }
            return (c, r);
        }

        private static (Vector2, float) Circumcircle(Vector2 a, Vector2 b, Vector2 c)
        {
            float d = 2f * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
            if (Math.Abs(d) < 1e-12f)
            {
                // in a line: the circle over the two farthest apart
                var (p, q) = Vector2.Distance(a, b) >= Vector2.Distance(a, c) ? (a, Vector2.Distance(a, b) >= Vector2.Distance(b, c) ? b : c) : (a, c);
                if (Vector2.Distance(b, c) > Vector2.Distance(p, q)) (p, q) = (b, c);
                return ((p + q) / 2f, Vector2.Distance(p, q) / 2f);
            }
            float a2 = a.LengthSquared(), b2 = b.LengthSquared(), c2 = c.LengthSquared();
            var o = new Vector2((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d, (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
            return (o, Math.Max(Vector2.Distance(o, a), Math.Max(Vector2.Distance(o, b), Vector2.Distance(o, c))));
        }

        /// <summary>Eased progress for a blend: 0 at <paramref name="t"/> &lt;= 0, 1 at &gt;= 1, slow at both ends with no
        /// jump in speed or acceleration (6t^5 - 15t^4 + 10t^3).</summary>
        public static float Ease(float t)
        {
            if (!(t > 0f)) return 0f;
            if (t >= 1f) return 1f;
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        public static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        public static bool Finite(Quaternion q) => float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W);

        /// <summary>A unit vector square to <paramref name="v"/> (unit).</summary>
        public static Vector3 AnyPerpendicular(Vector3 v)
        {
            Vector3 t = MathF.Abs(v.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
            return Vector3.Normalize(Vector3.Cross(v, t));
        }

        /// <summary>The part of <paramref name="v"/> square to the unit <paramref name="axis"/>.</summary>
        public static Vector3 Across(Vector3 v, Vector3 axis) => v - axis * Vector3.Dot(v, axis);

        /// <summary>The angle between two directions (degrees).</summary>
        public static float AngleDeg(Vector3 a, Vector3 b)
        {
            float l = a.Length() * b.Length();
            return l < 1e-12f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / l, -1f, 1f)) * ToDeg;
        }

        /// <summary>The angle (radians, -pi..pi) that turns <paramref name="a"/> onto <paramref name="b"/> about the unit
        /// <paramref name="axis"/>, both seen square to it.</summary>
        public static float SignedAngle(Vector3 a, Vector3 b, Vector3 axis)
        {
            Vector3 pa = Across(a, axis), pb = Across(b, axis);
            if (pa.LengthSquared() < 1e-14f || pb.LengthSquared() < 1e-14f) return 0f;
            return MathF.Atan2(Vector3.Dot(Vector3.Cross(pa, pb), axis), Vector3.Dot(pa, pb));
        }

        /// <summary>The shortest turn that takes direction <paramref name="from"/> onto <paramref name="to"/>.</summary>
        public static Quaternion FromTo(Vector3 from, Vector3 to)
        {
            from = Unit(from);
            to = Unit(to);
            float dot = Vector3.Dot(from, to);
            if (dot > 0.9999999f) return Quaternion.Identity;
            if (dot < -0.9999999f) return Quaternion.CreateFromAxisAngle(AnyPerpendicular(from), MathF.PI);
            Vector3 c = Vector3.Cross(from, to);
            return Quaternion.Normalize(new Quaternion(c, 1f + dot));
        }

        /// <summary>
        /// The turn that takes the frame (<paramref name="a1"/>, <paramref name="b1"/>) onto (<paramref name="a2"/>,
        /// <paramref name="b2"/>): <paramref name="a1"/> exactly onto <paramref name="a2"/>, then about it so that
        /// <paramref name="b1"/> lies on <paramref name="b2"/>'s side (their parts square to <paramref name="a2"/> aligned). A b
        /// along a (no side) leaves the shortest turn.
        /// </summary>
        public static Quaternion FrameToFrame(Vector3 a1, Vector3 b1, Vector3 a2, Vector3 b2)
        {
            a2 = Unit(a2);
            Quaternion swing = FromTo(a1, a2);
            float twist = SignedAngle(Vector3.Transform(b1, swing), b2, a2);
            return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(a2, twist) * swing);
        }

        /// <summary>The twist of <paramref name="q"/> about the unit <paramref name="axis"/> (radians, -pi..pi): q = swing * twist
        /// with the swing square to the axis.</summary>
        public static float Twist(Quaternion q, Vector3 axis)
        {
            float p = q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z;
            if (p * p + q.W * q.W < 1e-12f) return 0f; // turned half round square to the axis: no twist part
            float a = 2f * MathF.Atan2(p, q.W);
            if (a > MathF.PI) a -= 2f * MathF.PI;
            else if (a < -MathF.PI) a += 2f * MathF.PI;
            return a;
        }

        /// <summary>The angle a rotation turns by (radians, 0..pi).</summary>
        public static float Angle(Quaternion q) => 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W) / Math.Max(q.Length(), 1e-9f), 0f, 1f));

        /// <summary><paramref name="q"/>, but turning at most <paramref name="maxRad"/> (same axis).</summary>
        public static Quaternion Limit(Quaternion q, float maxRad)
        {
            if (q.W < 0f) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
            float angle = Angle(q);
            if (angle <= maxRad || angle < 1e-6f) return q;
            if (maxRad <= 0f) return Quaternion.Identity;
            Vector3 axis = Unit(new Vector3(q.X, q.Y, q.Z));
            return Quaternion.CreateFromAxisAngle(axis, maxRad);
        }

        /// <summary>The point on segment a-b nearest to p, as a fraction of a-b (0..1).</summary>
        public static float Nearest(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float l2 = ab.LengthSquared();
            return l2 < 1e-12f ? 0f : Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0f, 1f);
        }
    }
}
