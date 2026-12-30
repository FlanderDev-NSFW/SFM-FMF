using System;
using System.Numerics;

namespace FMF.Logic.Pose
{
    /// <summary>A limb as it is now (world, Unity axes): its three joints and the three bones' rotations.</summary>
    internal struct Limb3
    {
        /// <summary>Shoulder or hip, elbow or knee, wrist or ankle.</summary>
        public Vector3 Root, Mid, End;
        /// <summary>World rotations of the upper, lower and end bones (upper arm, forearm, hand).</summary>
        public Quaternion RootRot, MidRot, EndRot;
        /// <summary>The middle joint's bend axis in the upper bone's local frame (the upper bone's direction turned about it by a
        /// positive angle gives the lower one's). Used where the limb is too straight to show its plane. Zero: none known.</summary>
        public Vector3 HingeLocal;
        /// <summary>The end bone's length axis in its local frame (hand: towards the fingers; foot: towards the toes).</summary>
        public Vector3 EndAxisLocal;

        public float Upper => Vector3.Distance(Root, Mid);
        public float Lower => Vector3.Distance(Mid, End);

        /// <summary>The plane of the limb as it is (world, unit): its bend normal, or the hinge where it is straight.</summary>
        public Vector3 BendNormal()
        {
            Vector3 u = Mid - Root, l = End - Mid;
            Vector3 n = Vector3.Cross(u, l);
            float s = n.Length() / Math.Max(u.Length() * l.Length(), 1e-9f); // sin of the bend
            Vector3 hinge = HingeLocal.LengthSquared() > 0.5f ? Vector3.Transform(HingeLocal, RootRot) : Vector3.Zero;
            if (hinge != Vector3.Zero) hinge = PoseMath.Unit(PoseMath.Across(hinge, PoseMath.Unit(u)), Vector3.Zero);
            if (s > LimbSolver.StraightSin || hinge == Vector3.Zero)
                return s > 1e-6f ? n / n.Length() : PoseMath.AnyPerpendicular(PoseMath.Unit(u));
            if (s < 1e-6f) return hinge;
            // nearly straight: from the hinge towards the plane as the bend grows (no jump where the plane appears)
            Vector3 plane = n / n.Length();
            if (Vector3.Dot(plane, hinge) < 0f) plane = -plane;
            return PoseMath.Unit(Vector3.Lerp(hinge, plane, s / LimbSolver.StraightSin), hinge);
        }
    }

    internal enum GoalKind : byte { None = 0, Point = 1, Ring = 2 }

    internal enum EndKind : byte { Keep = 0, World = 1, Straight = 2 }

    /// <summary>What one limb is asked to do (world).</summary>
    internal struct LimbAim
    {
        public GoalKind Kind;
        /// <summary>Point: where the point <see cref="Along"/> of the lower segment goes.</summary>
        public Vector3 Target;
        /// <summary>Ring: the lower segment passes through it. Centre and axis (towards the hand or foot) as given, the point it
        /// swivels about and how far (radians; 0 = fixed). It turns to follow the limb.</summary>
        public Vector3 RingCentre, RingAxis, RingPivot;
        public float RingSwivel;
        /// <summary>Where the goal holds on the lower segment (0 its start joint .. 1 its end). A ring may sit anywhere from
        /// <see cref="AlongMin"/> to <see cref="AlongMax"/> and prefers <see cref="Along"/>.</summary>
        public float AlongMin, AlongMax, Along;
        /// <summary>Ring: how much one segment length of travel away from <see cref="Along"/> is worth against uprightness
        /// (the cosine to the ring's axis). The Yoke's 0.3.</summary>
        public float AlongWeight;
        /// <summary>The direction the middle joint should point (world); zero: as now (the animation's).</summary>
        public Vector3 Bend;
        /// <summary>Point goals: how far (radians) the middle joint may turn from <see cref="Bend"/> to keep the joints in range;
        /// negative = the default (90 degrees).</summary>
        public float BendFreedom;
        public EndKind End;
    }

    /// <summary>A solved limb.</summary>
    internal struct LimbSolution
    {
        public bool Changed;
        /// <summary>The new middle and end joints (world).</summary>
        public Vector3 Mid, End;
        public Quaternion RootRot, MidRot, EndRot;
        /// <summary>Metres the goal is missed by (0 = reached).</summary>
        public float Miss;
        public float Along;
        /// <summary>Ring: its turn about the pivot (world), the turned centre, the lower segment's angle to the turned axis
        /// (degrees; 0 unless the ring is at its swivel limit) and to the axis as given.</summary>
        public Quaternion RingTurn;
        public Vector3 RingCentre;
        public float RingTiltDeg, AxisDeg;
        /// <summary>The middle joint's bend (degrees; 0 = straight).</summary>
        public float BendDeg;
        /// <summary>The end bone's twist about the lower segment changed by this much (radians), for the twist bones.</summary>
        public float EndTwist;

        public static LimbSolution Unchanged(Limb3 l) => new LimbSolution
        {
            Mid = l.Mid, End = l.End, RootRot = l.RootRot, MidRot = l.MidRot, EndRot = l.EndRot, RingTurn = Quaternion.Identity,
            BendDeg = PoseMath.AngleDeg(l.Mid - l.Root, l.End - l.Mid), Along = 1f,
        };
    }

    /// <summary>Two limbs' points held a distance apart (a spreader bar between the ankles).</summary>
    internal struct SpreadAim
    {
        /// <summary>The points sit this far from each lower segment's end towards its start (metres; a cuff above the ankle).</summary>
        public float FromEnd;
        /// <summary>Metres between the two points.</summary>
        public float Distance;
        /// <summary>The A to B direction it keeps to (world), and how far the line may turn from it (radians): a stride stays a
        /// stride, crossed or closed legs open.</summary>
        public Vector3 Across;
        public float MaxAngle;
    }

    /// <summary>
    /// FMF Pose's limb solver (pure maths): analytic two-bone limbs with point and ring goals, the two-limb spread, and the bone
    /// rotations for the solved joints. The bones keep the animation's twist about the limb's plane, so a pose keeps its style
    /// (where the palm faces) while the solver places the joints.
    /// </summary>
    internal static class LimbSolver
    {
        /// <summary>Never pull a limb completely straight (the SpreaderBar's 0.985).</summary>
        public const float ReachUse = 0.985f;
        /// <summary>Below this bend (sine, about 4 degrees) a limb's plane is taken from its hinge.</summary>
        public const float StraightSin = 0.07f;
        /// <summary>Middle joints bend at most this far (degrees): elbows and knees.</summary>
        public const float MaxBendDeg = 150f;
        /// <summary>Ring goals: cuff positions tried along the lower segment.</summary>
        public const int RingSteps = 24;

        // ------------------------------------------------------------------ point goals

        /// <summary>
        /// The middle joint's side for a limb from its root towards <paramref name="u"/> (unit): the hint, else the side it
        /// bends to now carried over with the limb's line (root -> end turned onto <paramref name="u"/>, as a swing of the whole
        /// limb would). Not the joint's position seen from the new line: a nearly straight leg would then bend its knee inwards
        /// as the foot moves out.
        /// </summary>
        public static Vector3 BendSide(Limb3 limb, Vector3 hint, Vector3 u)
        {
            if (hint.LengthSquared() > 1e-10f)
            {
                Vector3 h = PoseMath.Across(hint, u);
                if (h.LengthSquared() > 1e-8f) return Vector3.Normalize(h);
            }
            Vector3 lineOld = PoseMath.Unit(limb.End - limb.Root, u);
            Quaternion swing = PoseMath.FromTo(lineOld, u);
            Vector3 now = PoseMath.Across(limb.Mid - limb.Root, lineOld);
            Vector3 side = now.LengthSquared() > 1e-6f * Math.Max(limb.Upper * limb.Upper, 1e-6f)
                ? Vector3.Transform(Vector3.Normalize(now), swing)
                : Vector3.Cross(u, Vector3.Transform(limb.BendNormal(), swing));
            return PoseMath.Unit(PoseMath.Across(side, u), PoseMath.AnyPerpendicular(u));
        }

        /// <summary>The least distance root - point for a limb whose point is <paramref name="l2"/> down the lower segment, with the
        /// middle joint bent <see cref="MaxBendDeg"/> at most.</summary>
        public static float MinReach(float l1, float l2)
        {
            float c = MathF.Cos(MaxBendDeg * PoseMath.ToRad);
            return MathF.Sqrt(Math.Max(0f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * c));
        }

        /// <summary>
        /// The point <paramref name="along"/> of the lower segment onto <paramref name="target"/> (or as near as the limb reaches:
        /// <see cref="LimbSolution.Miss"/>), the middle joint on <paramref name="side"/> (unit, square to root -> target).
        /// Joints only; see <see cref="Rotations"/>.
        /// </summary>
        public static LimbSolution PointJoints(Limb3 limb, Vector3 target, float along, Vector3 side)
        {
            float l1 = limb.Upper, lower = limb.Lower;
            along = Math.Clamp(along, 0.05f, 1f);
            float l2 = along * lower;
            var s = LimbSolution.Unchanged(limb);
            if (l1 < 1e-4f || l2 < 1e-4f) { s.Miss = Vector3.Distance(limb.Mid + PoseMath.Unit(limb.End - limb.Mid) * l2, target); return s; }
            Vector3 d = target - limb.Root;
            float dist = d.Length();
            Vector3 u = dist > 1e-6f ? d / dist : PoseMath.Unit(limb.End - limb.Root);
            float dc = Math.Clamp(dist, Math.Max(Math.Abs(l1 - l2) + 1e-4f, MinReach(l1, l2)), (l1 + l2) * ReachUse);
            float cos = Math.Clamp((l1 * l1 + dc * dc - l2 * l2) / (2f * l1 * dc), -1f, 1f);
            float sin = MathF.Sqrt(Math.Max(0f, 1f - cos * cos));
            Vector3 mid = limb.Root + l1 * (cos * u + sin * side);
            Vector3 p = limb.Root + dc * u;
            Vector3 dir = PoseMath.Unit(p - mid);
            s.Changed = true;
            s.Mid = mid;
            s.End = mid + dir * lower;
            s.Miss = Vector3.Distance(p, target);
            s.Along = along;
            s.BendDeg = PoseMath.AngleDeg(mid - limb.Root, dir);
            return s;
        }

        // ------------------------------------------------------------------ ring goals

        /// <summary>
        /// The lower segment through a ring at <paramref name="centre"/> as near to <paramref name="axis"/> as the limb allows
        /// (the Yoke's cone solve): with the ring at a = along of the lower segment (length F) the middle joint is
        /// M = centre - d a F, and |M - root| = upper gives d . P = k = (|P|^2 + (aF)^2 - upper^2) / (2 aF) with P = centre - root:
        /// the directions d form a cone around P, and the one nearest the axis is taken. Ring places from alongMin to alongMax
        /// are tried; reached solutions win, then the most upright, then the one nearest the preferred place.
        /// </summary>
        public static LimbSolution RingJoints(Limb3 limb, Vector3 centre, Vector3 axis, float alongMin, float alongMax, float along, float alongWeight)
        {
            float l1 = limb.Upper, lower = limb.Lower;
            axis = PoseMath.Unit(axis);
            Vector3 p = centre - limb.Root;
            float pl = p.Length();
            Vector3 ph = pl > 1e-6f ? p / pl : axis;
            Vector3 perp = PoseMath.Unit(PoseMath.Across(axis, ph), PoseMath.AnyPerpendicular(ph));
            alongMin = Math.Clamp(alongMin, 0.02f, 1f);
            alongMax = Math.Clamp(Math.Max(alongMax, alongMin), alongMin, 1f);
            var best = LimbSolution.Unchanged(limb);
            best.Miss = float.MaxValue;
            float bestScore = float.MinValue;
            int steps = alongMax - alongMin < 1e-5f ? 0 : RingSteps;
            for (int i = 0; i <= steps; i++)
            {
                float a = steps == 0 ? alongMin : alongMin + (alongMax - alongMin) * i / steps;
                float l = a * lower;
                if (l < 1e-4f) continue;
                float k = (pl * pl + l * l - l1 * l1) / (2f * l);
                float c = Math.Clamp(pl > 1e-6f ? k / pl : 0f, -1f, 1f);
                float sn = MathF.Sqrt(Math.Max(0f, 1f - c * c));
                Vector3 d = Vector3.Normalize(ph * c + perp * sn);
                Vector3 mid = centre - d * l;
                float miss = Math.Abs(Vector3.Distance(mid, limb.Root) - l1);
                float upright = Vector3.Dot(d, axis);
                float score = (miss > 1e-3f ? -10f - miss * 100f : 0f) + upright - alongWeight * Math.Abs(a - along);
                if (score <= bestScore) continue;
                bestScore = score;
                best.Changed = true;
                best.Mid = mid;
                best.End = mid + d * lower;
                best.Along = a;
                best.Miss = miss;
                best.AxisDeg = PoseMath.AngleDeg(d, axis);
                best.BendDeg = PoseMath.AngleDeg(mid - limb.Root, d);
            }
            if (!best.Changed) best.Miss = Math.Max(0f, pl - l1 - lower);
            return best;
        }

        /// <summary>
        /// <see cref="RingJoints"/> with a ring that swivels on <paramref name="pivot"/> to follow the limb, up to
        /// <paramref name="maxSwivel"/> (radians): its centre moves with the turn, which depends on the limb, so the two are solved
        /// in turns (the Yoke's six rounds; the centre moves a few cm at most and settles to well under a millimetre).
        /// </summary>
        public static LimbSolution SwivelRingJoints(Limb3 limb, LimbAim aim)
        {
            Vector3 axis0 = PoseMath.Unit(aim.RingAxis);
            Quaternion turn = Quaternion.Identity;
            LimbSolution s = default;
            for (int round = 0; round < 6; round++)
            {
                Vector3 centre = aim.RingPivot + Vector3.Transform(aim.RingCentre - aim.RingPivot, turn);
                s = RingJoints(limb, centre, axis0, aim.AlongMin, aim.AlongMax, aim.Along, aim.AlongWeight);
                s.RingCentre = centre;
                s.RingTurn = turn;
                if (aim.RingSwivel <= 0f || !s.Changed) break;
                Quaternion next = PoseMath.Limit(PoseMath.FromTo(axis0, s.End - s.Mid), aim.RingSwivel);
                Vector3 nextCentre = aim.RingPivot + Vector3.Transform(aim.RingCentre - aim.RingPivot, next);
                turn = next;
                if (Vector3.Distance(nextCentre, centre) < 1e-5f) break;
            }
            s.RingTurn = turn;
            s.RingTiltDeg = PoseMath.AngleDeg(s.End - s.Mid, Vector3.Transform(axis0, turn));
            return s;
        }

        // ------------------------------------------------------------------ bones from joints

        /// <summary>
        /// The bones' world rotations for a limb moved to <paramref name="s"/>'s joints: each of the upper and lower bones turns
        /// from its old direction to its new one and about it with the limb's plane (old bend normal onto the new one), so its
        /// twist about the plane stays as animated. The end bone: <see cref="EndKind.Keep"/> moves with the lower bone,
        /// <see cref="EndKind.World"/> keeps its world rotation (feet on the floor), <see cref="EndKind.Straight"/> lies along the
        /// lower segment.
        /// </summary>
        public static void Rotations(Limb3 limb, ref LimbSolution s, EndKind end)
        {
            if (!s.Changed) return;
            Vector3 upOld = PoseMath.Unit(limb.Mid - limb.Root), loOld = PoseMath.Unit(limb.End - limb.Mid);
            Vector3 upNew = PoseMath.Unit(s.Mid - limb.Root, upOld), loNew = PoseMath.Unit(s.End - s.Mid, loOld);
            Vector3 nOld = limb.BendNormal();
            Vector3 carried = Vector3.Transform(nOld, PoseMath.FromTo(upOld, upNew));
            Vector3 cross = Vector3.Cross(upNew, loNew);
            float sin = cross.Length();
            Vector3 nNew;
            if (sin < 1e-6f) nNew = carried;
            else
            {
                Vector3 plane = cross / sin;
                if (sin < StraightSin)
                {
                    if (Vector3.Dot(plane, carried) < 0f) plane = -plane; // nearly straight: either side is the same pose
                    nNew = PoseMath.Unit(Vector3.Lerp(carried, plane, sin / StraightSin), carried);
                }
                else nNew = plane;
            }
            Quaternion rUp = PoseMath.FrameToFrame(upOld, nOld, upNew, nNew);
            Quaternion rLo = PoseMath.FrameToFrame(loOld, nOld, loNew, nNew);
            s.RootRot = Quaternion.Normalize(rUp * limb.RootRot);
            s.MidRot = Quaternion.Normalize(rLo * limb.MidRot);
            Quaternion carriedEnd = Quaternion.Normalize(rLo * limb.EndRot);
            switch (end)
            {
                case EndKind.World: s.EndRot = limb.EndRot; break;
                case EndKind.Straight:
                {
                    Vector3 axis = limb.EndAxisLocal.LengthSquared() > 0.5f ? limb.EndAxisLocal : Vector3.UnitY;
                    s.EndRot = Quaternion.Normalize(PoseMath.FromTo(Vector3.Transform(axis, carriedEnd), loNew) * carriedEnd);
                    break;
                }
                default: s.EndRot = carriedEnd; break;
            }
            // how much the end's twist about the lower segment changed against moving with it (twist bones share it)
            Vector3 lowerAxisLocal = Vector3.Transform(loNew, Quaternion.Inverse(s.MidRot));
            Quaternion relNew = Quaternion.Inverse(s.MidRot) * s.EndRot, relKept = Quaternion.Inverse(s.MidRot) * carriedEnd;
            s.EndTwist = PoseMath.Twist(relNew, lowerAxisLocal) - PoseMath.Twist(relKept, lowerAxisLocal);
        }

        /// <summary>A twist bone's turn (in its parent's frame, pre-multiplied onto its local rotation): <paramref name="share"/>
        /// of <paramref name="twist"/> about <paramref name="axisInParent"/>.</summary>
        public static Quaternion TwistShare(float twist, float share, Vector3 axisInParent) =>
            Math.Abs(twist * share) < 1e-5f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(PoseMath.Unit(axisInParent), twist * share);

        /// <summary>A whole limb for one goal: joints, then rotations.</summary>
        public static LimbSolution Solve(Limb3 limb, LimbAim aim)
        {
            LimbSolution s;
            switch (aim.Kind)
            {
                case GoalKind.Point:
                {
                    Vector3 u = PoseMath.Unit(aim.Target - limb.Root, PoseMath.Unit(limb.End - limb.Root));
                    s = PointJoints(limb, aim.Target, aim.Along <= 0f ? 1f : aim.Along, BendSide(limb, aim.Bend, u));
                    break;
                }
                case GoalKind.Ring: s = SwivelRingJoints(limb, aim); break;
                default: return LimbSolution.Unchanged(limb);
            }
            if (!AllFinite(s)) return LimbSolution.Unchanged(limb);
            Rotations(limb, ref s, aim.End);
            if (!PoseMath.Finite(s.RootRot) || !PoseMath.Finite(s.MidRot) || !PoseMath.Finite(s.EndRot)) return LimbSolution.Unchanged(limb);
            return s;
        }

        private static bool AllFinite(LimbSolution s) => PoseMath.Finite(s.Mid) && PoseMath.Finite(s.End) && float.IsFinite(s.Miss);

        /// <summary>The joint angles of a solved limb (its root as in <paramref name="limb"/>).</summary>
        public static JointLimits.Angles AnglesOf(Limb3 limb, LimbSolution s, LimbKind kind, BodyFrame frame)
        {
            Vector3 endAxis = JointLimits.IsLeg(kind) && limb.EndAxisLocal.LengthSquared() > 0.5f ? Vector3.Transform(limb.EndAxisLocal, s.EndRot) : Vector3.Zero;
            return JointLimits.Measure(kind, frame, limb.Root, s.Mid, s.End, endAxis);
        }

        /// <summary>
        /// <see cref="Solve"/>, kept inside the joints' ranges where the goal leaves a choice: a point goal may turn its middle
        /// joint about the root - target line, up to 90 degrees from the side it prefers, until no joint is past its range (or the
        /// least is). A ring goal fixes the whole limb: its angles are only reported.
        /// </summary>
        public static LimbSolution SolveInRange(Limb3 limb, LimbAim aim, LimbKind kind, BodyFrame frame, out JointLimits.Angles angles)
        {
            var s = Solve(limb, aim);
            angles = AnglesOf(limb, s, kind, frame);
            if (aim.Kind != GoalKind.Point || !s.Changed) return s;
            float best = JointLimits.Violation(kind, angles);
            if (best <= 0f) return s;
            Vector3 u = PoseMath.Unit(aim.Target - limb.Root, PoseMath.Unit(limb.End - limb.Root));
            Vector3 side0 = BendSide(limb, aim.Bend, u);
            int steps = aim.BendFreedom < 0f ? 6 : Math.Min(6, (int)(aim.BendFreedom / (15f * PoseMath.ToRad) + 1e-3f));
            for (int k = 1; k <= steps && best > 0f; k++)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 side = Vector3.Transform(side0, Quaternion.CreateFromAxisAngle(u, sign * k * 15f * PoseMath.ToRad));
                    var t = PointJoints(limb, aim.Target, aim.Along <= 0f ? 1f : aim.Along, side);
                    if (!AllFinite(t)) continue;
                    Rotations(limb, ref t, aim.End);
                    var a = AnglesOf(limb, t, kind, frame);
                    float v = JointLimits.Violation(kind, a);
                    if (v >= best - 1e-3f) continue;
                    best = v;
                    s = t;
                    angles = a;
                }
            }
            return s;
        }

        // ------------------------------------------------------------------ hips and the spread

        /// <summary>How far the hip must come down (along -<paramref name="up"/>) so <paramref name="target"/> is within the
        /// limb's reach (the SpreaderBar's rule: only when the target is below the hip and in reach sideways).</summary>
        public static float DropFor(Limb3 leg, Vector3 target, Vector3 up)
        {
            float reach = (leg.Upper + leg.Lower) * ReachUse;
            Vector3 d = target - leg.Root;
            if (d.Length() <= reach) return 0f;
            float below = -Vector3.Dot(d, up);
            float across = (d + below * up).Length();
            if (across >= reach || below <= 0f) return 0f;
            return Math.Max(0f, below - MathF.Sqrt(reach * reach - across * across));
        }

        /// <summary>The limb moved by <paramref name="offset"/> (its root follows the pelvis).</summary>
        public static Limb3 Moved(Limb3 l, Vector3 offset)
        {
            l.Root += offset;
            l.Mid += offset;
            l.End += offset;
            return l;
        }

        /// <summary>The point <paramref name="fromEnd"/> up the lower segment from its end.</summary>
        public static Vector3 PointFromEnd(Vector3 mid, Vector3 end, float fromEnd) => end + PoseMath.Unit(mid - end) * fromEnd;

        /// <summary>The B point relative to the A point: length <paramref name="width"/>, direction within
        /// <paramref name="maxAngle"/> of <paramref name="side"/> (unit), else as now.</summary>
        public static Vector3 Constrain(Vector3 w, Vector3 side, float width, float maxAngle)
        {
            float len = w.Length();
            Vector3 dir = len > 1e-5f ? w / len : side;
            float cos = Vector3.Dot(dir, side), cosMax = MathF.Cos(maxAngle);
            if (cos < cosMax)
            {
                Vector3 rest = dir - cos * side;
                dir = rest.LengthSquared() > 1e-10f ? Vector3.Normalize(cosMax * side + MathF.Sin(maxAngle) * Vector3.Normalize(rest)) : side;
            }
            return dir * width;
        }

        public struct SpreadResult
        {
            public LimbSolution A, B;
            /// <summary>Lower the hips by this much along -up first (0: not needed).</summary>
            public float HipDrop;
            /// <summary>Distance across before (along the side) and the points' distance after.</summary>
            public float Before, After;
        }

        /// <summary>
        /// Two limbs' points <see cref="SpreadAim.FromEnd"/> up their lower segments held <see cref="SpreadAim.Distance"/> apart
        /// (the SpreaderBar's solve): the line between them keeps its direction within the allowed angle; both ends move
        /// symmetrically and each limb follows with a two-bone solve (its middle joint on the side it bends to now). Out of reach
        /// with <paramref name="lowerHips"/>, the hips come down just enough so the knees bend instead of the feet lifting.
        /// The points sit up the segments, which tilt as the ends move: the shift is corrected a few times.
        /// </summary>
        public static SpreadResult Spread(Limb3 a, Limb3 b, SpreadAim aim, Vector3 up, bool lowerHips, EndKind end)
        {
            Vector3 side = PoseMath.Unit(aim.Across, Vector3.UnitX);
            up = PoseMath.Unit(up);
            Vector3 ca = PointFromEnd(a.Mid, a.End, aim.FromEnd), cb = PointFromEnd(b.Mid, b.End, aim.FromEnd);
            Vector3 w = cb - ca;
            var r = new SpreadResult { A = LimbSolution.Unchanged(a), B = LimbSolution.Unchanged(b), Before = Vector3.Dot(w, side), After = w.Length() };
            Vector3 want = Constrain(w, side, aim.Distance, aim.MaxAngle);
            if (Vector3.Distance(want, w) < 1e-4f) return r;
            Vector3 half = (want - w) * 0.5f, now = w;
            for (int i = 0; i < 6; i++)
            {
                Vector3 ta = a.End - half, tb = b.End + half;
                float drop = lowerHips ? Math.Max(DropFor(a, ta, up), DropFor(b, tb, up)) : 0f;
                Limb3 la = Moved(a, -up * drop), lb = Moved(b, -up * drop);
                var sa = PointJoints(la, ta, 1f, BendSide(la, Vector3.Zero, PoseMath.Unit(ta - la.Root)));
                var sb = PointJoints(lb, tb, 1f, BendSide(lb, Vector3.Zero, PoseMath.Unit(tb - lb.Root)));
                r.HipDrop = drop;
                r.A = sa;
                r.B = sb;
                now = PointFromEnd(sb.Mid, sb.End, aim.FromEnd) - PointFromEnd(sa.Mid, sa.End, aim.FromEnd);
                if (Vector3.Distance(now, want) < 5e-4f) break;
                half += (want - now) * 0.5f;
            }
            r.After = now.Length();
            Limb3 fa = Moved(a, -up * r.HipDrop), fb = Moved(b, -up * r.HipDrop);
            if (!AllFinite(r.A) || !AllFinite(r.B)) return new SpreadResult { A = LimbSolution.Unchanged(a), B = LimbSolution.Unchanged(b), Before = r.Before, After = w.Length() };
            Rotations(fa, ref r.A, end);
            Rotations(fb, ref r.B, end);
            r.A.Miss = r.B.Miss = Vector3.Distance(now, want) * 0.5f; // each end's share of what is left
            return r;
        }
    }
}
