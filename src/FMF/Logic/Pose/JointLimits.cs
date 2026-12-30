using System;
using System.Numerics;
using System.Text;

namespace FMF.Logic.Pose
{
    /// <summary>Her body's axes at a joint (world, unit), built from joint positions: they need no rig conventions.</summary>
    internal readonly struct BodyFrame
    {
        public readonly Vector3 Up, Right, Forward;

        /// <summary><paramref name="up"/> exactly; right made square to it; forward = right x up (Unity's axes).</summary>
        public BodyFrame(Vector3 up, Vector3 right)
        {
            Up = PoseMath.Unit(up);
            Right = PoseMath.Unit(PoseMath.Across(right, Up), PoseMath.AnyPerpendicular(Up));
            Forward = Vector3.Cross(Right, Up);
        }

        /// <summary>For the shoulders: chest to neck, and the line between the shoulder joints (left to right).</summary>
        public static BodyFrame Thorax(Vector3 chest, Vector3 neck, Vector3 shoulderL, Vector3 shoulderR) => new BodyFrame(neck - chest, shoulderR - shoulderL);

        /// <summary>For the hips: hips to spine, and the line between the hip joints (left to right).</summary>
        public static BodyFrame Pelvis(Vector3 hips, Vector3 spine, Vector3 hipL, Vector3 hipR) => new BodyFrame(spine - hips, hipR - hipL);
    }

    internal enum LimbKind : byte { ArmL = 0, ArmR = 1, LegL = 2, LegR = 3 }

    /// <summary>
    /// Joint angles of a limb in her body's axes, and the ranges a body allows. FMF's own joint maths: Unity's muscle API closes
    /// this game (<c>GetHumanPose</c>, <c>humanDescription</c>), so the angles are measured from the joints themselves.
    /// <list type="bullet">
    /// <item>Elbow and knee: the bend (0 = straight).</item>
    /// <item>Shoulder and hip twist: how far the limb's plane is turned about the upper bone from its natural plane (forearm
    /// bending forward and up, shin bending back), + = inwards, the same on both sides.</item>
    /// <item>Hip flexion (thigh forward from straight down) and abduction (out to the side), ankle (the shin's line to the foot's,
    /// 0 = toes pointed straight along the shin).</item>
    /// </list>
    /// The ranges are anatomical ones, a little wider than Unity's humanoid defaults so the game's own animations stay inside.
    /// </summary>
    internal static class JointLimits
    {
        public struct Range
        {
            public string Name;
            public float Min, Max;
            public Range(string name, float min, float max) { Name = name; Min = min; Max = max; }
        }

        public static readonly Range Elbow = new Range("elbow", -2f, 150f), ShoulderTwist = new Range("shoulder twist", -100f, 100f);
        public static readonly Range Knee = new Range("knee", -2f, 155f), HipTwist = new Range("hip twist", -60f, 60f);
        public static readonly Range HipFlex = new Range("hip flexion", -35f, 130f), HipAbduct = new Range("hip abduction", -35f, 75f);
        /// <summary>The shin's line to the foot's line (ankle to toes): about 65 standing flat, smaller with the toes pointed,
        /// larger with them pulled up (a deep squat reaches about 100).</summary>
        public static readonly Range Ankle = new Range("ankle", 10f, 105f);

        /// <summary>A limb's angles (degrees); NaN where it cannot be said (a straight limb has no plane to twist).</summary>
        public struct Angles
        {
            public float Bend, Twist, Flex, Abduct, Ankle;
        }

        public static bool IsLeft(LimbKind k) => k == LimbKind.ArmL || k == LimbKind.LegL;
        public static bool IsLeg(LimbKind k) => k >= LimbKind.LegL;

        /// <summary>The angles of a limb with these joints; <paramref name="endAxis"/> = the foot's length axis (world), zero to skip
        /// the ankle.</summary>
        public static Angles Measure(LimbKind kind, BodyFrame f, Vector3 root, Vector3 mid, Vector3 end, Vector3 endAxis)
        {
            Vector3 u = PoseMath.Unit(mid - root), lo = PoseMath.Unit(end - mid, u);
            var a = new Angles { Bend = PoseMath.AngleDeg(u, lo), Twist = float.NaN, Flex = float.NaN, Abduct = float.NaN, Ankle = float.NaN };
            bool left = IsLeft(kind);
            Vector3 cross = Vector3.Cross(u, lo);
            Vector3 natural;
            if (IsLeg(kind))
            {
                a.Flex = MathF.Atan2(Vector3.Dot(u, f.Forward), -Vector3.Dot(u, f.Up)) * PoseMath.ToDeg;
                a.Abduct = MathF.Asin(Math.Clamp(Vector3.Dot(u, left ? -f.Right : f.Right), -1f, 1f)) * PoseMath.ToDeg;
                // the knee's natural hinge: her right axis seen square to the thigh (the shin bends back)
                natural = PoseMath.Unit(PoseMath.Across(f.Right, u), PoseMath.Unit(Vector3.Cross(u, f.Forward)));
                if (endAxis.LengthSquared() > 1e-8f) a.Ankle = PoseMath.AngleDeg(lo, endAxis);
            }
            else
            {
                // the elbow's natural hinge: the forearm bending forward and a little up
                Vector3 fwd = PoseMath.Unit(f.Forward + 0.5f * f.Up);
                Vector3 c = Vector3.Cross(u, fwd);
                natural = c.Length() > 0.2f ? Vector3.Normalize(c) : PoseMath.Unit(PoseMath.Across(-f.Right, u), PoseMath.AnyPerpendicular(u));
            }
            if (cross.Length() > LimbSolver.StraightSin)
            {
                float t = PoseMath.SignedAngle(natural, cross, u) * PoseMath.ToDeg;
                a.Twist = left ? -t : t;
            }
            return a;
        }

        /// <summary>Degrees past the ranges in total (0 = inside every range).</summary>
        public static float Violation(LimbKind kind, Angles a)
        {
            float v = Past(IsLeg(kind) ? Knee : Elbow, a.Bend) + Past(IsLeg(kind) ? HipTwist : ShoulderTwist, a.Twist);
            if (IsLeg(kind)) v += Past(HipFlex, a.Flex) + Past(HipAbduct, a.Abduct) + Past(Ankle, a.Ankle);
            return v;
        }

        /// <summary>The joints past their range, e.g. <c>"knee L 158 (max 155)"</c>; appended to <paramref name="into"/>.</summary>
        public static int Describe(LimbKind kind, Angles a, StringBuilder into)
        {
            string side = IsLeft(kind) ? " L " : " R ";
            int n = 0;
            void One(Range r, float v)
            {
                if (Past(r, v) <= 0f) return;
                if (into.Length > 0) into.Append(", ");
                into.Append(r.Name).Append(side).Append(v.ToString("0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(v > r.Max ? " (max " + r.Max.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + ")" : " (min " + r.Min.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + ")");
                n++;
            }
            One(IsLeg(kind) ? Knee : Elbow, a.Bend);
            One(IsLeg(kind) ? HipTwist : ShoulderTwist, a.Twist);
            if (IsLeg(kind)) { One(HipFlex, a.Flex); One(HipAbduct, a.Abduct); One(Ankle, a.Ankle); }
            return n;
        }

        public static float Past(Range r, float v) => float.IsNaN(v) ? 0f : v > r.Max ? v - r.Max : v < r.Min ? r.Min - v : 0f;

        /// <summary>A short line of the angles (degrees), for diagnostics.</summary>
        public static string Text(LimbKind kind, Angles a)
        {
            string F(float v) => float.IsNaN(v) ? "-" : v.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
            return IsLeg(kind)
                ? "knee " + F(a.Bend) + " hip flex " + F(a.Flex) + " abd " + F(a.Abduct) + " twist " + F(a.Twist) + " ankle " + F(a.Ankle)
                : "elbow " + F(a.Bend) + " shoulder twist " + F(a.Twist);
        }
    }
}
