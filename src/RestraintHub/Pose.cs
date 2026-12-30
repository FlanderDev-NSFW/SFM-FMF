using System;
using System.Collections.Generic;
using UnityEngine;

namespace RestraintHub
{
    /// <summary>(2.8) A body segment <see cref="Hub.Body"/> measures, from its start joint (0) to its end joint (1).</summary>
    public enum Segment
    {
        /// <summary>Neck joint to head joint.</summary>
        Neck = 0,
        /// <summary>Shoulder to elbow.</summary>
        UpperArmL = 1, UpperArmR = 2,
        /// <summary>Elbow to wrist.</summary>
        ForearmL = 3, ForearmR = 4,
        /// <summary>Hip to knee.</summary>
        ThighL = 5, ThighR = 6,
        /// <summary>Knee to ankle.</summary>
        ShinL = 7, ShinR = 8,
    }

    /// <summary>(2.8) A limb FMF Pose can hold (her left and right).</summary>
    public enum Limb { ArmL = 0, ArmR = 1, LegL = 2, LegR = 3 }

    /// <summary>(2.8) What a <see cref="LimbGoal"/> asks.</summary>
    public enum LimbGoalKind
    {
        /// <summary>Nothing: the limb keeps its animation (unless another request holds it).</summary>
        None = 0,
        /// <summary>A point of the lower segment (<see cref="LimbGoal.Along"/>; 1 = wrist or ankle) goes to
        /// <see cref="LimbGoal.Target"/>.</summary>
        Point = 1,
        /// <summary>The lower segment passes through a ring (a cuff on a bar), as upright to its axis as the limb allows.</summary>
        Ring = 2,
    }

    /// <summary>(2.8) The hand or foot at the end of a held limb.</summary>
    public enum LimbEnd
    {
        /// <summary>Moves with the forearm or shin, as animated relative to it.</summary>
        Keep = 0,
        /// <summary>Keeps the rotation the animation gave it in the world (feet stay flat on the floor).</summary>
        World = 1,
        /// <summary>In line with the forearm or shin.</summary>
        Straight = 2,
    }

    /// <summary>
    /// (2.8) One limb's goal in a <see cref="PoseRequest"/>, in world coordinates of this frame (set them in
    /// <see cref="PoseRequest.Update"/>). FMF solves the limb with its joint limits and moves its three bones; the bones keep
    /// the animation's twist about the limb's plane, so a pose keeps its style.
    /// </summary>
    public sealed class LimbGoal
    {
        public LimbGoalKind Kind;

        /// <summary>Point: where the point <see cref="Along"/> of the lower segment goes.</summary>
        public Vector3 Target;

        /// <summary>Ring: its centre and axis (pointing to the hand or foot) as placed, before it swivels.</summary>
        public Vector3 RingCentre, RingAxis = Vector3.up;

        /// <summary>Ring: the point it swivels about to follow the limb (a cuff's joint on its bar; its centre if it turns in
        /// place) and how far it may turn (degrees; 0 = fixed). <see cref="PoseReport.RingTurn"/> says how it turned.</summary>
        public Vector3 RingPivot;
        public float RingSwivelDeg;

        /// <summary>Where on the lower segment the goal holds (0 = elbow or knee, 1 = wrist or ankle). A ring may slide from
        /// <see cref="AlongMin"/> to <see cref="AlongMax"/> and prefers <see cref="Along"/>; a point uses <see cref="Along"/>.</summary>
        public float Along = 1f, AlongMin = 1f, AlongMax = 1f;

        /// <summary>Ring: how much sliding one segment length away from <see cref="Along"/> costs against uprightness (the
        /// cosine of the angle to the axis). Default 0.3 (the Yoke's).</summary>
        public float AlongWeight = 0.3f;

        /// <summary>The direction the elbow or knee should point (world); zero = where it points now.</summary>
        public Vector3 Bend;

        /// <summary>Point goals: how far FMF may turn the elbow or knee away from <see cref="Bend"/> to keep the joints in their
        /// ranges (degrees; default 90). 0: exactly towards <see cref="Bend"/> (a cuff on the upper arm holds the elbow).</summary>
        public float BendFreedomDeg = 90f;

        /// <summary>The limb takes part in <see cref="PoseRequest.Collide"/> (default). Off for a limb meant to be where nothing
        /// else may be (feet inside a wall's tubes).</summary>
        public bool Collide = true;

        public LimbEnd End = LimbEnd.Keep;

        /// <summary>Point goal.</summary>
        public void Point(Vector3 target, float along = 1f)
        {
            Kind = LimbGoalKind.Point;
            Target = target;
            Along = AlongMin = AlongMax = along;
        }

        /// <summary>Ring goal: the lower segment through the ring at <paramref name="centre"/> (axis towards the hand or foot),
        /// anywhere from <paramref name="alongMin"/> to <paramref name="alongMax"/>, preferring <paramref name="along"/>; the ring
        /// swivels about <paramref name="pivot"/> up to <paramref name="swivelDeg"/>.</summary>
        public void Ring(Vector3 centre, Vector3 axis, float alongMin, float alongMax, float along, Vector3 pivot, float swivelDeg)
        {
            Kind = LimbGoalKind.Ring;
            RingCentre = centre;
            RingAxis = axis;
            AlongMin = alongMin;
            AlongMax = alongMax;
            Along = along;
            RingPivot = pivot;
            RingSwivelDeg = swivelDeg;
        }

        public void Clear() => Kind = LimbGoalKind.None;
    }

    /// <summary>(2.8) Two limbs' points held a distance apart (a spreader bar between the ankles), in
    /// <see cref="PoseRequest.Spread"/>.</summary>
    public sealed class SpreadGoal
    {
        public bool On;
        /// <summary>From limb A to limb B (default: right leg to left leg).</summary>
        public Limb A = Limb.LegR, B = Limb.LegL;
        /// <summary>The points sit this far up each lower segment from its end (metres; a cuff above the ankle).</summary>
        public float FromEnd;
        /// <summary>Metres between the two points.</summary>
        public float Distance;
        /// <summary>The A to B direction to keep to (world; for the legs: minus her right), and how far the line may turn from it
        /// (degrees): a stride stays a stride, crossed or closed legs open.</summary>
        public Vector3 Across = Vector3.left;
        public float MaxAngleDeg = 30f;
        /// <summary>The hands or feet at the ends (default <see cref="LimbEnd.World"/>: the feet stay flat as animated).</summary>
        public LimbEnd End = LimbEnd.World;
    }

    /// <summary>(2.8) What FMF starts each bone it moves from (<see cref="PoseRequest.Reference"/>).</summary>
    public enum PoseReference
    {
        /// <summary>Her animation this frame: walking, crawling or idle motion carries through (each bone's twist about its
        /// limb's plane, the hands, fingers and shoulders as animated).</summary>
        Animation = 0,
        /// <summary>Her rest pose (the model's bind pose): every bone of the parts the request holds is set from it - the spine's
        /// twist, the shoulders, wrists, fingers and toes included - so the same goals give the same pose whatever she did
        /// before. Falls back to <see cref="Animation"/> when her rest pose cannot be read (<see cref="Hub.Body.HasRest"/>).</summary>
        Rest = 1,
    }

    /// <summary>
    /// (2.8) Her hips, spine and head, in <see cref="PoseRequest.Torso"/> (world, this frame). FMF places the hips bone at
    /// <see cref="Hips"/>, turns it so her spine leaves it along <see cref="HipsUp"/> and her hip joints' line lies along
    /// <see cref="Right"/>, then aims the spine bone at <see cref="Chest"/>, the chest at <see cref="Neck"/> and the neck at
    /// <see cref="Head"/>. Torso requests are solved first each frame, then the legs, then the arms (whose shoulders it moved).
    /// </summary>
    public sealed class TorsoGoal
    {
        public bool On;
        /// <summary>The hips bone.</summary>
        public Vector3 Hips;
        /// <summary>The direction from the hips to her spine's next joints; zero: towards <see cref="Chest"/> (else
        /// <see cref="Neck"/>).</summary>
        public Vector3 HipsUp;
        /// <summary>Her right: the line from her left hip joint to her right one is turned onto it (as near as the spine's
        /// direction allows).</summary>
        public Vector3 Right = Vector3.right;
        /// <summary>The chest bone's joint (where the chest bone starts); zero: FMF bends her spine itself between the hips and
        /// the neck, towards <see cref="Arch"/>.</summary>
        public Vector3 Chest;
        /// <summary>The neck joint.</summary>
        public Vector3 Neck;
        /// <summary>The head joint; zero: the head keeps its reference (<see cref="PoseRequest.Reference"/>) to the neck.</summary>
        public Vector3 Head;
        /// <summary>Which way her spine bows when <see cref="Chest"/> is zero (zero: as the reference bends it).</summary>
        public Vector3 Arch;

        /// <summary>All joints at once (<paramref name="head"/> may be zero).</summary>
        public void Set(Vector3 hips, Vector3 right, Vector3 chest, Vector3 neck, Vector3 head)
        {
            On = true;
            Hips = hips;
            Right = right;
            Chest = chest;
            Neck = neck;
            Head = head;
        }

        public void Clear() => On = false;
    }

    /// <summary>
    /// (2.8) Shapes her limbs keep clear of when <see cref="PoseRequest.Collide"/> is on (world, this frame): planes (the floor, a
    /// wall) and bars (a rod, a post, a cuff's body), set in <see cref="PoseRequest.Update"/>.
    /// </summary>
    public sealed class PoseObstacles
    {
        internal readonly List<(Vector3 A, Vector3 B, float R)> Bars = new List<(Vector3, Vector3, float)>();
        internal readonly List<(Vector3 P, Vector3 N)> Planes = new List<(Vector3, Vector3)>();

        public void Clear()
        {
            Bars.Clear();
            Planes.Clear();
        }

        /// <summary>Her limbs stay on the side <paramref name="normal"/> points to.</summary>
        public void Plane(Vector3 point, Vector3 normal)
        {
            if (normal.sqrMagnitude > 1e-12f) Planes.Add((point, normal.normalized));
        }

        /// <summary>A rod from <paramref name="a"/> to <paramref name="b"/> of <paramref name="radius"/> metres.</summary>
        public void Bar(Vector3 a, Vector3 b, float radius) => Bars.Add((a, b, Mathf.Max(0f, radius)));

        public int Count => Bars.Count + Planes.Count;
    }

    /// <summary>(2.8) What FMF did with a <see cref="PoseRequest"/> in its last solve (or in <see cref="Hub.TryPose"/>).</summary>
    public sealed class PoseReport
    {
        internal readonly float[] MissM = new float[4], AlongF = new float[4], TiltD = new float[4], AxisD = new float[4], BendD = new float[4];
        internal readonly Quaternion[] Turn = { Quaternion.identity, Quaternion.identity, Quaternion.identity, Quaternion.identity };
        internal readonly Vector3[] MidP = new Vector3[4], EndP = new Vector3[4];
        internal readonly bool[] HeldB = new bool[4];

        /// <summary>The frame it was solved in (<c>Time.frameCount</c>).</summary>
        public int Frame { get; internal set; }

        /// <summary>This request held the limb (it asked and no request of higher priority did).</summary>
        public bool Held(Limb l) => HeldB[(int)l];

        /// <summary>Metres the limb's goal was missed by (0 = reached; out of reach: the rest).</summary>
        public float Miss(Limb l) => MissM[(int)l];

        /// <summary>Where the ring sits on the lower segment (0 = elbow or knee, 1 = wrist or ankle).</summary>
        public float Along(Limb l) => AlongF[(int)l];

        /// <summary>How the ring swivelled about its pivot (world; identity = as placed).</summary>
        public Quaternion RingTurn(Limb l) => Turn[(int)l];

        /// <summary>The lower segment's angle to the swivelled ring's axis (degrees; 0 unless the ring is at its limit).</summary>
        public float RingTiltDeg(Limb l) => TiltD[(int)l];

        /// <summary>The lower segment's angle to the ring's axis as placed (degrees).</summary>
        public float AxisDeg(Limb l) => AxisD[(int)l];

        /// <summary>The elbow's or knee's bend (degrees; 0 = straight).</summary>
        public float BendDeg(Limb l) => BendD[(int)l];

        /// <summary>Where the elbow or knee and the wrist or ankle were put (world, this frame).</summary>
        public Vector3 Middle(Limb l) => MidP[(int)l];
        public Vector3 End(Limb l) => EndP[(int)l];

        /// <summary>Metres her hips were lowered so the legs reach (0 = not).</summary>
        public float HipDrop { get; internal set; }

        /// <summary>Spread: the points' distance as animated (along <see cref="SpreadGoal.Across"/>) and after.</summary>
        public float SpreadBefore { get; internal set; }
        public float SpreadAfter { get; internal set; }

        /// <summary>Joints at or past their range, e.g. <c>"elbow L 152 (max 150)"</c>; empty when none.</summary>
        public string Limits { get; internal set; } = "";

        /// <summary>The joint angles of the held limbs (diagnostics).</summary>
        public string Angles { get; internal set; } = "";

        /// <summary>Milliseconds the solve took (this request's share of the frame).</summary>
        public float SolveMs { get; internal set; }

        /// <summary>Torso: how far the neck and head joints are from their goals (metres; the bones keep their lengths).</summary>
        public float TorsoMiss { get; internal set; }

        /// <summary>How far she is drawn in the solved pose: 0 = still as she was when a pose started or stopped, 1 = fully
        /// (<see cref="PoseRequest.BlendInSeconds"/>). Parts that follow her bones may wait for 1.</summary>
        public float Blend { get; internal set; } = 1f;

        /// <summary>The restraint's model is shown (<see cref="PoseRequest.ShowModelWhenPosed"/>: once she is in the pose).</summary>
        public bool ModelShown { get; internal set; } = true;

        /// <summary>Collide: the deepest overlap left between her held limbs and her other parts or the obstacles (metres, by
        /// FMF's capsule shapes; 0 = clear), and between which (e.g. <c>"hand L / hand R"</c>; empty when clear).</summary>
        public float Overlap { get; internal set; }
        public string OverlapAt { get; internal set; } = "";

        /// <summary>Collide: what was moved to keep clear (e.g. <c>"hand L turned 14"</c>; empty when nothing).</summary>
        public string Moved { get; internal set; } = "";

        public override string ToString() => Hub.Describe(this);
    }

    /// <summary>
    /// (2.8) A pose FMF holds her in while it runs: the limbs' goals (<see cref="Goal"/>, <see cref="Spread"/>), set every frame
    /// in <see cref="Update"/>. FMF solves all running requests once per frame after her animation: two requests on the same
    /// limb go by <see cref="Priority"/> (equal: the one started last). It also handles the bone lengths the game draws with
    /// (they change after <c>LateUpdate</c>), and on each start checks the restraint's <see cref="Model"/> against her skin
    /// (an <c>[SFM-ACCEPT] pose:</c> line in the log).
    /// <code>
    /// var pose = new PoseRequest("Yoke") { Model = () => rig.Root, Update = r => {
    ///     r.Goal(Limb.ArmL).Ring(cuffL, up, 0.55f, 0.9f, 0.88f, jointL, 70f);
    ///     r.Goal(Limb.ArmR).Ring(cuffR, up, 0.55f, 0.9f, 0.88f, jointR, 70f); } };
    /// Hub.Pose(pose);   // ... Hub.Unpose(pose) when it comes off
    /// </code>
    /// </summary>
    public sealed class PoseRequest
    {
        private readonly LimbGoal[] _goals = { new LimbGoal(), new LimbGoal(), new LimbGoal(), new LimbGoal() };

        public PoseRequest(string id) { Id = id ?? "pose"; }

        /// <summary>Names it in logs and reports (your restraint's id).</summary>
        public readonly string Id;

        /// <summary>Called every frame while it runs, after her animation and before the solve: set this frame's goals from her
        /// bones as they are now (in a request that holds legs and lowers her hips, an arm-only request's Update runs after the
        /// hips came down). Must not throw: a throw stops the request.</summary>
        public Action<PoseRequest> Update;

        /// <summary>Higher holds a limb another running request also asks for.</summary>
        public int Priority;

        /// <summary>A limb's goal (<see cref="LimbGoalKind.None"/> = not held by this request).</summary>
        public LimbGoal Goal(Limb limb) => _goals[(int)limb];

        /// <summary>Two limbs' points held a distance apart (a spreader bar); off by default.</summary>
        public readonly SpreadGoal Spread = new SpreadGoal();

        /// <summary>When a leg goal is out of reach, lower her hips (along her up) just enough, so the knees bend instead of the
        /// feet lifting.</summary>
        public bool LowerHips;

        /// <summary>The restraint's model (its MeshFilters and SkinnedMeshRenderers below it), checked against her skin a moment
        /// after the start. Null, or returning null: no check.</summary>
        public Func<Transform> Model;

        /// <summary>What each moved bone starts from: her animation (default) or her rest pose (the same pose whatever she did
        /// before; whole-body restraints).</summary>
        public PoseReference Reference;

        /// <summary>Her hips, spine and head; off by default.</summary>
        public readonly TorsoGoal Torso = new TorsoGoal();

        /// <summary>Called every frame after her torso and legs are posed and before her arms are solved: the arm goals for where
        /// her shoulders are now (read her bones - they are posed). Null: the arms use the goals <see cref="Update"/> set.</summary>
        public Action<PoseRequest> UpdateArms;

        /// <summary>Keep her held limbs clear of each other, of her other limbs and of <see cref="Obstacles"/>: FMF turns hands
        /// and feet (up to <see cref="MaxTurnDeg"/>) and swivels limbs with point goals about the line from the shoulder or
        /// hip to the goal (up to <see cref="MaxSwivelDeg"/>). Off by default.</summary>
        public bool Collide;
        public float MaxTurnDeg = 35f, MaxSwivelDeg = 25f;
        /// <summary>The gap kept (metres).</summary>
        public float Margin = 0.004f;
        public readonly PoseObstacles Obstacles = new PoseObstacles();

        /// <summary>How long FMF takes to ease her from the pose she is in into this one when it starts, and back to her animation
        /// when it stops (seconds, eased in and out; 0 = at once). Negative: FMF's settings <c>Pose.BlendInSeconds</c> /
        /// <c>Pose.BlendOutSeconds</c>. <see cref="PoseReport.Blend"/> says how far in she is.</summary>
        public float BlendInSeconds = -1f, BlendOutSeconds = -1f;

        /// <summary>Hide the renderers under <see cref="Model"/> while she moves into the pose, and show them once she is in it
        /// (default): the restraint appears on her rather than waiting in the air for her limbs. <see cref="PoseReport.ModelShown"/>
        /// says when it is shown (e.g. to hide a placed, empty copy only then).</summary>
        public bool ShowModelWhenPosed = true;

        /// <summary>The last solve (null before the first).</summary>
        public PoseReport Report { get; internal set; }

        /// <summary>FMF is holding it (between <see cref="Hub.Pose"/> and <see cref="Hub.Unpose"/>).</summary>
        public bool Running => Backend.Pose != null && Backend.Pose.Running(this);

        internal LimbGoal GoalAt(int i) => _goals[i];
    }

    public static partial class Hub
    {
        /// <summary>
        /// (2.8) Her body as FMF measured it: segment lengths, and how far her outline (skin, and clothes worn over it) reaches
        /// from the bone line, from her baked meshes - for sizing cuffs, collars and sleeves to her. Measured when first asked,
        /// again when her clothes or body settings change and after a pose request starts. Before the first measurement every size
        /// is 0 (<see cref="Measured"/> false): keep your own estimate then.
        /// </summary>
        public static class Body
        {
            /// <summary>She has been measured (there is a player and her meshes could be baked).</summary>
            public static bool Measured => Backend.Pose != null && Backend.Pose.Measured;

            /// <summary>Changes whenever a new measurement replaces the sizes: refit when it changes.</summary>
            public static int Version => Backend.Pose?.Version ?? 0;

            /// <summary>The segment's length now (metres; 0 without a player).</summary>
            public static float Length(Segment s) => Backend.Pose?.Length(s) ?? 0f;

            /// <summary>The point <paramref name="along"/> of the segment's bone line, now (world).</summary>
            public static Vector3 Point(Segment s, float along) => Backend.Pose?.Point(s, along) ?? Vector3.zero;

            /// <summary>How far her outline reaches from the segment's bone line over [<paramref name="from"/>,
            /// <paramref name="to"/>] of its length (0 = start joint, 1 = end joint): the hole a round cuff centred on the bone
            /// needs to clear her (metres; add your clearance). <paramref name="clothes"/>: count clothes worn over the skin there
            /// (cloth farther than 3 cm out hangs loose and is not counted). 0 = not measured.</summary>
            public static float Radius(Segment s, float from, float to, bool clothes = true) => Backend.Pose?.Radius(s, from, to, !clothes) ?? 0f;

            /// <summary><see cref="Radius(Segment, float, float, bool)"/> at one place.</summary>
            public static float Radius(Segment s, float along) => Radius(s, along, along);

            /// <summary>The smallest oval centred on the bone line that clears her outline over [<paramref name="from"/>,
            /// <paramref name="to"/>], its axes along <paramref name="across"/> (world; its part along the segment is dropped)
            /// and square to it: half-widths (metres). False when not measured.</summary>
            /// <summary>The smallest round hole that clears her outline over [<paramref name="from"/>, <paramref name="to"/>] when
            /// its centre may sit off the bone line (2.8): <paramref name="offset"/> = from the bone line to the hole's centre (world,
            /// as the segment is turned now: ask again when it moves - the answer is kept, so every frame is fine),
            /// <paramref name="radius"/> its radius (metres; add your clearance). False when not measured.</summary>
            public static bool Hole(Segment s, float from, float to, out Vector3 offset, out float radius, bool clothes = true)
            {
                offset = Vector3.zero;
                radius = 0f;
                return Backend.Pose != null && Backend.Pose.Hole(s, from, to, !clothes, out offset, out radius);
            }

            public static bool Oval(Segment s, float from, float to, Vector3 across, out float half, out float halfOther, bool clothes = true)
            {
                half = halfOther = 0f;
                return Backend.Pose != null && Backend.Pose.Oval(s, from, to, across, !clothes, out half, out halfOther);
            }

            /// <summary>
            /// Where along the segment a ring reaching from <paramref name="inner"/> to <paramref name="outer"/> metres from the
            /// bone line (its hole and its outside) sits clear of her neighbouring parts (2.8): <paramref name="from"/> = how far the
            /// part the segment starts from comes up it (her shoulders on the neck, her upper arm over the elbow, her thigh over the
            /// knee), <paramref name="to"/> = where the part it ends in begins (her jaw, her hand, her foot). Fractions of the
            /// segment's length; -0.5 / 1.5 when nothing of hers is there. A ring's edges belong between them: centre at least its
            /// half height above <paramref name="from"/>. Not measured for the upper arm's and thigh's start (her torso there moves
            /// with the pose). Skin only, as measured; false when not measured.
            /// </summary>
            public static bool Free(Segment s, float inner, float outer, out float from, out float to)
            {
                from = -0.5f;
                to = 1.5f;
                return Backend.Pose != null && Backend.Pose.Free(s, inner, outer, out from, out to);
            }

            /// <summary>Measure her again soon (the next frame).</summary>
            public static void Remeasure() => Backend.Pose?.Remeasure();

            /// <summary>Her rest pose (the model's bind pose) could be read: <see cref="PoseReference.Rest"/> works.</summary>
            public static bool HasRest => Backend.Pose != null && Backend.Pose.HasRest;

            /// <summary>Where <paramref name="t"/> (one of her bones, or anything under her hips) would be if every bone between her
            /// hips and it were in its rest relation, her hips as now (world): measure her proportions this way and they do not
            /// depend on what she is doing. Its position now without a rest pose (or when it is not under her hips).</summary>
            public static Vector3 RestPoint(Transform t) => t == null ? Vector3.zero : Backend.Pose != null ? Backend.Pose.RestPoint(t) : t.position;

            /// <summary>One line: when she was measured, from which meshes, the main sizes.</summary>
            public static string Describe() => Backend.Pose?.Describe() ?? "FMF is not running";
        }

        /// <summary>(2.8) Start holding her in <paramref name="request"/> (from the next solve). Null when running, else why not.</summary>
        public static string Pose(PoseRequest request)
        {
            if (request == null) return "no request";
            return Backend.Pose == null ? "FMF is not running" : Backend.Pose.Start(request);
        }

        /// <summary>(2.8) Stop holding her in <paramref name="request"/>: the limbs go back to the animation from the next frame.
        /// False when it was not running.</summary>
        public static bool Unpose(PoseRequest request) => request != null && Backend.Pose != null && Backend.Pose.Stop(request);

        /// <summary>(2.8) Solve <paramref name="request"/>'s goals as they are set now, on her bones as they are now, without moving
        /// anything (it need not run; its <see cref="PoseRequest.Update"/> is not called): will a width reach, how far would a
        /// ring tilt. Null without FMF or a player.</summary>
        public static PoseReport TryPose(PoseRequest request) => request == null ? null : Backend.Pose?.Try(request);

        internal static string Describe(PoseReport r)
        {
            if (r == null) return "-";
            var sb = new System.Text.StringBuilder();
            string F(float v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < 4; i++)
            {
                if (!r.HeldB[i]) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append((Limb)i).Append(": miss ").Append(F(r.MissM[i])).Append(" along ").Append(F(r.AlongF[i])).Append(" bend ").Append(r.BendD[i].ToString("0", System.Globalization.CultureInfo.InvariantCulture));
                if (r.TiltD[i] > 0.05f) sb.Append(" ring tilt ").Append(r.TiltD[i].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (r.HipDrop > 0f) sb.Append("; hips lowered ").Append(F(r.HipDrop));
            if (r.TorsoMiss > 0f) sb.Append("; torso miss ").Append(F(r.TorsoMiss));
            if (r.Blend < 1f) sb.Append("; blending in ").Append(F(r.Blend));
            if (r.Moved.Length > 0) sb.Append("; moved: ").Append(r.Moved);
            if (r.OverlapAt.Length > 0) sb.Append("; overlap ").Append(F(r.Overlap)).Append(" (").Append(r.OverlapAt).Append(')');
            sb.Append("; limits ").Append(r.Limits.Length == 0 ? "none" : r.Limits);
            sb.Append("; ").Append(r.SolveMs.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append(" ms");
            return sb.ToString();
        }
    }

    /// <summary>What FMF implements for FMF Pose (it sets <see cref="Backend.Pose"/> in its Load).</summary>
    internal interface IPoseBackend
    {
        bool Measured { get; }
        int Version { get; }
        float Length(Segment s);
        Vector3 Point(Segment s, float along);
        float Radius(Segment s, float from, float to, bool skinOnly);
        bool Oval(Segment s, float from, float to, Vector3 across, bool skinOnly, out float half, out float halfOther);
        bool Hole(Segment s, float from, float to, bool skinOnly, out Vector3 offset, out float radius);
        bool Free(Segment s, float inner, float outer, out float from, out float to);
        void Remeasure();
        bool HasRest { get; }
        Vector3 RestPoint(Transform t);
        string Describe();
        string Start(PoseRequest r);
        bool Stop(PoseRequest r);
        bool Running(PoseRequest r);
        PoseReport Try(PoseRequest r);
    }
}
