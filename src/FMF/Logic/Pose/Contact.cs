using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace FMF.Logic.Pose
{
    /// <summary>Her parts FMF keeps apart; <see cref="Obstacle"/> = a restraint's bar.</summary>
    internal enum Part : sbyte
    {
        Obstacle = -1, Neck = 0, UpperArmL, UpperArmR, ForearmL, ForearmR, HandL, HandR, ThighL, ThighR, ShinL, ShinR, FootL, FootR, Count,
    }

    /// <summary>A tapered capsule: the segment A-B swept by a sphere growing from <see cref="RA"/> to <see cref="RB"/>.</summary>
    internal struct Capsule
    {
        public Vector3 A, B;
        public float RA, RB;
        public Part Part;

        public Capsule(Vector3 a, Vector3 b, float ra, float rb, Part part)
        {
            A = a;
            B = b;
            RA = ra;
            RB = rb;
            Part = part;
        }
    }

    /// <summary>
    /// A hand's or foot's shape in its bone's frame: a flat slab, three capsules side by side along <see cref="Axis"/> (wrist to
    /// fingers, ankle to toes), spread along <see cref="Width"/> and centred <see cref="Centre"/> off the bone line.
    /// </summary>
    internal struct EndShape
    {
        public Vector3 Axis, Width, Centre;
        /// <summary>Metres along the axis from the joint; half the slab's width and thickness.</summary>
        public float From, To, HalfWidth, HalfThick;
        public bool Measured;

        /// <summary>An estimate from the end bone's tip (middle finger's base, toes) when her skin was not measured.</summary>
        public static EndShape Estimate(bool foot, Vector3 axisLocal, float tipDistance)
        {
            Vector3 axis = PoseMath.Unit(axisLocal);
            Vector3 width = PoseMath.AnyPerpendicular(axis);
            return foot
                ? new EndShape { Axis = axis, Width = width, From = -0.05f, To = 1.3f * tipDistance, HalfWidth = 0.045f, HalfThick = 0.03f }
                : new EndShape { Axis = axis, Width = width, From = -0.01f, To = 2f * tipDistance, HalfWidth = 0.04f, HalfThick = 0.013f };
        }
    }

    /// <summary>Capsule maths and the parts' names (pure).</summary>
    internal static class Contact
    {
        public static Part Upper(int limb) => (Part)(limb < 2 ? (int)Part.UpperArmL + limb : (int)Part.ThighL + limb - 2);
        public static Part Lower(int limb) => (Part)(limb < 2 ? (int)Part.ForearmL + limb : (int)Part.ShinL + limb - 2);
        public static Part End(int limb) => (Part)(limb < 2 ? (int)Part.HandL + limb : (int)Part.FootL + limb - 2);

        /// <summary>The limb a part belongs to (0 arm L .. 3 leg R); -1 for the neck and obstacles.</summary>
        public static int LimbOf(Part p) => p switch
        {
            Part.UpperArmL or Part.ForearmL or Part.HandL => 0,
            Part.UpperArmR or Part.ForearmR or Part.HandR => 1,
            Part.ThighL or Part.ShinL or Part.FootL => 2,
            Part.ThighR or Part.ShinR or Part.FootR => 3,
            _ => -1,
        };

        public static string Name(Part p) => p switch
        {
            Part.Obstacle => "restraint",
            Part.Neck => "neck",
            Part.UpperArmL => "upper arm L", Part.UpperArmR => "upper arm R",
            Part.ForearmL => "forearm L", Part.ForearmR => "forearm R",
            Part.HandL => "hand L", Part.HandR => "hand R",
            Part.ThighL => "thigh L", Part.ThighR => "thigh R",
            Part.ShinL => "shin L", Part.ShinR => "shin R",
            Part.FootL => "foot L", Part.FootR => "foot R",
            _ => "?",
        };

        /// <summary>The distance between segments p1-q1 and p2-q2 and the closest points' fractions along each (Ericson,
        /// Real-Time Collision Detection 5.1.9).</summary>
        public static float SegSeg(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            const float eps = 1e-12f;
            if (a <= eps && e <= eps)
            {
                s = t = 0f;
                return r.Length();
            }
            if (a <= eps)
            {
                s = 0f;
                t = Math.Clamp(f / e, 0f, 1f);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= eps)
                {
                    t = 0f;
                    s = Math.Clamp(-c / a, 0f, 1f);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                    s = denom > eps ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Math.Clamp(-c / a, 0f, 1f);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Math.Clamp((b - c) / a, 0f, 1f);
                    }
                }
            }
            return Vector3.Distance(p1 + d1 * s, p2 + d2 * t);
        }

        /// <summary>How deep two capsules overlap (metres; negative: the gap between them).</summary>
        public static float Depth(in Capsule a, in Capsule b)
        {
            float d = SegSeg(a.A, a.B, b.A, b.B, out float s, out float t);
            return a.RA + (a.RB - a.RA) * s + b.RA + (b.RB - b.RA) * t - d;
        }

        /// <summary>How deep a capsule reaches behind a plane (point, unit normal towards the free side).</summary>
        public static float Depth(in Capsule a, Vector3 p, Vector3 n) =>
            Math.Max(a.RA - Vector3.Dot(a.A - p, n), a.RB - Vector3.Dot(a.B - p, n));

        /// <summary>The slab's three capsules (world) for its end bone at <paramref name="joint"/> turned <paramref name="rot"/>.</summary>
        public static void Slab(in EndShape e, Vector3 joint, Quaternion rot, Part part, List<Capsule> into)
        {
            Vector3 axis = Vector3.Transform(e.Axis, rot), width = Vector3.Transform(e.Width, rot);
            Vector3 c = joint + Vector3.Transform(e.Centre, rot);
            float r = Math.Max(0.003f, e.HalfThick);
            float from = e.From + r, to = Math.Max(from, e.To - r);
            float side = Math.Max(0f, e.HalfWidth - r);
            Vector3 a = c + axis * from, b = c + axis * to;
            into.Add(new Capsule(a, b, r, r, part));
            if (side <= 1e-4f) return;
            into.Add(new Capsule(a + width * side, b + width * side, r, r, part));
            into.Add(new Capsule(a - width * side, b - width * side, r, r, part));
        }

        /// <summary>The nearest a capsule comes to a sphere (centre, radius): negative when they overlap.</summary>
        public static float Gap(in Capsule c, Vector3 centre, float radius)
        {
            float t = PoseMath.Nearest(centre, c.A, c.B);
            return Vector3.Distance(c.A + (c.B - c.A) * t, centre) - (c.RA + (c.RB - c.RA) * t) - radius;
        }
    }

    /// <summary>One held limb as the collision step sees it: its solved joints, its end bone's rotation and its shapes' sizes.</summary>
    internal struct ContactLimb
    {
        public int Limb;
        public Vector3 Root, Mid, End;
        public Quaternion EndRot;
        public float UpperRA, UpperRB, LowerRA, LowerRB;
        public EndShape Shape;
        /// <summary>The middle joint may swivel about root-end (point goals), the end bone may turn (not <see cref="EndKind.World"/>),
        /// the end bone turns with a swivel (it follows the lower bone).</summary>
        public bool CanSwivel, CanTurn, EndFollows;

        public float Reach => Vector3.Distance(Root, Mid) + Vector3.Distance(Mid, End) + Math.Max(Shape.To, 0f) + Math.Max(Math.Max(UpperRA, UpperRB), Shape.HalfWidth);
    }

    /// <summary>What the collision step chose for one limb.</summary>
    internal struct ContactMove
    {
        /// <summary>The limb turned about root-end (radians), then the end bone turned (world, pre-multiplied).</summary>
        public float Swivel;
        public Quaternion Turn;
        public float TurnRad;
        /// <summary>The deepest overlap before and after (metres; 0 = clear), and the parts of the one after.</summary>
        public float Before, After;
        public Part Own, Other;
        public bool Changed => Math.Abs(Swivel) > 1e-6f || TurnRad > 1e-6f;
    }

    /// <summary>
    /// FMF Pose's collision step (pure): a held limb's free movements - its swivel about the line from the shoulder or hip to
    /// the goal, and its hand's or foot's turn about the wrist or ankle - searched for the one that clears her other parts, the
    /// restraint's bars and the planes. A fixed search from the solved pose each frame: the result depends on the goals, not on
    /// the frames before.
    /// </summary>
    internal static class ContactSolver
    {
        public const int SwivelSteps = 5, TurnDirections = 8, TurnSteps = 3;
        /// <summary>Among clear moves the smallest wins: this much cost per radian squared.</summary>
        private const float AngleCost = 1e-7f;

        /// <summary>The limb's shapes with a swivel and an end turn: upper (when <paramref name="withUpper"/>), lower, end.</summary>
        public static void Shapes(in ContactLimb l, float swivel, Quaternion turn, bool withUpper, List<Capsule> into, bool endOnly = false)
        {
            Vector3 mid = l.Mid;
            Quaternion endRot = l.EndRot;
            if (Math.Abs(swivel) > 1e-7f)
            {
                Quaternion q = Quaternion.CreateFromAxisAngle(PoseMath.Unit(l.End - l.Root), swivel);
                mid = l.Root + Vector3.Transform(l.Mid - l.Root, q);
                if (l.EndFollows) endRot = Quaternion.Normalize(q * endRot);
            }
            endRot = Quaternion.Normalize(turn * endRot);
            if (withUpper && !endOnly) into.Add(new Capsule(l.Root, mid, l.UpperRA, l.UpperRB, Contact.Upper(l.Limb)));
            if (!endOnly) into.Add(new Capsule(mid, l.End, l.LowerRA, l.LowerRB, Contact.Lower(l.Limb)));
            Contact.Slab(l.Shape, l.End, endRot, Contact.End(l.Limb), into);
        }

        /// <summary>The overlap cost of <paramref name="own"/> against the others and the planes (sum of squared depths, each
        /// plus the margin), and the deepest overlap (without the margin).</summary>
        public static float Cost(List<Capsule> own, List<Capsule> others, List<(Vector3 P, Vector3 N)> planes, float margin, out float worst, out Part a, out Part b)
        {
            float cost = 0f;
            worst = 0f;
            a = b = Part.Count;
            foreach (var c in own)
            {
                foreach (var o in others)
                {
                    float d = Contact.Depth(c, o);
                    if (d + margin <= 0f) continue;
                    cost += (d + margin) * (d + margin);
                    if (d > worst) { worst = d; a = c.Part; b = o.Part; }
                }
                if (planes == null) continue;
                foreach (var (p, n) in planes)
                {
                    float d = Contact.Depth(c, p, n);
                    if (d + margin <= 0f) continue;
                    cost += (d + margin) * (d + margin);
                    if (d > worst) { worst = d; a = c.Part; b = Part.Obstacle; }
                }
            }
            return cost;
        }

        /// <summary>
        /// The move that clears limb <paramref name="l"/> best: first its swivel (up to <paramref name="maxSwivel"/>, end bone
        /// as solved), then its end bone's turn (up to <paramref name="maxTurn"/>, in 8 directions), then the swivel again with
        /// that turn. Nothing moves when it is clear by the margin already.
        /// </summary>
        public static ContactMove Solve(ContactLimb l, List<Capsule> others, List<(Vector3 P, Vector3 N)> planes, float margin, float maxSwivel, float maxTurn)
        {
            var move = new ContactMove { Turn = Quaternion.Identity, Own = Part.Count, Other = Part.Count };
            bool swivel = l.CanSwivel && maxSwivel > 1e-4f, turn = l.CanTurn && maxTurn > 1e-4f;
            // only what can be reached: the whole limb when it swivels, else the hand or foot about its joint (the rest is fixed)
            var near = _near;
            var own = _own;
            near.Clear();
            Vector3 centre = swivel ? l.Root : l.End;
            float reach = (swivel ? l.Reach : Math.Max(l.Shape.To, 0f) + l.Shape.HalfWidth + Vector3.Distance(l.Shape.Centre, Vector3.Zero)) + margin;
            foreach (var o in others)
                if (Contact.Gap(o, centre, reach) < 0f) near.Add(o);
            // what is left is reported for what can move: the hand or foot, and the segments when the limb swivels
            own.Clear();
            Shapes(l, 0f, Quaternion.Identity, swivel, own, !swivel);
            Cost(own, others, planes, 0f, out float worst, out Part pa, out Part pb);
            move.Before = move.After = worst;
            move.Own = pa;
            move.Other = pb;
            own.Clear();
            Shapes(l, 0f, Quaternion.Identity, swivel, own, !swivel);
            float best = Cost(own, near, planes, margin, out _, out _, out _);
            if (best <= 0f || (!swivel && !turn)) return move;

            float bestSwivel = 0f, bestTurnRad = 0f;
            Quaternion bestTurn = Quaternion.Identity;
            float Try(float sw, Quaternion tq, float tr, out float w, out Part a, out Part b)
            {
                own.Clear();
                Shapes(l, sw, tq, swivel, own, !swivel);
                return Cost(own, near, planes, margin, out w, out a, out b) + AngleCost * (sw * sw + tr * tr);
            }
            void SearchSwivel()
            {
                if (!swivel) return;
                float bestHere = Try(bestSwivel, bestTurn, bestTurnRad, out _, out _, out _);
                float chosen = bestSwivel;
                for (int k = -SwivelSteps; k <= SwivelSteps; k++)
                {
                    float sw = maxSwivel * k / SwivelSteps;
                    float c = Try(sw, bestTurn, bestTurnRad, out _, out _, out _);
                    if (c < bestHere - 1e-12f) { bestHere = c; chosen = sw; }
                }
                bestSwivel = chosen;
            }
            SearchSwivel();
            if (turn)
            {
                // the end bone's axis as it is with the swivel, and two directions square to it
                Quaternion q = Math.Abs(bestSwivel) > 1e-7f && l.EndFollows ? Quaternion.CreateFromAxisAngle(PoseMath.Unit(l.End - l.Root), bestSwivel) : Quaternion.Identity;
                Vector3 axis = PoseMath.Unit(Vector3.Transform(l.Shape.Axis, Quaternion.Normalize(q * l.EndRot)));
                Vector3 u = PoseMath.AnyPerpendicular(axis), v = Vector3.Cross(axis, u);
                float bestHere = Try(bestSwivel, Quaternion.Identity, 0f, out _, out _, out _);
                for (int m = 1; m <= TurnSteps; m++)
                {
                    float ang = maxTurn * m / TurnSteps;
                    for (int k = 0; k < TurnDirections; k++)
                    {
                        float phi = 2f * MathF.PI * k / TurnDirections;
                        Vector3 dir = u * MathF.Cos(phi) + v * MathF.Sin(phi);
                        Quaternion tq = Quaternion.CreateFromAxisAngle(PoseMath.Unit(Vector3.Cross(axis, dir)), ang);
                        float c = Try(bestSwivel, tq, ang, out _, out _, out _);
                        if (c < bestHere - 1e-12f) { bestHere = c; bestTurn = tq; bestTurnRad = ang; }
                    }
                }
                SearchSwivel();
            }
            own.Clear();
            Shapes(l, bestSwivel, bestTurn, swivel, own, !swivel);
            Cost(own, others, planes, 0f, out worst, out pa, out pb);
            move.Swivel = bestSwivel;
            move.Turn = bestTurn;
            move.TurnRad = bestTurnRad;
            move.After = worst;
            move.Own = pa;
            move.Other = pb;
            return move;
        }

        // scratch lists (FMF solves on the main thread only)
        private static readonly List<Capsule> _near = new List<Capsule>(), _own = new List<Capsule>(8);

        /// <summary>Applies a move to a solved limb (its bones' world rotations and middle joint).</summary>
        public static void Apply(ref LimbSolution s, Vector3 root, in ContactMove m, bool endFollows)
        {
            if (!m.Changed) return;
            if (Math.Abs(m.Swivel) > 1e-7f)
            {
                Quaternion q = Quaternion.CreateFromAxisAngle(PoseMath.Unit(s.End - root), m.Swivel);
                s.Mid = root + Vector3.Transform(s.Mid - root, q);
                s.RootRot = Quaternion.Normalize(q * s.RootRot);
                s.MidRot = Quaternion.Normalize(q * s.MidRot);
                if (endFollows) s.EndRot = Quaternion.Normalize(q * s.EndRot);
            }
            s.EndRot = Quaternion.Normalize(m.Turn * s.EndRot);
            s.Changed = true;
        }

        /// <summary>"hand L turned 14, swivelled -10" for a report.</summary>
        public static void Describe(int limb, in ContactMove m, StringBuilder into)
        {
            if (!m.Changed) return;
            if (into.Length > 0) into.Append(", ");
            bool arm = limb < 2;
            string side = limb % 2 == 0 ? " L" : " R";
            if (Math.Abs(m.Swivel) > 1e-6f)
                into.Append(arm ? "elbow" : "knee").Append(side).Append(" swivelled ").Append((m.Swivel * PoseMath.ToDeg).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            if (m.TurnRad > 1e-6f)
            {
                if (Math.Abs(m.Swivel) > 1e-6f) into.Append(", ");
                into.Append(arm ? "hand" : "foot").Append(side).Append(" turned ").Append((m.TurnRad * PoseMath.ToDeg).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>
    /// The last collision move of one limb and what it was searched from: the same inputs (to 0.1 mm and 1e-4 of a turn) give it
    /// back without a search - a held pose costs nothing after its first frame.
    /// </summary>
    internal sealed class ContactCache
    {
        private ContactLimb _limb;
        private readonly List<Capsule> _others = new List<Capsule>();
        private readonly List<(Vector3 P, Vector3 N)> _planes = new List<(Vector3, Vector3)>();
        private float _margin = -1f, _maxSwivel, _maxTurn;
        private ContactMove _move;
        public int Hits, Misses;

        public ContactMove Solve(in ContactLimb l, List<Capsule> others, List<(Vector3 P, Vector3 N)> planes, float margin, float maxSwivel, float maxTurn)
        {
            if (Same(l, others, planes, margin, maxSwivel, maxTurn)) { Hits++; return _move; }
            Misses++;
            _move = ContactSolver.Solve(l, others, planes, margin, maxSwivel, maxTurn);
            _limb = l;
            _others.Clear();
            _others.AddRange(others);
            _planes.Clear();
            if (planes != null) _planes.AddRange(planes);
            _margin = margin;
            _maxSwivel = maxSwivel;
            _maxTurn = maxTurn;
            return _move;
        }

        private const float Eps = 1e-4f;
        private static bool Near(Vector3 a, Vector3 b) => Math.Abs(a.X - b.X) < Eps && Math.Abs(a.Y - b.Y) < Eps && Math.Abs(a.Z - b.Z) < Eps;
        private static bool Near(Quaternion a, Quaternion b) => Math.Abs(Quaternion.Dot(a, b)) >= 1f - 1e-6f;

        private bool Same(in ContactLimb l, List<Capsule> others, List<(Vector3 P, Vector3 N)> planes, float margin, float maxSwivel, float maxTurn)
        {
            if (_margin < 0f || margin != _margin || maxSwivel != _maxSwivel || maxTurn != _maxTurn) return false;
            if (l.Limb != _limb.Limb || l.CanSwivel != _limb.CanSwivel || l.CanTurn != _limb.CanTurn || l.EndFollows != _limb.EndFollows) return false;
            if (!Near(l.Root, _limb.Root) || !Near(l.Mid, _limb.Mid) || !Near(l.End, _limb.End) || !Near(l.EndRot, _limb.EndRot)) return false;
            if (l.Shape.From != _limb.Shape.From || l.Shape.To != _limb.Shape.To || l.Shape.HalfWidth != _limb.Shape.HalfWidth || l.UpperRA != _limb.UpperRA || l.LowerRB != _limb.LowerRB) return false;
            if (others.Count != _others.Count || (planes?.Count ?? 0) != _planes.Count) return false;
            for (int i = 0; i < others.Count; i++)
            {
                var a = others[i];
                var b = _others[i];
                if (a.Part != b.Part || !Near(a.A, b.A) || !Near(a.B, b.B) || Math.Abs(a.RA - b.RA) > Eps || Math.Abs(a.RB - b.RB) > Eps) return false;
            }
            for (int i = 0; i < _planes.Count; i++)
                if (!Near(planes[i].P, _planes[i].P) || !Near(planes[i].N, _planes[i].N)) return false;
            return true;
        }
    }
}
