using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using FMF.Logic.Pose;

namespace FMF.Tests
{
    /// <summary>FMF Pose (2026-12-29): the limb solver, joint angles, the body profile and the clipping check, on synthetic limbs
    /// and meshes. Unity's axes: x right, y up, z forward.</summary>
    internal static class PoseSuite
    {
        private static int _passed, _failed;

        private static void Check(bool ok, string name)
        {
            if (ok) { _passed++; Console.WriteLine("  PASS  " + name); }
            else { _failed++; Console.WriteLine("  FAIL  " + name); }
        }

        private static bool Near(float a, float b, float eps = 1e-4f) => Math.Abs(a - b) <= eps;
        private static bool Near(Vector3 a, Vector3 b, float eps = 1e-4f) => Vector3.Distance(a, b) <= eps;

        public static (int Passed, int Failed) Run()
        {
            Console.WriteLine("Pose: maths, limbs, limits, body profile, check");
            MathTests();
            PointTests();
            RingTests();
            RotationTests();
            SpreadTests();
            LimitTests();
            ProfileTests();
            CheckTests();
            ContactTests();
            return (_passed, _failed);
        }

        // A limb whose bones' local +Y runs to the child (as on her skeleton, L3 2026-12-29), each bone twisted by a known angle.
        private static Limb3 Limb(Vector3 root, Vector3 mid, Vector3 end, float twistUp = 0.3f, float twistLo = -0.5f)
        {
            Quaternion Bone(Vector3 dir, float twist) => Quaternion.CreateFromAxisAngle(PoseMath.Unit(dir), twist) * PoseMath.FromTo(Vector3.UnitY, dir);
            var ru = Bone(mid - root, twistUp);
            var rl = Bone(end - mid, twistLo);
            return new Limb3
            {
                Root = root, Mid = mid, End = end, RootRot = ru, MidRot = rl,
                EndRot = rl * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.2f), HingeLocal = Vector3.Zero, EndAxisLocal = Vector3.UnitY,
            };
        }

        private static void MathTests()
        {
            var a = new Vector3(0.3f, -0.8f, 0.5f);
            var b = new Vector3(-0.6f, 0.1f, 0.7f);
            Check(Near(Vector3.Transform(Vector3.Normalize(a), PoseMath.FromTo(a, b)), Vector3.Normalize(b)), "FromTo turns a onto b");
            Check(Near(Vector3.Transform(Vector3.UnitY, PoseMath.FromTo(Vector3.UnitY, -Vector3.UnitY)), -Vector3.UnitY), "FromTo turns half round");
            {
                bool rising = true, mirrored = true;
                for (int k = 1; k <= 100; k++)
                {
                    float t = k / 100f;
                    rising &= PoseMath.Ease(t) >= PoseMath.Ease(t - 0.01f);
                    mirrored &= Math.Abs(PoseMath.Ease(t) + PoseMath.Ease(1f - t) - 1f) < 1e-5f;
                }
                float slowStart = PoseMath.Ease(0.05f), slowEnd = 1f - PoseMath.Ease(0.95f);
                Check(PoseMath.Ease(-1f) == 0f && PoseMath.Ease(0f) == 0f && PoseMath.Ease(1f) == 1f && PoseMath.Ease(2f) == 1f && PoseMath.Ease(float.NaN) == 0f
                      && Math.Abs(PoseMath.Ease(0.5f) - 0.5f) < 1e-6f && rising && mirrored && slowStart < 0.002f && slowEnd < 0.002f,
                      "blend easing: 0 to 1, rising, symmetric, slow at both ends");
            }
            var q = PoseMath.FrameToFrame(Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY);
            Check(Near(Vector3.Transform(Vector3.UnitY, q), Vector3.UnitZ) && Near(Vector3.Transform(Vector3.UnitX, q), -Vector3.UnitY), "FrameToFrame: both axes land");
            var tw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f);
            var sw = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f);
            Check(Near(PoseMath.Twist(sw * tw, Vector3.UnitY), 0.7f), "Twist: the twist part of swing * twist");
            Check(Near(PoseMath.Twist(tw, Vector3.UnitY), 0.7f), "Twist of a pure twist");
            Check(Near(PoseMath.Twist(sw, Vector3.UnitY), 0f), "Twist of a pure swing is 0");
            Check(Near(PoseMath.Angle(PoseMath.Limit(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f), 0.5f)), 0.5f), "Limit caps the angle");
            Check(Near(PoseMath.SignedAngle(Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY), -MathF.PI / 2f), "SignedAngle: x to z about y is -90 (left-handed sense of Cross)");
        }

        private static void PointTests()
        {
            // a right arm hanging down, bent forward
            var l = Limb(new Vector3(0.2f, 1.4f, 0f), new Vector3(0.21f, 1.16f, 0.02f), new Vector3(0.22f, 0.94f, 0.1f));
            float u = l.Upper, f = l.Lower;
            var target = new Vector3(0.35f, 1.3f, 0.3f);
            var s = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = target, Along = 1f });
            Check(s.Changed && Near(s.End, target, 1e-4f) && s.Miss < 1e-4f, "point: the wrist reaches the target");
            Check(Near(Vector3.Distance(l.Root, s.Mid), u, 1e-4f) && Near(Vector3.Distance(s.Mid, s.End), f, 1e-4f), "point: bone lengths kept");
            // the elbow stays on the side it was (behind / below), not flipped
            Vector3 line = PoseMath.Unit(target - l.Root);
            Vector3 sideNow = PoseMath.Across(l.Mid - l.Root, line), sideNew = PoseMath.Across(s.Mid - l.Root, line);
            Check(Vector3.Dot(sideNow, sideNew) > 0f, "point: the elbow keeps its side");
            // a hint moves the elbow to its side
            var hinted = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = target, Along = 1f, Bend = Vector3.UnitX });
            Check(Vector3.Dot(hinted.Mid - (l.Root + target) * 0.5f, Vector3.UnitX) > 0.02f && Near(hinted.End, target, 1e-4f), "point: a bend hint puts the elbow out");
            // out of reach: straight towards the target, missing by the rest
            var far = l.Root + new Vector3(0f, 0f, 1f);
            var o = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = far, Along = 1f });
            float reach = (u + f) * LimbSolver.ReachUse;
            Check(Near(o.Miss, 1f - reach, 2e-3f) && Vector3.Distance(l.Root, o.End) < u + f, "point: out of reach misses by what is left");
            // a point up the forearm (a cuff at 0.8)
            var c = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = target, Along = 0.8f });
            Check(Near(c.Mid + PoseMath.Unit(c.End - c.Mid) * 0.8f * f, target, 1e-4f), "point: a point along the forearm reaches it");
            // too near: the elbow bends at most MaxBendDeg
            var near = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = l.Root + new Vector3(0f, -0.02f, 0.02f), Along = 1f });
            Check(near.BendDeg <= LimbSolver.MaxBendDeg + 0.1f && near.Miss > 0f, "point: too near bends at most the limit");
        }

        private static void RingTests()
        {
            // the Yoke's case: hands up through a cuff above and out from the shoulder, ring axis up
            var l = Limb(new Vector3(0.18f, 1.40f, 0f), new Vector3(0.20f, 1.16f, 0.03f), new Vector3(0.18f, 0.93f, 0.12f));
            var aim = new LimbAim { Kind = GoalKind.Ring, RingCentre = new Vector3(0.42f, 1.62f, 0.02f), RingAxis = Vector3.UnitY, RingPivot = new Vector3(0.40f, 1.62f, 0.02f),
                                    AlongMin = 0.55f, AlongMax = 0.9f, Along = 0.88f, AlongWeight = 0.3f };
            var s = LimbSolver.Solve(l, aim);
            float f = l.Lower;
            Vector3 dir = PoseMath.Unit(s.End - s.Mid);
            Vector3 atRing = s.Mid + dir * s.Along * f;
            Check(s.Changed && s.Miss < 1e-3f && Near(atRing, aim.RingCentre, 1e-3f), "ring: the forearm passes through the centre");
            Check(Near(Vector3.Distance(l.Root, s.Mid), l.Upper, 1e-3f), "ring: the upper arm reaches the elbow");
            // no other place on the cone is more upright (sample the cone around P)
            Check(s.AxisDeg < 60f, "ring: the forearm leans less than 60 deg");
            // swivelling ring: the cuff turns towards the forearm, up to its limit, the forearm through the turned centre
            aim.RingSwivel = 70f * PoseMath.ToRad;
            var w = LimbSolver.Solve(l, aim);
            Vector3 c = aim.RingPivot + Vector3.Transform(aim.RingCentre - aim.RingPivot, w.RingTurn);
            Vector3 at = w.Mid + PoseMath.Unit(w.End - w.Mid) * w.Along * f;
            Check(Near(at, c, 2e-3f) && Near(w.RingCentre, c, 1e-5f), "ring: through the swivelled centre");
            Check(w.RingTiltDeg < 0.5f, "ring: the cuff follows the forearm inside its swivel range");
            aim.RingSwivel = 5f * PoseMath.ToRad;
            var lim = LimbSolver.Solve(l, aim);
            Check(Near(PoseMath.Angle(lim.RingTurn) * PoseMath.ToDeg, 5f, 0.05f) || lim.AxisDeg < 5f, "ring: the swivel stops at its limit");
            // out of reach: reported as a miss
            var farAim = aim;
            farAim.RingCentre = new Vector3(1.5f, 2.5f, 0f);
            farAim.RingPivot = farAim.RingCentre;
            Check(LimbSolver.Solve(l, farAim).Miss > 0.5f, "ring: out of reach is a miss");
        }

        private static void RotationTests()
        {
            var l = Limb(new Vector3(-0.2f, 1.4f, 0f), new Vector3(-0.22f, 1.16f, 0.03f), new Vector3(-0.2f, 0.94f, 0.12f));
            var s = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = new Vector3(-0.5f, 1.5f, 0.2f), Along = 1f, End = EndKind.Keep });
            Check(Near(Vector3.Transform(Vector3.UnitY, s.RootRot), PoseMath.Unit(s.Mid - l.Root), 1e-4f), "rotations: the upper bone points at the new elbow");
            Check(Near(Vector3.Transform(Vector3.UnitY, s.MidRot), PoseMath.Unit(s.End - s.Mid), 1e-4f), "rotations: the lower bone points at the new wrist");
            // the hinge stays where it was in each bone: the bend normal in the upper and lower bones' frames is unchanged
            Vector3 nOld = Vector3.Normalize(Vector3.Cross(l.Mid - l.Root, l.End - l.Mid)), nNew = Vector3.Normalize(Vector3.Cross(s.Mid - l.Root, s.End - s.Mid));
            Check(Near(Vector3.Transform(nOld, Quaternion.Inverse(l.RootRot)), Vector3.Transform(nNew, Quaternion.Inverse(s.RootRot)), 1e-3f), "rotations: the elbow's hinge stays put in the upper arm");
            Check(Near(Vector3.Transform(nOld, Quaternion.Inverse(l.MidRot)), Vector3.Transform(nNew, Quaternion.Inverse(s.MidRot)), 1e-3f), "rotations: and in the forearm (its twist is kept)");
            // Keep: the hand turns with the forearm; World: it keeps its rotation; Straight: along the forearm
            Quaternion relOld = Quaternion.Inverse(l.MidRot) * l.EndRot, relNew = Quaternion.Inverse(s.MidRot) * s.EndRot;
            Check(PoseMath.Angle(Quaternion.Inverse(relOld) * relNew) < 1e-3f && Math.Abs(s.EndTwist) < 1e-4f, "rotations: Keep moves the hand with the forearm");
            var w = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = new Vector3(-0.5f, 1.5f, 0.2f), Along = 1f, End = EndKind.World });
            Check(PoseMath.Angle(Quaternion.Inverse(l.EndRot) * w.EndRot) < 1e-4f, "rotations: World keeps the hand's rotation");
            var st = LimbSolver.Solve(l, new LimbAim { Kind = GoalKind.Point, Target = new Vector3(-0.5f, 1.5f, 0.2f), Along = 1f, End = EndKind.Straight });
            Check(Near(Vector3.Transform(Vector3.UnitY, st.EndRot), PoseMath.Unit(st.End - st.Mid), 1e-4f), "rotations: Straight lines the hand up with the forearm");
            // a twist bone gets its share about the forearm
            var share = LimbSolver.TwistShare(0.8f, 0.5f, Vector3.UnitY);
            Check(Near(PoseMath.Twist(share, Vector3.UnitY), 0.4f), "twist bones: half the twist about the forearm");
            // a straight limb has no plane: the hinge decides
            var straight = Limb(new Vector3(0f, 1f, 0f), new Vector3(0f, 0.6f, 0f), new Vector3(0f, 0.2f, 0f));
            straight.HingeLocal = Vector3.Transform(Vector3.UnitX, Quaternion.Inverse(straight.RootRot));
            Check(Near(straight.BendNormal(), Vector3.UnitX, 1e-4f), "a straight limb's plane comes from its hinge");
        }

        private static void SpreadTests()
        {
            // two legs standing 12 cm apart at the cuffs; a 30 cm bar across (right -> left is -x)
            Limb3 Leg(float x) => Limb(new Vector3(x, 0.9f, 0f), new Vector3(x, 0.48f, 0.03f), new Vector3(x, 0.08f, 0f));
            Limb3 r = Leg(0.06f), le = Leg(-0.06f);
            var aim = new SpreadAim { FromEnd = 0.085f, Distance = 0.30f, Across = -Vector3.UnitX, MaxAngle = 30f * PoseMath.ToRad };
            var res = LimbSolver.Spread(r, le, aim, Vector3.UnitY, true, EndKind.World);
            Vector3 cr = LimbSolver.PointFromEnd(res.A.Mid, res.A.End, aim.FromEnd), cl = LimbSolver.PointFromEnd(res.B.Mid, res.B.End, aim.FromEnd);
            Check(Near(Vector3.Distance(cr, cl), 0.30f, 1e-3f), "spread: the cuffs end up a bar apart");
            Check(Math.Abs(res.A.End.Y - 0.08f) < 0.01f && Math.Abs(res.B.End.Y - 0.08f) < 0.01f, "spread: the feet stay on the floor");
            Check(Near(res.A.End.X + res.B.End.X, 0f, 1e-3f), "spread: both feet move alike");
            // a bar wider than straight legs reach: the hips come down
            aim.Distance = 0.95f;
            var wide = LimbSolver.Spread(r, le, aim, Vector3.UnitY, true, EndKind.World);
            Check(wide.HipDrop > 0.01f && Near(Vector3.Distance(LimbSolver.PointFromEnd(wide.A.Mid, wide.A.End, aim.FromEnd), LimbSolver.PointFromEnd(wide.B.Mid, wide.B.End, aim.FromEnd)), 0.95f, 2e-3f),
                  "spread: too wide lowers the hips and still holds the width");
            var noDrop = LimbSolver.Spread(r, le, aim, Vector3.UnitY, false, EndKind.World);
            Check(noDrop.HipDrop == 0f, "spread: no hip drop unless allowed");
            // a stride stays a stride: the line keeps its direction within the angle
            Limb3 rs = Limb(new Vector3(0.06f, 0.9f, 0f), new Vector3(0.06f, 0.48f, 0.15f), new Vector3(0.06f, 0.08f, 0.25f));
            Limb3 ls = Limb(new Vector3(-0.06f, 0.9f, 0f), new Vector3(-0.06f, 0.48f, -0.1f), new Vector3(-0.06f, 0.08f, -0.2f));
            aim.Distance = 0.3f;
            var stride = LimbSolver.Spread(rs, ls, aim, Vector3.UnitY, true, EndKind.World);
            Vector3 d = LimbSolver.PointFromEnd(stride.B.Mid, stride.B.End, aim.FromEnd) - LimbSolver.PointFromEnd(stride.A.Mid, stride.A.End, aim.FromEnd);
            Check(PoseMath.AngleDeg(d, -Vector3.UnitX) <= 30.5f, "spread: the line turns at most the stride angle");
            Check(Near(LimbSolver.Constrain(new Vector3(-0.2f, 0f, 0f), -Vector3.UnitX, 0.3f, 0.5f), new Vector3(-0.3f, 0f, 0f)), "spread: Constrain keeps an across line, sets its length");
        }

        private static void LimitTests()
        {
            var pelvis = new BodyFrame(Vector3.UnitY, Vector3.UnitX);
            Check(Near(pelvis.Forward, Vector3.UnitZ), "body frame: forward = right x up");
            // a straight standing leg
            var a = JointLimits.Measure(LimbKind.LegR, pelvis, new Vector3(0.1f, 0.9f, 0f), new Vector3(0.1f, 0.5f, 0f), new Vector3(0.1f, 0.1f, 0f), new Vector3(0f, -0.3f, 1f));
            Check(Near(a.Bend, 0f, 0.01f) && Near(a.Flex, 0f, 0.01f) && Near(a.Abduct, 0f, 0.01f) && float.IsNaN(a.Twist), "limits: a straight leg: 0 / 0 / 0, no twist");
            Check(JointLimits.Violation(LimbKind.LegR, a) == 0f, "limits: a standing leg is in range");
            // a bent knee pointing forward: twist 0 on both sides; turned in by 30 deg: + on both sides
            Vector3 Knee(float side, float turnIn)
            {
                var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, side * turnIn * PoseMath.ToRad); // in: right knee towards -x
                return Vector3.Transform(new Vector3(0f, -0.4f, 0.12f), q);
            }
            foreach (float turn in new[] { 0f, 30f })
            {
                Vector3 hipR = new Vector3(0.1f, 0.9f, 0f), hipL = new Vector3(-0.1f, 0.9f, 0f);
                // right leg: turning in = towards her left (-x): a negative turn about +y for z -> -x? use the measured sign symmetry
                Vector3 kr = hipR + Knee(-1f, turn), kl = hipL + Knee(1f, turn);
                Vector3 ar = kr + new Vector3(0f, -0.38f, -0.1f), al = kl + new Vector3(0f, -0.38f, -0.1f);
                var mr = JointLimits.Measure(LimbKind.LegR, pelvis, hipR, kr, ar, Vector3.Zero);
                var ml = JointLimits.Measure(LimbKind.LegL, pelvis, hipL, kl, al, Vector3.Zero);
                Check(Near(mr.Twist, ml.Twist, 0.5f), "limits: mirrored legs read the same twist (" + turn + " deg: " + mr.Twist.ToString("0.0") + " / " + ml.Twist.ToString("0.0") + ")");
            }
            // elbows: mirrored arms read the same twist
            var thorax = new BodyFrame(Vector3.UnitY, Vector3.UnitX);
            var arR = JointLimits.Measure(LimbKind.ArmR, thorax, new Vector3(0.18f, 1.4f, 0f), new Vector3(0.35f, 1.57f, 0f), new Vector3(0.35f, 1.8f, 0f), Vector3.Zero);
            var arL = JointLimits.Measure(LimbKind.ArmL, thorax, new Vector3(-0.18f, 1.4f, 0f), new Vector3(-0.35f, 1.57f, 0f), new Vector3(-0.35f, 1.8f, 0f), Vector3.Zero);
            Check(Near(arR.Twist, arL.Twist, 0.5f) && arR.Twist < 0f, "limits: arms up through cuffs read the same twist on both sides, outwards (" + arR.Twist.ToString("0") + ")");
            var past = new JointLimits.Angles { Bend = 158f, Twist = 0f, Flex = 10f, Abduct = 0f, Ankle = float.NaN };
            var sb = new StringBuilder();
            Check(JointLimits.Describe(LimbKind.LegL, past, sb) == 1 && sb.ToString().StartsWith("knee L 158 (max 155)"), "limits: a knee past its range is named: " + sb);
        }

        // ------------------------------------------------------------------ body profile

        /// <summary>An elliptic tube along a -> b (half-widths rx along x, ry along the other), as a mesh.</summary>
        private static BakedMesh Tube(Vector3 a, Vector3 b, float rx, float ry, Vector3 xDir, Region label, bool skin, int rings = 30, int sides = 40)
        {
            Vector3 ax = PoseMath.Unit(b - a), x = PoseMath.Unit(PoseMath.Across(xDir, ax)), y = Vector3.Cross(ax, x);
            var p = new List<Vector3>();
            for (int i = 0; i <= rings; i++)
                for (int k = 0; k < sides; k++)
                {
                    float th = 2f * MathF.PI * k / sides;
                    p.Add(a + (b - a) * i / rings + x * rx * MathF.Cos(th) + y * ry * MathF.Sin(th));
                }
            var t = new List<int>();
            for (int i = 0; i < rings; i++)
                for (int k = 0; k < sides; k++)
                {
                    int k1 = (k + 1) % sides, o = i * sides, o1 = (i + 1) * sides;
                    t.AddRange(new[] { o + k, o1 + k, o + k1, o + k1, o1 + k, o1 + k1 });
                }
            var lab = new Region[p.Count];
            for (int i = 0; i < lab.Length; i++) lab[i] = label;
            return new BakedMesh { Name = label + (skin ? " skin" : " cloth"), Skin = skin, P = p.ToArray(), Tri = t.ToArray(), Label = lab };
        }

        private static bool Vector2Near(System.Numerics.Vector2 a, System.Numerics.Vector2 b) => System.Numerics.Vector2.Distance(a, b) < 1e-4f;

        private static void ProfileTests()
        {
            // a left forearm along -x, oval 3.5 x 2.5 cm (wide along z), a sleeve of 4 cm round it, the torso's skin touching it
            Vector3 a = new Vector3(-0.3f, 1.2f, 0f), b = new Vector3(-0.53f, 1.2f, 0f);
            var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f) * PoseMath.FromTo(Vector3.UnitY, b - a); // the bone, twisted
            var lines = new SegLine[(int)Seg.Count];
            lines[(int)Seg.ForearmL] = new SegLine { A = a, B = b, Rot = rot, Ok = true };
            var skin = Tube(a, b, 0.035f, 0.025f, Vector3.UnitZ, Region.ForearmL, true);
            var sleeve = Tube(a + new Vector3(-0.02f, 0, 0), b, 0.04f, 0.04f, Vector3.UnitZ, Region.ForearmL, false);
            var torso = Tube(new Vector3(-0.4f, 1.2f, 0.055f), new Vector3(-0.4f, 1.2f, 0.25f), 0.03f, 0.03f, Vector3.UnitX, Region.Torso, true);
            var body = BodyMeasure.Measure(lines, new List<BakedMesh> { skin, sleeve, torso });
            float rs = body.Radius(Seg.ForearmL, 0.85f, 0.9f, true), ro = body.Radius(Seg.ForearmL, 0.85f, 0.9f, false);
            Check(Near(rs, 0.035f, 0.0015f), "profile: the skin's reach from the bone (" + (rs * 100f).ToString("0.00") + " cm, 3.5 cm made)");
            Check(Near(ro, 0.04f, 0.0015f), "profile: with the sleeve (" + (ro * 100f).ToString("0.00") + " cm, 4 cm made)");
            Check(body.Radius(Seg.ForearmL, 0.4f, 0.45f, true) < 0.037f, "profile: the touching torso does not count (" + (body.Radius(Seg.ForearmL, 0.4f, 0.45f, true) * 100f).ToString("0.00") + " cm)");
            bool ok = body.Oval(Seg.ForearmL, 0.85f, 0.9f, Vector3.UnitZ, rot, true, out float hz, out float hy);
            Check(ok && Near(hz, 0.035f, 0.0025f) && Near(hy, 0.025f, 0.0025f), "profile: the oval along z / y (" + (hz * 100f).ToString("0.00") + " x " + (hy * 100f).ToString("0.00") + " cm, 3.5 x 2.5 made)");
            // the profile turns with the bone: the same oval seen after the forearm turned 90 deg about its axis
            var turned = Quaternion.CreateFromAxisAngle(PoseMath.Unit(b - a), MathF.PI / 2f) * rot;
            body.Oval(Seg.ForearmL, 0.85f, 0.9f, Vector3.UnitY, turned, true, out float h2, out float h3);
            Check(Near(h2, 0.035f, 0.0025f) && Near(h3, 0.025f, 0.0025f), "profile: kept in the bone's frame (turned with it)");
            Check(body.Radius(Seg.ShinL, 0f, 1f, true) == 0f, "profile: an unmeasured segment reads 0");
            // a round hole off the bone line: a 3 cm tube whose middle is 1 cm beside the bone
            {
                var off = new Vector3(0f, 0f, 0.01f);
                var lines2 = new SegLine[(int)Seg.Count];
                lines2[(int)Seg.ForearmL] = new SegLine { A = a, B = b, Rot = rot, Ok = true };
                var body2 = BodyMeasure.Measure(lines2, new List<BakedMesh> { Tube(a + off, b + off, 0.03f, 0.03f, Vector3.UnitY, Region.ForearmL, true) });
                bool got = body2.Hole(Seg.ForearmL, 0.4f, 0.6f, true, out var local, out float hr);
                var world = Vector3.Transform(local, rot);
                float reach = body2.Radius(Seg.ForearmL, 0.4f, 0.6f, true);
                Check(got && Near(hr, 0.03f, 0.0015f) && Vector3.Distance(world, off) < 0.002f && reach > 0.038f,
                      "profile: a hole off the bone fits the limb (r " + (hr * 100f).ToString("0.00") + " cm, centre " + (world * 100f).ToString() + " cm; on the bone it needs " + (reach * 100f).ToString("0.00") + ")");
            }
            {
                var (c, r) = PoseMath.Enclose(new[] { new System.Numerics.Vector2(0, 0), new System.Numerics.Vector2(2, 0), new System.Numerics.Vector2(1, 1), new System.Numerics.Vector2(1, 0.2f) });
                var (c3, r3) = PoseMath.Enclose(new[] { new System.Numerics.Vector2(0, 0), new System.Numerics.Vector2(2, 0), new System.Numerics.Vector2(1, 1.7320508f) });
                Check(Near(r, 1f, 1e-4f) && Vector2Near(c, new System.Numerics.Vector2(1, 0)) && Near(r3, 1.1547005f, 1e-4f) && Vector2Near(c3, new System.Numerics.Vector2(1, 0.5773503f)),
                      "enclosing circle: two far points, an equilateral triangle");
            }
            // labels from the nearest skin
            var lab = BodyMeasure.LabelByNearest(new[] { a + new Vector3(-0.1f, 0.045f, 0f), new Vector3(5f, 5f, 5f) }, skin);
            Check(lab[0] == Region.ForearmL && lab[1] == Region.None, "profile: clothes take the nearest skin's part");
            FreeTests();
        }

        /// <summary>A neck 6.5 cm up +y, radius 4 cm; her shoulders a cone sloping down from 2 cm above its base at 4 cm out; her
        /// jaw a ring 5-8 cm out at 89 % up the neck.</summary>
        private static void FreeTests()
        {
            Vector3 a = new Vector3(0f, 1.4f, 0f), b = new Vector3(0f, 1.465f, 0f);
            var lines = new SegLine[(int)Seg.Count];
            lines[(int)Seg.Neck] = new SegLine { A = a, B = b, Rot = Quaternion.Identity, Ok = true };
            var neck = Tube(a, b, 0.04f, 0.04f, Vector3.UnitX, Region.Neck, true);
            BakedMesh Annulus(float r0, float r1, Func<float, float> height, Region label)
            {
                var p = new List<Vector3>();
                const int rings = 40, sides = 48;
                for (int i = 0; i <= rings; i++)
                    for (int k = 0; k < sides; k++)
                    {
                        float r = r0 + (r1 - r0) * i / rings, th = 2f * MathF.PI * k / sides;
                        p.Add(a + new Vector3(r * MathF.Cos(th), height(r), r * MathF.Sin(th)));
                    }
                var t = new List<int>();
                for (int i = 0; i < rings; i++)
                    for (int k = 0; k < sides; k++)
                    {
                        int k1 = (k + 1) % sides, o = i * sides, o1 = (i + 1) * sides;
                        t.AddRange(new[] { o + k, o1 + k, o + k1, o + k1, o1 + k, o1 + k1 });
                    }
                var lab = new Region[p.Count];
                for (int i = 0; i < lab.Length; i++) lab[i] = label;
                return new BakedMesh { Name = label.ToString(), Skin = true, P = p.ToArray(), Tri = t.ToArray(), Label = lab };
            }
            var shoulders = Annulus(0.04f, 0.14f, r => 0.02f - 0.1f * (r - 0.04f), Region.Torso);
            var jaw = Annulus(0.05f, 0.08f, r => 0.058f, Region.Head);
            var body = BodyMeasure.Measure(lines, new List<BakedMesh> { neck, shoulders, jaw });
            bool ok = body.Free(Seg.Neck, 0.05f, 0.065f, out float from, out float to);
            Check(ok && Near(from, 0.019f / 0.065f, 0.02f) && Near(to, 0.89f, 0.01f),
                  "free: a ring 5-6.5 cm out clears her shoulders above " + from.ToString("0.000") + " (0.292 made) and her jaw below " + to.ToString("0.000") + " (0.892 made)");
            body.Free(Seg.Neck, 0.09f, 0.1f, out float from2, out float to2);
            Check(Near(from2, 0.015f / 0.065f, 0.02f) && to2 == 1.5f, "free: farther out her shoulders are lower (" + from2.ToString("0.000") + ", 0.231 made) and her jaw is not there");
            // one stray face of her torso high on the neck: two corners 5 cm out, one 12 cm out
            var stray = new BakedMesh { Name = "stray", Skin = true, P = new[] { a + new Vector3(0.05f, 0.04f, 0f), a + new Vector3(0.051f, 0.04f, 0.002f), a + new Vector3(0.12f, 0.04f, 0f) },
                                        Tri = new[] { 0, 1, 2 }, Label = new[] { Region.Torso, Region.Torso, Region.Torso } };
            var one = BodyMeasure.Measure(lines, new List<BakedMesh> { neck, stray });
            one.Free(Seg.Neck, 0.04f, 0.06f, out float from3, out _);
            Check(from3 < 0f, "free: a stray face does not count (" + from3.ToString("0.000") + ")");
            Check(!body.Free(Seg.ShinL, 0.03f, 0.05f, out _, out _), "free: an unmeasured segment says so");
        }

        // ------------------------------------------------------------------ check

        private static (Vector3[] P, int[] T) Box(Vector3 c, float h)
        {
            var p = new Vector3[8];
            for (int i = 0; i < 8; i++) p[i] = c + new Vector3((i & 1) == 0 ? -h : h, (i & 2) == 0 ? -h : h, (i & 4) == 0 ? -h : h);
            int[] t = { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
            return (p, t);
        }

        private static void CheckTests()
        {
            // her skin: a sphere of 5 cm, normals out
            var sp = new List<Vector3>();
            var sn = new List<Vector3>();
            for (int i = 0; i < 40; i++)
                for (int k = 0; k < 80; k++)
                {
                    float th = MathF.PI * (i + 0.5f) / 40, ph = 2f * MathF.PI * k / 80;
                    var n = new Vector3(MathF.Sin(th) * MathF.Cos(ph), MathF.Cos(th), MathF.Sin(th) * MathF.Sin(ph));
                    sp.Add(n * 0.05f);
                    sn.Add(n);
                }
            var lab = new Region[sp.Count];
            var skin = new SkinCloud(sp.ToArray(), sn.ToArray(), lab);
            // a 2 cm box whose centre sits 4 cm out: it reaches 1 cm into the sphere
            var (bp, bt) = Box(new Vector3(0.05f, 0f, 0f), 0.01f);
            var r = MeshCheck.Check(skin, SolidMesh.From("box", bp, bt));
            Check(r.Parity && r.SkinInside > 0 && r.IntoSkin > 0 && Near(r.Worst, 0.01f, 0.003f), "check: a box 1 cm into her skin reads about 1 cm (" + (r.Worst * 100f).ToString("0.00") + ")");
            // drawn double-sided (every face again, reversed): the same reading
            var dt = new List<int>(bt);
            for (int i = 0; i < bt.Length; i += 3) dt.AddRange(new[] { bt[i], bt[i + 2], bt[i + 1] });
            var dp = new List<Vector3>(bp);
            dp.AddRange(bp);
            for (int i = bt.Length; i < dt.Count; i++) dt[i] += 8;
            var dm = SolidMesh.From("double", dp.ToArray(), dt.ToArray());
            var r2 = MeshCheck.Check(skin, dm);
            Check(dm.Dropped == 12 && dm.Closed && Near(r2.Worst, r.Worst, 1e-4f), "check: a double-sided copy reads the same (" + dm.Dropped + " faces dropped)");
            // wound inside out: parity does not care
            var it = (int[])bt.Clone();
            for (int i = 0; i < it.Length; i += 3) (it[i + 1], it[i + 2]) = (it[i + 2], it[i + 1]);
            Check(Near(MeshCheck.Check(skin, SolidMesh.From("inside out", bp, it)).SkinInsideDepth, r.SkinInsideDepth, 1e-4f), "check: inside out reads the same");
            // clear of her skin
            var (fp, ft) = Box(new Vector3(0.09f, 0f, 0f), 0.01f);
            Check(MeshCheck.Check(skin, SolidMesh.From("clear", fp, ft)).Worst == 0f, "check: a box clear of her reads 0");
            Check(MeshCheck.RayHits(Vector3.Zero, Vector3.UnitX, new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(1, 0, 1)), "check: ray hits a face in front");
        }

        // ------------------------------------------------------------------ collisions (phase 3)

        private static void ContactTests()
        {
            // segment distance: parallel, crossing, past the ends
            float d = Contact.SegSeg(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0.1f, 0), new Vector3(1, 0.1f, 0), out _, out _);
            Check(Near(d, 0.1f), "contact: parallel segments 0.1 apart");
            d = Contact.SegSeg(new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(0, -1, 0.05f), new Vector3(0, 1, 0.05f), out float s, out float t);
            Check(Near(d, 0.05f) && Near(s, 0.5f) && Near(t, 0.5f), "contact: crossing segments meet in their middles");
            d = Contact.SegSeg(new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(2, 0, 0), new Vector3(3, 0, 0), out s, out t);
            Check(Near(d, 1f) && Near(s, 1f) && Near(t, 0f), "contact: in line, end to start");
            // depth of capsules and planes
            var a = new Capsule(new Vector3(0, 0, 0), new Vector3(1, 0, 0), 0.03f, 0.03f, Part.ForearmL);
            var b = new Capsule(new Vector3(0.5f, 0.05f, -1), new Vector3(0.5f, 0.05f, 1), 0.04f, 0.04f, Part.Obstacle);
            Check(Near(Contact.Depth(a, b), 0.02f), "contact: capsules 5 cm apart with radii 3 + 4 overlap 2 cm");
            var tap = new Capsule(new Vector3(0, 0, 0), new Vector3(1, 0, 0), 0.01f, 0.05f, Part.ForearmL);
            Check(Near(Contact.Depth(tap, b), 0.03f + 0.04f - 0.05f), "contact: a tapered capsule's radius at the closest point");
            Check(Near(Contact.Depth(a, new Vector3(0, -0.02f, 0), Vector3.UnitY), 0.01f), "contact: 1 cm behind a floor 2 cm below");
            // a slab: three capsules side by side
            var shape = new EndShape { Axis = Vector3.UnitX, Width = Vector3.UnitZ, From = 0f, To = 0.18f, HalfWidth = 0.04f, HalfThick = 0.015f };
            var slab = new List<Capsule>();
            Contact.Slab(shape, Vector3.Zero, Quaternion.Identity, Part.HandL, slab);
            Check(slab.Count == 3 && Near(slab[1].A.Z, 0.025f) && Near(slab[2].A.Z, -0.025f) && Near(slab[0].A.X, 0.015f) && Near(slab[0].B.X, 0.165f),
                  "contact: a hand slab is three capsules 2.5 cm either side, capped inside its length");

            // the solver: a hand pointing at another hand turns away; a clear one does not move
            var hand = new EndShape { Axis = Vector3.UnitY, Width = Vector3.UnitX, From = 0f, To = 0.17f, HalfWidth = 0.04f, HalfThick = 0.014f };
            ContactLimb Arm(Vector3 wrist) => new ContactLimb
            {
                Limb = 0, Root = wrist + new Vector3(0, 0.47f, 0), Mid = wrist + new Vector3(0, 0.23f, 0), End = wrist, EndRot = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI),
                UpperRA = 0.04f, UpperRB = 0.035f, LowerRA = 0.03f, LowerRB = 0.025f, Shape = hand, CanSwivel = false, CanTurn = true, EndFollows = true,
            };
            var other = new List<Capsule>();
            Contact.Slab(hand, new Vector3(0.0f, -0.30f, 0.0f), Quaternion.Identity, Part.HandR, other); // the other hand below, fingertips into this one's
            var m = ContactSolver.Solve(Arm(Vector3.Zero), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            Check(m.Before > 0.01f && m.After <= 0f && m.TurnRad > 0f && m.TurnRad <= 35f * PoseMath.ToRad + 1e-4f,
                  "contact: the hand turns " + (m.TurnRad * PoseMath.ToDeg).ToString("0") + " deg to clear the other (" + (m.Before * 100f).ToString("0.0") + " cm before, " + (m.After * 100f).ToString("0.0") + " after)");
            var far = ContactSolver.Solve(Arm(new Vector3(0.5f, 0, 0)), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            Check(!far.Changed && far.Before <= 0f, "contact: a hand clear of everything stays");
            var again = ContactSolver.Solve(Arm(Vector3.Zero), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            Check(again.TurnRad == m.TurnRad && again.Turn == m.Turn, "contact: the same goals give the same move");
            var cache = new ContactCache();
            cache.Solve(Arm(Vector3.Zero), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            var cached = cache.Solve(Arm(Vector3.Zero), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            cache.Solve(Arm(new Vector3(0.01f, 0f, 0f)), other, null, 0.004f, 0f, 35f * PoseMath.ToRad);
            Check(cache.Hits == 1 && cache.Misses == 2 && cached.Turn == m.Turn, "contact: a held pose is searched once, again when it moves");
            // swivel: a bar just behind the elbow; the elbow swings forward off it
            var bar = new List<Capsule> { new Capsule(new Vector3(0f, 0.3f, -0.03f), new Vector3(0.2f, 0.3f, -0.03f), 0.02f, 0.02f, Part.Obstacle) };
            var bent = new ContactLimb
            {
                Limb = 0, Root = new Vector3(0, 0.5f, 0), Mid = new Vector3(0.1f, 0.3f, 0), End = new Vector3(0, 0.08f, 0), EndRot = Quaternion.Identity,
                UpperRA = 0.035f, UpperRB = 0.03f, LowerRA = 0.03f, LowerRB = 0.025f, Shape = hand, CanSwivel = true, CanTurn = false, EndFollows = true,
            };
            var sw = ContactSolver.Solve(bent, bar, null, 0.004f, 40f * PoseMath.ToRad, 0f);
            Check(sw.Before > 0f && sw.After <= 0f && Math.Abs(sw.Swivel) > 0f, "contact: the elbow swivels " + (sw.Swivel * PoseMath.ToDeg).ToString("0") + " deg off a bar (" + (sw.Before * 100f).ToString("0.0") + " -> " + (sw.After * 100f).ToString("0.0") + " cm)");
            var sol = new LimbSolution { Changed = true, Mid = bent.Mid, End = bent.End, RootRot = Quaternion.Identity, MidRot = Quaternion.Identity, EndRot = Quaternion.Identity };
            ContactSolver.Apply(ref sol, bent.Root, sw, true);
            Check(Near(sol.End, bent.End) && Near(Vector3.Distance(sol.Mid, bent.Root), Vector3.Distance(bent.Mid, bent.Root)), "contact: a swivel keeps the hand and the upper arm's length");

            // measured shapes: a hand-shaped box 18 x 8 x 3 cm along the bone's +y, 1 cm off it towards +z
            var pts = new List<Vector3>();
            for (int i = 0; i <= 18; i++)
                for (int k = 0; k <= 8; k++)
                    for (int j = 0; j <= 3; j++)
                        pts.Add(new Vector3(-0.04f + 0.01f * k, 0.01f * i, 0.01f + (-0.015f + 0.01f * j)));
            var tri = new List<int>();
            for (int i = 0; i + 2 < pts.Count; i += 3) tri.AddRange(new[] { i, i + 1, i + 2 });
            var lab = new Region[pts.Count];
            for (int i = 0; i < lab.Length; i++) lab[i] = Region.HandL;
            var mesh = new BakedMesh { Name = "hand", Skin = true, P = pts.ToArray(), Tri = tri.ToArray(), Label = lab };
            var ends = new SegLine[4];
            ends[0] = new SegLine { A = Vector3.Zero, B = new Vector3(0, 0.09f, 0), Rot = Quaternion.Identity, Ok = true };
            var body = BodyMeasure.Measure(new SegLine[(int)Seg.Count], new List<BakedMesh> { mesh }, ends);
            var e = body.Ends[0];
            Check(e.Measured && Near(e.From, 0.005f, 0.006f) && Near(e.To, 0.175f, 0.006f) && Near(Math.Abs(e.Width.X), 1f, 0.01f) && Near(e.HalfWidth, 0.04f, 0.005f)
                  && Near(e.HalfThick, 0.015f, 0.004f) && Near(e.Centre.Z, 0.01f, 0.002f),
                  "contact: a hand measured " + (e.From * 100f).ToString("0.0") + "-" + (e.To * 100f).ToString("0.0") + " cm long, " + (e.HalfWidth * 200f).ToString("0.0") + " x " + (e.HalfThick * 200f).ToString("0.0")
                  + " cm, 1 cm off the bone (18 x 8 x 3 made)");
            Check(!body.Ends[1].Measured, "contact: an end without skin keeps the estimate");
            // typical radius of a round tube
            Vector3 ta = new Vector3(0, 1, 0), tb = new Vector3(0.25f, 1, 0);
            var lines = new SegLine[(int)Seg.Count];
            lines[(int)Seg.ForearmL] = new SegLine { A = ta, B = tb, Rot = Quaternion.Identity, Ok = true };
            var tube = BodyMeasure.Measure(lines, new List<BakedMesh> { Tube(ta, tb, 0.03f, 0.03f, Vector3.UnitY, Region.ForearmL, true) });
            Check(Near(tube.Typical(Seg.ForearmL, 0.5f), 0.03f, 0.002f) && tube.Typical(Seg.ShinL, 0.5f) == 0f, "contact: a round tube's typical reach is its radius; unmeasured reads 0");
        }
    }
}
