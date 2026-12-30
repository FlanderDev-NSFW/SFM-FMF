using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using FMF.Logic.Pose;
using RestraintHub;
using UnityEngine;
using NV = System.Numerics.Vector3;

namespace FMF.Pose
{
    /// <summary>
    /// FMF Pose (FMF 1.1, RestraintHub 2.8): her body model (<see cref="Hub.Body"/>) and the pose requests restraints hold her in
    /// (<see cref="Hub.Pose"/>). Every frame after her animation (LateUpdate) it calls the requests' Update, places her torso
    /// (hips, spine, head), solves the legs (spread, single goals, the hip drop), calls UpdateArms, solves the arms on the moved
    /// body, runs the collision step for requests that ask (<see cref="ContactSolver"/>) and writes the bones; with the rest
    /// reference each moved bone starts from her bind pose (<see cref="HerRig.ReadRest"/>). The bone lengths the game
    /// draws with are applied for the solve and put back after (<see cref="HerRig"/>). A moment after a request starts it measures
    /// her again (without the restraint's model) and checks the model against her skin: an <c>[SFM-ACCEPT] pose:</c> line.
    /// </summary>
    internal static class PoseSystem
    {
        private sealed class Run
        {
            public PoseRequest R;
            public int Order, Calls;
            public float Started, BlendIn, StartedGame;
            public bool Revealed;
            public List<Renderer> Hidden;
            public bool Remeasured, Checked, Called;
            public long Ticks;
            public double MsSum, MsMax;
            public int MsFrames;
            public PoseReport Rep = new PoseReport();
            public readonly StringBuilder Lim = new StringBuilder(), Ang = new StringBuilder();
            public string LastCheck = "";
        }

        private static readonly List<Run> _runs = new List<Run>();
        private static readonly Run[] _hold = new Run[4];
        private static Run _torso;
        // this frame's solved limbs (for the collision step): the solution, its goal kind and end, and the reference it used
        private static readonly LimbSolution[] _sol = new LimbSolution[4];
        private static readonly bool[] _solved = new bool[4], _solRest = new bool[4];
        private static readonly GoalKind[] _solKind = new GoalKind[4];
        private static readonly EndKind[] _solEnd = new EndKind[4];
        private static readonly List<Capsule> _shapes = new List<Capsule>(), _others = new List<Capsule>();
        private static readonly List<(NV P, NV N)> _planes = new List<(NV, NV)>();
        private static readonly StringBuilder _moved = new StringBuilder();
        private static readonly ContactCache[] _cache = new ContactCache[8]; // per limb and round
        private static double _torsoMs, _collideMs; // last frame's (diagnostics)
        private static readonly double[] _torsoParts = new double[3]; // rest, hips, spine and head
        private static readonly double[] _frameParts = new double[3]; // the mods' callbacks, legs, arms
        private static int _order;
        private static HerRig _rig;
        private static BodyProfile _body;
        private static int _version, _measuredFrame = -1, _lateFrame = -1, _usedFrame = -1, _drawnFrame = -1, _triedFrame = -1, _signature;
        private static float _measuredAt = -1f, _measureMs, _failedAt = -100f;
        private static bool _measureSoon, _wanted, _idle = true;
        private static string _measureHow = "not yet";
        private static double _frameMs, _frameMsMax;

        private static ConfigEntry<bool> _checkOnPutOn;
        private static ConfigEntry<float> _twistShare, _blendIn, _blendOut;
        private static PoseBlend _blend;
        private static Camera.CameraCallback _preCull;

        public static void Init(ConfigFile cfg)
        {
            _checkOnPutOn = cfg.Bind("Pose", "CheckOnPutOn", true,
                "A moment after a restraint starts holding her in a pose, check its model against her skin and write the result to the log ([SFM-ACCEPT] pose: ...).");
            _twistShare = cfg.Bind("Pose", "TwistShare", 0.5f,
                "When a held hand turns about the forearm, the share of that turn the forearm's twist bone takes near the wrist (0 = none, 1 = all).");
            _blendIn = cfg.Bind("Pose", "BlendInSeconds", 1.0f,
                "How long she takes to move into a restraint's pose when it starts (seconds; 0 = at once). A restraint may set its own.");
            _blendOut = cfg.Bind("Pose", "BlendOutSeconds", 0.6f,
                "How long she takes to move back to her own movement when a restraint lets her go (seconds; 0 = at once). A restraint may set its own.");
            var ignore = cfg.Bind("Pose", "IgnoreMeshes", BodyMeasurer.DefaultIgnore,
                "Her meshes (renderer names, a regular expression) the body model leaves out: hair, internal parts, props.");
            var skin = cfg.Bind("Pose", "SkinMeshes", BodyMeasurer.DefaultSkin,
                "Her meshes (renderer names, a regular expression) that are skin; her other meshes count as clothes.");
            BodyMeasurer.Ignore = Pattern(ignore, BodyMeasurer.DefaultIgnore);
            BodyMeasurer.SkinNames = Pattern(skin, BodyMeasurer.DefaultSkin);
            Backend.Pose = new Api();
            WarmUp();
            _preCull = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Camera.CameraCallback>(new Action<Camera>(PreCull));
            Camera.onPreCull = Camera.onPreCull == null
                ? _preCull
                : Il2CppSystem.Delegate.Combine(Camera.onPreCull, _preCull).Cast<Camera.CameraCallback>();
        }

        private static Regex Pattern(ConfigEntry<string> e, string fallback)
        {
            try { return new Regex(e.Value ?? fallback, RegexOptions.IgnoreCase); }
            catch (ArgumentException ex)
            {
                Plugin.Logger.LogWarning("[SFM] pose: " + e.Definition.Key + " is not a valid pattern (" + ex.Message + "); using the default");
                return new Regex(fallback, RegexOptions.IgnoreCase);
            }
        }

        private static float TwistShare => Mathf.Clamp01(_twistShare?.Value ?? 0.5f);

        // ------------------------------------------------------------------ her

        private static HerRig Rig()
        {
            var player = PlayerController.Instance;
            var anim = player == null || player.Pca == null ? null : player.Pca.Animator;
            if (anim == null) return null;
            var rig = HerRig.For(anim);
            if (!ReferenceEquals(rig, _rig))
            {
                _rig = rig;
                if (_body != null) _version++;
                _body = null;
                _signature = 0;
                _idle = true;
                if (!rig.Ok) Plugin.Logger.LogWarning("[SFM] pose: " + rig.Problem);
            }
            return rig.Alive ? rig : null;
        }

        private static List<IntPtr> Excluded()
        {
            var list = new List<IntPtr>();
            foreach (var run in _runs)
            {
                var t = ModelOf(run.R);
                if (t != null) list.Add(t.Pointer);
            }
            return list;
        }

        private static Transform ModelOf(PoseRequest r)
        {
            try { return r.Model?.Invoke(); }
            catch (Exception e) { Plugin.Fail("pose: " + r.Id + "'s Model", e); return null; }
        }

        /// <summary>Compile the solver and the check ahead, on a worker (a request's first frame took 7 ms while they compiled
        /// [observed 2026-12-29]).</summary>
        private static void WarmUp()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                var types = new List<Type> { typeof(LimbSolver), typeof(JointLimits), typeof(PoseMath), typeof(MeshCheck), typeof(FaceGrid), typeof(SkinCloud),
                                             typeof(SolidMesh), typeof(CellIndex), typeof(BodyProfile), typeof(BodyMeasure), typeof(PoseSystem), typeof(HerRig),
                                             typeof(PoseRequest), typeof(LimbGoal), typeof(SpreadGoal), typeof(PoseReport),
                                             typeof(Contact), typeof(ContactSolver), typeof(ContactCache), typeof(EndShape), typeof(TorsoGoal), typeof(PoseObstacles) };
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
                for (int i = 0; i < types.Count; i++)
                {
                    types.AddRange(types[i].GetNestedTypes(all)); // lambdas, local functions, nested classes
                    if (types[i].ContainsGenericParameters) continue;
                    foreach (var m in types[i].GetMethods(all))
                    {
                        if (m.IsAbstract || m.ContainsGenericParameters) continue;
                        try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch { }
                    }
                }
            });
        }

        // ------------------------------------------------------------------ per frame

        /// <summary>FmfBehaviour.Update: measurements due, change watch, put-on checks.</summary>
        public static void Tick()
        {
            var rig = Rig();
            if (rig == null) return;
            TakePending();
            float now = Time.unscaledTime;
            foreach (var run in _runs)
                if (!run.Remeasured && now - run.Started >= run.BlendIn + 0.5f) { run.Remeasured = true; _measureSoon = true; }
            if (_measureSoon || (_wanted && _body == null && now - _failedAt > 5f)) MeasureNow(rig);
            else if (_body != null && Time.frameCount % 60 == 0 && Signature(rig) != _signature) MeasureNow(rig);
            foreach (var run in _runs.ToArray())
            {
                if (run.Checked || now - run.Started < Math.Max(1.25f, run.BlendIn + 0.75f)) continue;
                run.Checked = true;
                if (_checkOnPutOn != null && !_checkOnPutOn.Value) continue;
                try { _checks.Add(PrepareCheck(run, rig)); }
                catch (Exception e) { Plugin.Fail("pose: checking " + run.R.Id, e); }
            }
            TakeChecks();
        }

        /// <summary>FmfBehaviour.LateUpdate: solve and write the bones.</summary>
        public static void LateTick()
        {
            try
            {
                if (_runs.Count == 0)
                {
                    GoIdle();
                    // easing back to her animation: the animator wrote this frame; mix from the pose she was let go in
                    if (_blend != null && _blend.Active && _rig != null && _blend.For(_rig) && _rig.Alive) _blend.Apply();
                    return;
                }
                var rig = Rig();
                if (rig == null) return;
                if (_blend != null && !_blend.For(rig)) _blend = null; // she was replaced
                if (_blend != null && _blend.Active) rig.ResetTwists();
                _idle = false;
                long t0 = Stopwatch.GetTimestamp();
                rig.UseDrawnLengths();
                _usedFrame = Time.frameCount;
                try
                {
                    SolveAll(rig);
                    _blend?.Apply();
                }
                finally { rig.RestoreAnimated(); }
                foreach (var run in _runs) ShowWhenPosed(run);
                _frameMs = Ms(Stopwatch.GetTimestamp() - t0);
                _frameMsMax = Math.Max(_frameMsMax * 0.999, _frameMs);
            }
            finally { _lateFrame = Time.frameCount; }
        }

        private static void PreCull(Camera cam)
        {
            if (cam == null || cam != Camera.main) return;
            int f = Time.frameCount;
            if (_drawnFrame == f) return;
            _drawnFrame = f;
            if (_usedFrame != f || _rig == null) return;
            try { _rig.RecordDrawn(); }
            catch (Exception e) { Plugin.Fail("pose (drawn lengths)", e); }
        }

        private static void GoIdle()
        {
            if (_idle) return;
            _idle = true;
            if (_rig == null || !_rig.Alive) return;
            for (int i = 0; i < 4; i++) _rig.Release(i);
            _rig.ForgetDrawn();
        }

        private static void SolveAll(HerRig rig)
        {
            int frame = Time.frameCount;
            var runs = _runs.ToArray();
            foreach (var run in runs) Begin(run, frame);
            for (int i = 0; i < 4; i++) _solved[i] = false;
            // torso and legs first: requests that hold them (and every request on its first frame), so the rest see the body moved
            long ta = Stopwatch.GetTimestamp();
            foreach (var run in runs) if (run.Calls == 0 || AsksLegs(run.R) || run.R.Torso.On) Call(run);
            PickTorso();
            long tt = Stopwatch.GetTimestamp();
            if (_torso != null) SolveTorso(rig, _torso);
            long tl = Stopwatch.GetTimestamp();
            _torsoMs = Ms(tl - tt);
            NV up = HerRig.N(rig.Anim.transform.up);
            PickHolders(2, 4);
            SolveLegs(rig, _hold[2], _hold[3], up, true, out _);
            long tu = Stopwatch.GetTimestamp();
            foreach (var run in runs) if (!run.Called && _runs.Contains(run)) Call(run);
            foreach (var run in runs) if (run.R.UpdateArms != null && _runs.Contains(run)) CallArms(run);
            long tr = Stopwatch.GetTimestamp();
            PickHolders(0, 2);
            for (int i = 0; i < 2; i++) if (Rest(_hold[i], rig) && _hold[i].R.GoalAt(i).Kind != LimbGoalKind.None) rig.SetRest(rig.Clavicle[i]);
            var thorax = rig.Thorax();
            SolveArm(rig, 0, _hold[0], thorax, true, NV.Zero);
            SolveArm(rig, 1, _hold[1], thorax, true, NV.Zero);
            long tc = Stopwatch.GetTimestamp();
            foreach (var run in runs) if (run.R.Collide && _runs.Contains(run)) Collide(rig, run);
            long te = Stopwatch.GetTimestamp();
            _collideMs = Ms(te - tc);
            _frameParts[0] = Ms(tt - ta) + Ms(tr - tu); // the mods' callbacks
            _frameParts[1] = Ms(tu - tl);              // legs
            _frameParts[2] = Ms(tc - tr);              // arms
            for (int i = 0; i < 4; i++)
            {
                if (_hold[i] == null || !_solved[i]) rig.Release(i);
                if (_solved[i] && _solRest[i]) rig.RestDigits(i);
            }
            foreach (var run in _runs) End(run, frame);
        }

        private static void PickTorso()
        {
            _torso = null;
            foreach (var run in _runs)
            {
                if (!run.R.Torso.On) continue;
                if (_torso == null || run.R.Priority > _torso.R.Priority || (run.R.Priority == _torso.R.Priority && run.Order > _torso.Order)) _torso = run;
            }
        }

        private static bool Rest(Run run, HerRig rig) => run != null && run.R.Reference == PoseReference.Rest && rig.HasRest;

        // ------------------------------------------------------------------ the torso

        /// <summary>
        /// Her hips, spine and head to <see cref="PoseRequest.Torso"/>: with the rest reference the spine, neck, head and shoulders
        /// first go to their rest relation; the hips turn so the line to the chest (or neck) as it then is lies along the goal's
        /// up and the hip joints' line along its right, and move to the goal; the spine bone is aimed at the chest joint (or a
        /// two-bone bend to the neck), the chest at the neck, the neck at the head - each the shortest turn from where it is.
        /// </summary>
        private static void SolveTorso(HerRig rig, Run run)
        {
            long t0 = Stopwatch.GetTimestamp();
            var g = run.R.Torso;
            bool rest = Rest(run, rig);
            Transform hips = rig.Hips, spine = rig.Spine, chest = rig.Chest, neck = rig.Neck, head = rig.Head;
            if (rest)
            {
                rig.SetRest(spine);
                if (chest != spine) rig.SetRest(chest);
                rig.SetRest(neck);
                rig.SetRest(head);
                rig.SetRest(rig.Clavicle[0]);
                rig.SetRest(rig.Clavicle[1]);
            }
            long t1 = Stopwatch.GetTimestamp();
            bool hasChest = g.Chest != Vector3.zero, hasHead = g.Head != Vector3.zero;
            Transform upTo = hasChest ? chest : neck;
            Vector3 upWant = g.HipsUp != Vector3.zero ? g.HipsUp : (hasChest ? g.Chest : g.Neck) - g.Hips;
            NV upNow = HerRig.N(upTo.position - hips.position), rightNow = HerRig.N(rig.Upper[3].position - rig.Upper[2].position);
            var turn = PoseMath.FrameToFrame(upNow, rightNow, HerRig.N(upWant), HerRig.N(g.Right));
            // one write: each moves her whole skeleton (every bone under the hips is marked changed)
            hips.SetPositionAndRotation(g.Hips, PoseMath.Finite(turn) ? HerRig.U(turn) * hips.rotation : hips.rotation);
            long t2 = Stopwatch.GetTimestamp();
            Vector3 chestAt = g.Chest;
            if (!hasChest && chest != spine)
            {
                // the spine and chest bones as a two-bone chain from the spine joint to the neck, bowed towards Arch
                var chain = new Limb3 { Root = HerRig.N(spine.position), Mid = HerRig.N(chest.position), End = HerRig.N(neck.position), RootRot = HerRig.Q(spine.rotation) };
                NV target = HerRig.N(g.Neck);
                NV u = PoseMath.Unit(target - chain.Root, PoseMath.Unit(chain.End - chain.Root));
                var j = LimbSolver.PointJoints(chain, target, 1f, LimbSolver.BendSide(chain, HerRig.N(g.Arch), u));
                chestAt = PoseMath.Finite(j.Mid) ? HerRig.U(j.Mid) : chest.position;
            }
            if (chest != spine) Aim(spine, chest, chestAt);
            Aim(chest, neck, g.Neck);
            if (hasHead) Aim(neck, head, g.Head);
            float miss = Vector3.Distance(neck.position, g.Neck);
            if (hasHead) miss = Math.Max(miss, Vector3.Distance(head.position, g.Head));
            run.Rep.TorsoMiss = miss;
            long t3 = Stopwatch.GetTimestamp();
            _torsoParts[0] = Ms(t1 - t0);
            _torsoParts[1] = Ms(t2 - t1);
            _torsoParts[2] = Ms(t3 - t2);
            run.Ticks += t3 - t0;
        }

        /// <summary>Turns <paramref name="bone"/> the shortest way so that <paramref name="child"/> lies towards <paramref name="target"/>.</summary>
        private static void Aim(Transform bone, Transform child, Vector3 target)
        {
            NV cur = HerRig.N(child.position - bone.position), want = HerRig.N(target - bone.position);
            if (cur.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) return;
            var q = PoseMath.FromTo(cur, want);
            if (PoseMath.Finite(q)) bone.rotation = HerRig.U(q) * bone.rotation;
        }

        private static void CallArms(Run run)
        {
            try { run.R.UpdateArms(run.R); }
            catch (Exception e)
            {
                Plugin.Logger.LogError("[SFM] pose: " + run.R.Id + ": its UpdateArms threw, the pose stops: " + e);
                _runs.Remove(run);
            }
        }

        // ------------------------------------------------------------------ collisions

        /// <summary>The capsule radii of a limb's upper and lower segments near their ends (measured; estimates before).</summary>
        private static void Radii(int i, out float ua, out float ub, out float la, out float lb)
        {
            bool arm = i < 2;
            Seg up = (Seg)(arm ? (int)Seg.UpperArmL + i : (int)Seg.ThighL + i - 2), lo = (Seg)(arm ? (int)Seg.ForearmL + i : (int)Seg.ShinL + i - 2);
            float R(Seg seg, float along, float fallback)
            {
                float r = _body?.Typical(seg, along) ?? 0f;
                return r > 0.005f ? r : fallback;
            }
            ua = R(up, 0.15f, arm ? 0.04f : 0.07f);
            ub = R(up, 0.85f, arm ? 0.035f : 0.055f);
            la = R(lo, 0.15f, arm ? 0.033f : 0.05f);
            lb = R(lo, 0.85f, arm ? 0.025f : 0.035f);
        }

        private static EndShape ShapeOf(HerRig rig, int i)
        {
            var e = _body?.Ends[i] ?? default;
            if (e.Measured) return e;
            float tip = rig.Tip[i] != null ? Vector3.Distance(rig.Tip[i].position, rig.End[i].position) : (i < 2 ? 0.09f : 0.14f);
            return EndShape.Estimate(i >= 2, rig.EndAxisLocal[i], tip);
        }

        /// <summary>Her parts as capsules now (from the bones as written), but limb <paramref name="skip"/>'s; plus the request's bars.</summary>
        private static void Shapes(HerRig rig, PoseRequest r, int skip, List<Capsule> into)
        {
            into.Clear();
            for (int i = 0; i < 4; i++)
            {
                if (i == skip) continue;
                Radii(i, out float ua, out float ub, out float la, out float lb);
                NV root = HerRig.N(rig.Upper[i].position), mid = HerRig.N(rig.Lower[i].position), end = HerRig.N(rig.End[i].position);
                // the thighs meet at her crotch: one thigh is not checked against the other
                if (!(skip >= 2 && i >= 2)) into.Add(new Capsule(root, mid, ua, ub, Contact.Upper(i)));
                into.Add(new Capsule(mid, end, la, lb, Contact.Lower(i)));
                Contact.Slab(ShapeOf(rig, i), end, HerRig.Q(rig.End[i].rotation), Contact.End(i), into);
            }
            float nr = _body?.Typical(Seg.Neck, 0.5f) ?? 0f;
            into.Add(new Capsule(HerRig.N(rig.Neck.position), HerRig.N(rig.Head.position), nr > 0.005f ? nr : 0.04f, nr > 0.005f ? nr : 0.04f, Part.Neck));
            foreach (var (a, b, rad) in r.Obstacles.Bars) into.Add(new Capsule(HerRig.N(a), HerRig.N(b), rad, rad, Part.Obstacle));
        }

        /// <summary>The collision step for one request: each limb it holds, arms first, twice round (a hand moved may free the
        /// other's), searched for the swivel and hand or foot turn that clears it (<see cref="ContactSolver"/>).</summary>
        private static void Collide(HerRig rig, Run run)
        {
            long t0 = Stopwatch.GetTimestamp();
            var r = run.R;
            _planes.Clear();
            foreach (var (p, n) in r.Obstacles.Planes) _planes.Add((HerRig.N(p), HerRig.N(n)));
            float maxSwivel = Mathf.Max(0f, r.MaxSwivelDeg) * PoseMath.ToRad, maxTurn = Mathf.Max(0f, r.MaxTurnDeg) * PoseMath.ToRad;
            var after = new ContactMove[4];
            var any = new bool[4];
            var start = new LimbSolution[4];
            for (int i = 0; i < 4; i++) start[i] = _sol[i];
            // each round searches every limb from its solved pose against the others as they are now: the second round sees
            // where the first moved them, and no limb turns further than its limits in total
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (_hold[i] != run || !_solved[i] || !r.GoalAt(i).Collide) continue;
                    Shapes(rig, r, i, _others);
                    Radii(i, out float ua, out float ub, out float la, out float lb);
                    var s0 = start[i];
                    bool follows = _solEnd[i] != EndKind.World;
                    var cl = new ContactLimb
                    {
                        Limb = i, Root = HerRig.N(rig.Upper[i].position), Mid = s0.Mid, End = s0.End, EndRot = s0.EndRot,
                        UpperRA = ua, UpperRB = ub, LowerRA = la, LowerRB = lb, Shape = ShapeOf(rig, i),
                        CanSwivel = _solKind[i] == GoalKind.Point && maxSwivel > 1e-4f, CanTurn = follows && maxTurn > 1e-4f, EndFollows = follows,
                    };
                    var cache = _cache[i + 4 * round] ??= new ContactCache();
                    var m = cache.Solve(cl, _others, _planes, Mathf.Max(0f, r.Margin), maxSwivel, maxTurn);
                    any[i] = true;
                    if (m.Changed == after[i].Changed && m.Swivel == after[i].Swivel && m.Turn == after[i].Turn && (round > 0 || !m.Changed)) { after[i] = m; continue; }
                    after[i] = m;
                    var s = s0;
                    ContactSolver.Apply(ref s, cl.Root, m, follows);
                    _sol[i] = s;
                    rig.Write(i, s, i < 2 ? TwistShare : 0f);
                }
            }
            _moved.Clear();
            float worst = 0f;
            string at = "";
            for (int i = 0; i < 4; i++)
            {
                if (!any[i]) continue;
                ContactSolver.Describe(i, after[i], _moved);
                if (after[i].After > worst)
                {
                    worst = after[i].After;
                    at = Contact.Name(after[i].Own) + " / " + Contact.Name(after[i].Other);
                }
            }
            run.Rep.Moved = _moved.ToString();
            run.Rep.Overlap = worst;
            run.Rep.OverlapAt = worst > 0f ? at : "";
            run.Ticks += Stopwatch.GetTimestamp() - t0;
        }

        private static void Begin(Run run, int frame)
        {
            run.Called = false;
            run.Ticks = 0;
            run.Lim.Clear();
            run.Ang.Clear();
            var r = run.Rep;
            for (int i = 0; i < 4; i++)
            {
                r.HeldB[i] = false;
                r.MissM[i] = r.AlongF[i] = r.TiltD[i] = r.AxisD[i] = r.BendD[i] = 0f;
                r.Turn[i] = Quaternion.identity;
            }
            r.HipDrop = r.SpreadBefore = r.SpreadAfter = 0f;
            r.TorsoMiss = r.Overlap = 0f;
            r.Blend = _blend == null ? 1f : _blend.Weight;
            r.ModelShown = run.Revealed;
            r.OverlapAt = r.Moved = "";
            r.Frame = frame;
        }

        private static void End(Run run, int frame)
        {
            var r = run.Rep;
            r.Limits = run.Lim.ToString();
            r.Angles = run.Ang.ToString();
            r.SolveMs = (float)Ms(run.Ticks);
            r.Frame = frame;
            run.R.Report = r;
            run.MsSum += r.SolveMs;
            run.MsMax = Math.Max(run.MsMax, r.SolveMs);
            run.MsFrames++;
        }

        private static bool AsksLegs(PoseRequest r) => r.Spread.On || r.GoalAt(2).Kind != LimbGoalKind.None || r.GoalAt(3).Kind != LimbGoalKind.None;

        private static bool Wants(PoseRequest r, int limb) =>
            r.GoalAt(limb).Kind != LimbGoalKind.None || (r.Spread.On && ((int)r.Spread.A == limb || (int)r.Spread.B == limb));

        private static void PickHolders(int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                Run best = null;
                foreach (var run in _runs)
                {
                    if (!Wants(run.R, i)) continue;
                    if (best == null || run.R.Priority > best.R.Priority || (run.R.Priority == best.R.Priority && run.Order > best.Order)) best = run;
                }
                _hold[i] = best;
            }
        }

        private static void Call(Run run)
        {
            run.Called = true;
            run.Calls++;
            var cb = run.R.Update;
            if (cb == null) return;
            try { cb(run.R); }
            catch (Exception e)
            {
                Plugin.Logger.LogError("[SFM] pose: " + run.R.Id + ": its Update threw, the pose stops: " + e);
                _runs.Remove(run);
            }
        }

        // ------------------------------------------------------------------ solving (also for TryPose, apply = false)

        private static bool LegPair(SpreadGoal g, out int a, out int b)
        {
            a = (int)g.A;
            b = (int)g.B;
            return a >= 2 && a < 4 && b >= 2 && b < 4 && a != b;
        }

        private static LimbAim Aim(LimbGoal g)
        {
            NV centre = HerRig.N(g.RingCentre);
            return new LimbAim
            {
                Kind = (GoalKind)g.Kind,
                Target = HerRig.N(g.Target),
                RingCentre = centre,
                RingAxis = HerRig.N(g.RingAxis),
                RingPivot = g.RingPivot == Vector3.zero ? centre : HerRig.N(g.RingPivot),
                RingSwivel = Mathf.Max(0f, g.RingSwivelDeg) * PoseMath.ToRad,
                AlongMin = g.AlongMin,
                AlongMax = Math.Max(g.AlongMin, g.AlongMax),
                Along = g.Along,
                AlongWeight = g.AlongWeight,
                Bend = HerRig.N(g.Bend),
                BendFreedom = Mathf.Max(0f, g.BendFreedomDeg) * PoseMath.ToRad,
                End = (EndKind)g.End,
            };
        }

        /// <summary>The legs: one request's spread holding both, else each leg's own goal; returns the hip drop.</summary>
        private static void SolveLegs(HerRig rig, Run hL, Run hR, NV up, bool apply, out float drop)
        {
            drop = 0f;
            if (hL != null && hL == hR && hL.R.Spread.On && LegPair(hL.R.Spread, out int ia, out int ib))
            {
                long t0 = Stopwatch.GetTimestamp();
                var g = hL.R.Spread;
                bool restS = apply && Rest(hL, rig);
                Limb3 la = restS ? rig.ReadRest(ia) : rig.Read(ia), lb = restS ? rig.ReadRest(ib) : rig.Read(ib);
                var aim = new SpreadAim { FromEnd = g.FromEnd, Distance = g.Distance, Across = HerRig.N(g.Across), MaxAngle = Mathf.Max(0f, g.MaxAngleDeg) * PoseMath.ToRad };
                var res = LimbSolver.Spread(la, lb, aim, up, hL.R.LowerHips, (EndKind)g.End);
                drop = res.HipDrop;
                NV off = -up * drop;
                if (apply)
                {
                    if (drop > 0f) rig.Hips.position += HerRig.U(off);
                    WorldEnd(rig, ia, ref res.A, (EndKind)g.End, restS);
                    WorldEnd(rig, ib, ref res.B, (EndKind)g.End, restS);
                    rig.Write(ia, res.A, 0f);
                    rig.Write(ib, res.B, 0f);
                    Solved(ia, res.A, GoalKind.None, (EndKind)g.End, restS);
                    Solved(ib, res.B, GoalKind.None, (EndKind)g.End, restS);
                }
                var pelvis = rig.Pelvis();
                Limb3 ma = LimbSolver.Moved(la, off), mb = LimbSolver.Moved(lb, off);
                Note(hL, ia, res.A, LimbSolver.AnglesOf(ma, res.A, (LimbKind)ia, pelvis));
                Note(hL, ib, res.B, LimbSolver.AnglesOf(mb, res.B, (LimbKind)ib, pelvis));
                hL.Rep.HipDrop = drop;
                hL.Rep.SpreadBefore = res.Before;
                hL.Rep.SpreadAfter = res.After;
                hL.Ticks += Stopwatch.GetTimestamp() - t0;
                return;
            }
            if (hL != null && hL == hR && hL.R.Spread.On) hL.Lim.Append(hL.Lim.Length > 0 ? ", " : "").Append("spread: A and B must be the two legs");
            NoteSpreadLost(hL, hR);
            var h = new[] { hL, hR };
            for (int k = 0; k < 2; k++)
            {
                var run = h[k];
                var g = run?.R.GoalAt(2 + k);
                if (g != null && g.Kind == LimbGoalKind.Point && run.R.LowerHips) drop = Math.Max(drop, LimbSolver.DropFor(rig.Read(2 + k), HerRig.N(g.Target), up));
            }
            NV o = -up * drop;
            if (apply && drop > 0f) rig.Hips.position += HerRig.U(o);
            var pel = rig.Pelvis();
            for (int k = 0; k < 2; k++)
            {
                var run = h[k];
                if (run == null) continue;
                var g = run.R.GoalAt(2 + k);
                if (g.Kind == LimbGoalKind.None) continue;
                long t0 = Stopwatch.GetTimestamp();
                bool restL = apply && Rest(run, rig);
                var limb = restL ? rig.ReadRest(2 + k) : rig.Read(2 + k);
                if (!apply && drop > 0f) limb = LimbSolver.Moved(limb, o);
                var s = LimbSolver.SolveInRange(limb, Aim(g), (LimbKind)(2 + k), pel, out var angles);
                if (apply)
                {
                    WorldEnd(rig, 2 + k, ref s, (EndKind)g.End, restL);
                    rig.Write(2 + k, s, 0f);
                    Solved(2 + k, s, (GoalKind)g.Kind, (EndKind)g.End, restL);
                }
                Note(run, 2 + k, s, angles);
                if (run.R.LowerHips) run.Rep.HipDrop = drop;
                run.Ticks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private static void NoteSpreadLost(Run hL, Run hR)
        {
            foreach (var run in _runs)
            {
                if (!run.R.Spread.On || (run == hL && run == hR)) continue;
                if (run != hL && run != hR && !Wants(run.R, 2) && !Wants(run.R, 3)) continue;
                string other = run != hL ? hL?.R.Id : hR?.R.Id;
                run.Lim.Append(run.Lim.Length > 0 ? ", " : "").Append("spread not held (").Append(other ?? "?").Append(" holds a leg)");
            }
        }

        private static void SolveArm(HerRig rig, int i, Run run, BodyFrame thorax, bool apply, NV off)
        {
            if (run == null) return;
            var g = run.R.GoalAt(i);
            if (g.Kind == LimbGoalKind.None) return;
            long t0 = Stopwatch.GetTimestamp();
            bool rest = apply && Rest(run, rig);
            var limb = rest ? rig.ReadRest(i) : rig.Read(i);
            if (off != NV.Zero) limb = LimbSolver.Moved(limb, off);
            var s = LimbSolver.SolveInRange(limb, Aim(g), (LimbKind)i, thorax, out var angles);
            if (apply)
            {
                WorldEnd(rig, i, ref s, (EndKind)g.End, rest);
                rig.Write(i, s, TwistShare);
                Solved(i, s, (GoalKind)g.Kind, (EndKind)g.End, rest);
            }
            Note(run, i, s, angles);
            run.Ticks += Stopwatch.GetTimestamp() - t0;
        }

        /// <summary>With the rest reference a <see cref="EndKind.World"/> end keeps the world rotation the animation gave it (the
        /// rest limb has none).</summary>
        private static void WorldEnd(HerRig rig, int i, ref LimbSolution s, EndKind end, bool rest)
        {
            if (rest && end == EndKind.World && s.Changed) s.EndRot = HerRig.Q(rig.End[i].rotation);
        }

        private static void Solved(int i, LimbSolution s, GoalKind kind, EndKind end, bool rest)
        {
            _sol[i] = s;
            _solved[i] = s.Changed;
            _solKind[i] = kind;
            _solEnd[i] = end;
            _solRest[i] = rest;
        }

        private static void Note(Run run, int i, LimbSolution s, JointLimits.Angles a)
        {
            var r = run.Rep;
            r.HeldB[i] = true;
            r.MissM[i] = s.Miss;
            r.AlongF[i] = s.Along;
            r.TiltD[i] = s.RingTiltDeg;
            r.AxisD[i] = s.AxisDeg;
            r.BendD[i] = s.BendDeg;
            r.Turn[i] = s.RingTurn.LengthSquared() > 0.5f ? HerRig.U(s.RingTurn) : Quaternion.identity;
            r.MidP[i] = HerRig.U(s.Mid);
            r.EndP[i] = HerRig.U(s.End);
            JointLimits.Describe((LimbKind)i, a, run.Lim);
            if (run.Ang.Length > 0) run.Ang.Append("; ");
            run.Ang.Append((Limb)i).Append(": ").Append(JointLimits.Text((LimbKind)i, a));
        }

        private static PoseReport Try(PoseRequest r)
        {
            var rig = Rig();
            if (rig == null || r == null) return null;
            var run = new Run { R = r, Order = int.MaxValue };
            Begin(run, Time.frameCount);
            NV up = HerRig.N(rig.Anim.transform.up);
            SolveLegs(rig, Wants(r, 2) ? run : null, Wants(r, 3) ? run : null, up, false, out float drop);
            var thorax = rig.Thorax();
            SolveArm(rig, 0, run, thorax, false, -up * drop);
            SolveArm(rig, 1, run, thorax, false, -up * drop);
            var rep = run.Rep;
            rep.Limits = run.Lim.ToString();
            rep.Angles = run.Ang.ToString();
            rep.SolveMs = (float)Ms(run.Ticks);
            return rep;
        }

        // ------------------------------------------------------------------ requests

        private static Run Find(PoseRequest r)
        {
            foreach (var run in _runs) if (ReferenceEquals(run.R, r)) return run;
            return null;
        }

        private static string Start(PoseRequest r)
        {
            if (Find(r) != null) return null;
            var rig = Rig();
            if (rig == null) return "no player";
            float blend = Seconds(r.BlendInSeconds, _blendIn);
            BeginBlend(rig, blend);
            r.Report = null; // a report from an earlier run would say its model is shown: none until this run's first solve
            _runs.Add(new Run { R = r, Order = ++_order, Started = Time.unscaledTime, BlendIn = blend, StartedGame = Time.time });
            Plugin.Logger.LogInfo("[SFM] pose: " + r.Id + " started (" + _runs.Count + " running)");
            return null;
        }

        /// <summary><see cref="PoseRequest.ShowModelWhenPosed"/>: the model's renderers off until her blend into the pose is
        /// through, then on again (only the ones FMF turned off).</summary>
        private static void ShowWhenPosed(Run run)
        {
            if (run.Revealed) return;
            bool hold = run.R.ShowModelWhenPosed && run.BlendIn > 0f && Time.time - run.StartedGame < run.BlendIn;
            if (!hold) { Reveal(run); return; }
            if (run.Hidden != null) return;
            Transform root;
            try { root = run.R.Model?.Invoke(); }
            catch (Exception) { root = null; }
            if (root == null) return; // not built yet: next frame
            run.Hidden = new List<Renderer>();
            foreach (var rend in root.GetComponentsInChildren<Renderer>(true))
            {
                if (rend == null || !rend.enabled) continue;
                rend.enabled = false;
                run.Hidden.Add(rend);
            }
        }

        private static void Reveal(Run run)
        {
            run.Revealed = true;
            if (run.Hidden == null) return;
            foreach (var rend in run.Hidden)
                if (rend != null) rend.enabled = true;
            run.Hidden = null;
        }

        private static float Seconds(float asked, ConfigEntry<float> fallback) =>
            Mathf.Clamp(asked >= 0f ? asked : fallback?.Value ?? 0f, 0f, 10f);

        /// <summary>A blend from how she is drawn now (in Update, or a hook after FMF's LateUpdate, the bones hold the last pose
        /// drawn - a pose that was blending is taken over where it is).</summary>
        private static void BeginBlend(HerRig rig, float seconds)
        {
            if (_blend == null || !_blend.For(rig)) _blend = rig.Alive ? new PoseBlend(rig) : null;
            _blend?.Begin(seconds);
        }

        private static bool Stop(PoseRequest r)
        {
            var run = Find(r);
            if (run == null) return false;
            var rig = Rig();
            if (rig != null) BeginBlend(rig, Seconds(r.BlendOutSeconds, _blendOut));
            Reveal(run); // the mod takes its model's visibility back
            _runs.Remove(run);
            string ms = run.MsFrames == 0 ? "-" : (run.MsSum / run.MsFrames).ToString("0.000", CultureInfo.InvariantCulture) + " ms (max " + run.MsMax.ToString("0.000", CultureInfo.InvariantCulture) + ")";
            Plugin.Logger.LogInfo("[SFM] pose: " + r.Id + " stopped after " + run.MsFrames + " frames, solve " + ms);
            return true;
        }

        // ------------------------------------------------------------------ measuring

        private static void Want()
        {
            if (_body != null) return;
            _wanted = true;
            // in a hook that runs while the game draws (after FMF's LateUpdate), baking does not match the bones: next Update
            if (_lateFrame == Time.frameCount || _triedFrame == Time.frameCount || Time.unscaledTime - _failedAt < 5f) return;
            var rig = Rig();
            if (rig != null) MeasureNow(rig);
        }

        private static System.Threading.Tasks.Task<BodyProfile> _pending;
        private static HerRig _pendingRig;
        private static int _pendingFrame, _pendingSignature;
        private static Stopwatch _pendingClock;

        /// <summary>Bakes her now; the sections are cut right away when nothing is measured yet (the first request needs sizes),
        /// else on a worker thread (no hitch) and taken in a later Update.</summary>
        private static void MeasureNow(HerRig rig)
        {
            _triedFrame = Time.frameCount;
            _measureSoon = false;
            _wanted = false;
            if (_pending != null) { _measureSoon = true; return; } // one at a time: again when this one is in
            var sw = Stopwatch.StartNew();
            try
            {
                var job = BodyMeasurer.Prepare(rig, Excluded(), out string how);
                _measureHow = how;
                if (job == null)
                {
                    if (Time.unscaledTime - _failedAt > 60f) Plugin.Logger.LogWarning("[SFM] pose: could not measure her: " + how);
                    _failedAt = Time.unscaledTime;
                    return;
                }
                int signature = Signature(rig);
                if (_body == null) Take(BodyMeasurer.Finish(job), rig, Time.frameCount, signature, sw);
                else
                {
                    _pendingRig = rig;
                    _pendingFrame = Time.frameCount;
                    _pendingSignature = signature;
                    _pendingClock = sw;
                    _pending = System.Threading.Tasks.Task.Run(() => BodyMeasurer.Finish(job));
                }
            }
            catch (Exception e)
            {
                _failedAt = Time.unscaledTime;
                Plugin.Fail("pose: measuring her", e);
            }
        }

        /// <summary>A measurement cut on the worker thread, once it is in (Update).</summary>
        private static void TakePending()
        {
            if (_pending == null || !_pending.IsCompleted) return;
            var task = _pending;
            _pending = null;
            if (task.IsFaulted) { Plugin.Fail("pose: measuring her (worker)", task.Exception); return; }
            if (!ReferenceEquals(_pendingRig, _rig)) return; // she changed meanwhile
            Take(task.Result, _pendingRig, _pendingFrame, _pendingSignature, _pendingClock);
        }

        private static void Take(BodyProfile body, HerRig rig, int frame, int signature, Stopwatch sw)
        {
            _body = body;
            _version++;
            _measuredFrame = frame;
            _measuredAt = Time.unscaledTime;
            _signature = signature;
            _measureMs = (float)sw.Elapsed.TotalMilliseconds;
            Plugin.Logger.LogInfo("[SFM] pose: measured her (" + BodyMeasurer.Cost() + ", " + _measureMs.ToString("0", CultureInfo.InvariantCulture) + " ms until in use): " + Sizes());
        }

        /// <summary>Her renderers and segment lengths (mm): a change means measure again.</summary>
        private static int Signature(HerRig rig)
        {
            var h = new HashCode();
            var ex = Excluded();
            foreach (var smr in rig.Anim.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (!BodyMeasurer.Use(smr, ex)) continue;
                h.Add(smr.Pointer);
                h.Add(smr.sharedMesh.Pointer);
            }
            for (int s = 0; s < (int)Seg.Count; s++)
            {
                var (a, b) = BodyMeasurer.Bones(rig, (Seg)s);
                if (a != null && b != null) h.Add(Mathf.RoundToInt(Vector3.Distance(a.position, b.position) * 1000f));
            }
            return h.ToHashCode();
        }

        private static string Cm(float m) => (m * 100f).ToString("0.0", CultureInfo.InvariantCulture);

        private static string Sizes()
        {
            if (_body == null) return "not measured";
            string P(Seg l, Seg r, float from, float to) =>
                Cm(_body.Radius(l, from, to, true)) + "/" + Cm(_body.Radius(r, from, to, true)) + " (clothed " + Cm(_body.Radius(l, from, to, false)) + "/" + Cm(_body.Radius(r, from, to, false)) + ")";
            return "reach from the bone L/R in cm: neck " + Cm(_body.Radius(Seg.Neck, 0.2f, 0.8f, true)) + " (clothed " + Cm(_body.Radius(Seg.Neck, 0.2f, 0.8f, false)) + ")"
                 + ", upper arm " + P(Seg.UpperArmL, Seg.UpperArmR, 0.3f, 0.7f) + ", wrist " + P(Seg.ForearmL, Seg.ForearmR, 0.85f, 0.95f)
                 + ", thigh " + P(Seg.ThighL, Seg.ThighR, 0.3f, 0.7f) + ", ankle " + P(Seg.ShinL, Seg.ShinR, 0.8f, 0.9f)
                 + "; from " + _measureHow + "; " + BodyMeasurer.LabelHow() + "; " + BodyMeasurer.Cost();
        }

        private static string DescribeBody()
        {
            if (_body == null) return "not measured (" + _measureHow + ")";
            return "measured " + (Time.unscaledTime - _measuredAt).ToString("0.0", CultureInfo.InvariantCulture) + " s ago (frame " + _measuredFrame + ", version " + _version
                 + ") in " + _measureMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms; " + Sizes();
        }

        // ------------------------------------------------------------------ the put-on check

        /// <summary>A put-on check: her skin and the restraint's meshes baked on the main thread, compared on a worker.</summary>
        private sealed class CheckJob
        {
            public Run Run;
            public string Line;                                      // set when there was nothing to compare
            public System.Threading.Tasks.Task<string> Work;         // the rest of the line
            public string Head, Tail, Notes;
            public double MainMs, SkinMs;
            public Stopwatch Clock;
        }

        private static readonly List<CheckJob> _checks = new List<CheckJob>();

        private static CheckJob PrepareCheck(Run run, HerRig rig)
        {
            var r = run.R;
            var job = new CheckJob { Run = run, Clock = Stopwatch.StartNew(), Head = "[SFM-ACCEPT] pose: " + r.Id };
            string limits = run.Rep.Limits.Length == 0 ? "none" : run.Rep.Limits;
            string ms = (run.MsFrames == 0 ? 0 : run.MsSum / run.MsFrames).ToString("0.000", CultureInfo.InvariantCulture);
            job.Tail = "; limits: " + limits + "; solve " + ms + " ms (max " + run.MsMax.ToString("0.000", CultureInfo.InvariantCulture) + ")";
            var model = ModelOf(r);
            if (model == null) { job.Line = job.Head + " (no model to check)" + job.Tail; return job; }
            if (!BodyMeasurer.SkinRaw(rig, Excluded(), out var p, out var n, out var lab)) { job.Line = job.Head + " (her skin could not be baked)" + job.Tail; return job; }
            job.SkinMs = job.Clock.Elapsed.TotalMilliseconds;
            var notes = new StringBuilder();
            var raw = BodyMeasurer.ModelRaw(model, notes);
            job.Notes = notes.ToString().TrimEnd(' ', ';');
            job.MainMs = job.Clock.Elapsed.TotalMilliseconds;
            job.Work = System.Threading.Tasks.Task.Run(() => Compare(p, n, lab, raw));
            return job;
        }

        /// <summary>Worker: her skin against each mesh; the worst both ways, then each mesh's own (cm into skin / skin into it).</summary>
        private static string Compare(System.Numerics.Vector3[] p, System.Numerics.Vector3[] n, Region[] lab, List<BodyMeasurer.RawMesh> raw)
        {
            var skin = new SkinCloud(p, n, lab);
            float into = 0f, inside = 0f;
            string intoAt = "-", insideAt = "-";
            int parity = 0;
            var each = new StringBuilder();
            foreach (var rm in raw)
            {
                var m = SolidMesh.From(rm.Name, rm.P, rm.T);
                var c = MeshCheck.Check(skin, m);
                if (c.Parity) parity++;
                if (c.IntoSkinDepth > into) { into = c.IntoSkinDepth; intoAt = m.Name + " at " + c.IntoSkinAt; }
                if (c.SkinInsideDepth > inside) { inside = c.SkinInsideDepth; insideAt = m.Name + " at " + c.SkinInsideAt; }
                each.Append(each.Length == 0 ? "" : ", ").Append(m.Name).Append(' ').Append(Cm(c.IntoSkinDepth)).Append('/').Append(Cm(c.SkinInsideDepth));
            }
            return " restraint into skin " + Cm(into) + " cm (" + intoAt + "), skin into restraint " + Cm(inside) + " cm (" + insideAt + ")"
                 + "|" + raw.Count + " meshes (" + parity + " closed)|" + each;
        }

        private static string Finish(CheckJob job)
        {
            if (job.Line != null) return job.Run.LastCheck = job.Line;
            var parts = job.Work.Result.Split('|');
            return job.Run.LastCheck = job.Head + parts[0] + job.Tail + "; " + parts[1] + " checked in "
                 + job.Clock.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms ("
                 + job.MainMs.ToString("0", CultureInfo.InvariantCulture) + " on the main thread: her skin " + job.SkinMs.ToString("0", CultureInfo.InvariantCulture)
                 + ", the restraint " + (job.MainMs - job.SkinMs).ToString("0", CultureInfo.InvariantCulture) + "); per mesh (cm): " + parts[2]
                 + (string.IsNullOrEmpty(job.Notes) ? "" : "; " + job.Notes);
        }

        /// <summary>Tick: log the checks whose comparison is in.</summary>
        private static void TakeChecks()
        {
            for (int i = _checks.Count - 1; i >= 0; i--)
            {
                var job = _checks[i];
                if (job.Work != null && !job.Work.IsCompleted) continue;
                _checks.RemoveAt(i);
                if (job.Work != null && job.Work.IsFaulted) { Plugin.Fail("pose: checking " + job.Run.R.Id, job.Work.Exception?.GetBaseException()); continue; }
                Plugin.Logger.LogInfo(Finish(job));
            }
        }

        /// <summary>Dev bridge: check the running requests whose id contains <paramref name="id"/> now.</summary>
        public static string CheckNow(string id)
        {
            var rig = Rig();
            if (rig == null) return "no player";
            var sb = new StringBuilder();
            foreach (var run in _runs.ToArray())
            {
                if (!string.IsNullOrEmpty(id) && run.R.Id.IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var job = PrepareCheck(run, rig);
                job.Work?.Wait();
                string line = Finish(job);
                Plugin.Logger.LogInfo(line);
                sb.AppendLine(line);
            }
            return sb.Length == 0 ? "no running pose request matches '" + id + "'" : sb.ToString().TrimEnd();
        }

        /// <summary>Dev bridge: the body model and the running requests.</summary>
        public static string Describe()
        {
            Want();
            var sb = new StringBuilder();
            sb.Append("body: ").Append(DescribeBody()).Append(" | requests: ").Append(_runs.Count);
            foreach (var run in _runs)
            {
                sb.Append(" | ").Append(run.R.Id).Append(" (priority ").Append(run.R.Priority).Append(", ").Append(run.MsFrames).Append(" frames, avg ")
                  .Append((run.MsFrames == 0 ? 0 : run.MsSum / run.MsFrames).ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms): ")
                  .Append(Hub.Describe(run.Rep)).Append(" | angles: ").Append(run.Rep.Angles);
                if (run.LastCheck.Length > 0) sb.Append(" | last check: ").Append(run.LastCheck);
            }
            sb.Append(" | frame ").Append(_frameMs.ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms (max ").Append(_frameMsMax.ToString("0.000", CultureInfo.InvariantCulture))
              .Append(") | drawn lengths differ by ").Append(_rig == null ? "-" : Cm(_rig.DrawnDiff)).Append(" cm")
              .Append(" | rest pose ").Append(_rig == null ? "-" : _rig.RestHow)
              .Append(" | last frame: torso ").Append(_torsoMs.ToString("0.000", CultureInfo.InvariantCulture))
              .Append(" ms (rest ").Append(_torsoParts[0].ToString("0.000", CultureInfo.InvariantCulture)).Append(", hips ")
              .Append(_torsoParts[1].ToString("0.000", CultureInfo.InvariantCulture)).Append(", spine and head ")
              .Append(_torsoParts[2].ToString("0.000", CultureInfo.InvariantCulture)).Append("), the mods' callbacks ")
              .Append(_frameParts[0].ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms, legs ").Append(_frameParts[1].ToString("0.000", CultureInfo.InvariantCulture))
              .Append(" ms, arms ").Append(_frameParts[2].ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms, collisions ")
              .Append(_collideMs.ToString("0.000", CultureInfo.InvariantCulture)).Append(" ms (searches cached ").Append(CacheHits()).Append(')');
            if (_body != null)
                for (int i = 0; i < 4; i++)
                {
                    var e = _body.Ends[i];
                    sb.Append(i == 0 ? " | hands/feet (cm): " : ", ").Append((Limb)i).Append(e.Measured ? " " : " estimated ")
                      .Append(Cm(e.From)).Append('-').Append(Cm(e.To)).Append(" x ").Append(Cm(2f * e.HalfWidth)).Append(" x ").Append(Cm(2f * e.HalfThick));
                }
            return sb.ToString();
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static string CacheHits()
        {
            int hits = 0, misses = 0;
            foreach (var c in _cache) if (c != null) { hits += c.Hits; misses += c.Misses; }
            return hits + " of " + (hits + misses);
        }

        // ------------------------------------------------------------------ the API's backend

        private sealed class Api : IPoseBackend
        {
            public bool Measured { get { Want(); return _body != null; } }
            public int Version { get { Want(); return _version; } }

            public float Length(Segment s)
            {
                var rig = Rig();
                if (rig == null) return 0f;
                var (a, b) = BodyMeasurer.Bones(rig, (Seg)s);
                return a == null || b == null ? 0f : Vector3.Distance(a.position, b.position);
            }

            public Vector3 Point(Segment s, float along)
            {
                var rig = Rig();
                if (rig == null) return Vector3.zero;
                var (a, b) = BodyMeasurer.Bones(rig, (Seg)s);
                return a == null || b == null ? Vector3.zero : Vector3.LerpUnclamped(a.position, b.position, along);
            }

            public float Radius(Segment s, float from, float to, bool skinOnly)
            {
                Want();
                return _body == null ? 0f : _body.Radius((Seg)s, Math.Min(from, to), Math.Max(from, to), skinOnly);
            }

            public bool Oval(Segment s, float from, float to, Vector3 across, bool skinOnly, out float half, out float halfOther)
            {
                half = halfOther = 0f;
                Want();
                var rig = Rig();
                if (_body == null || rig == null) return false;
                var (a, _) = BodyMeasurer.Bones(rig, (Seg)s);
                return a != null && _body.Oval((Seg)s, Math.Min(from, to), Math.Max(from, to), HerRig.N(across), HerRig.Q(a.rotation), skinOnly, out half, out halfOther);
            }

            public bool Hole(Segment s, float from, float to, bool skinOnly, out Vector3 offset, out float radius)
            {
                offset = Vector3.zero;
                radius = 0f;
                Want();
                var rig = Rig();
                if (_body == null || rig == null) return false;
                var (a, _) = BodyMeasurer.Bones(rig, (Seg)s);
                if (a == null || !_body.Hole((Seg)s, Math.Min(from, to), Math.Max(from, to), skinOnly, out var local, out radius)) return false;
                offset = HerRig.U(System.Numerics.Vector3.Transform(local, HerRig.Q(a.rotation)));
                return true;
            }

            public bool Free(Segment s, float inner, float outer, out float from, out float to)
            {
                from = -0.5f;
                to = 1.5f;
                Want();
                return _body != null && _body.Free((Seg)s, inner, outer, out from, out to);
            }

            public void Remeasure() => _measureSoon = true;
            public bool HasRest { get { var rig = Rig(); return rig != null && rig.HasRest; } }
            public Vector3 RestPoint(Transform t)
            {
                var rig = Rig();
                return rig == null || !rig.HasRest ? t.position : HerRig.U(rig.RestPosition(t));
            }
            public string Describe() { Want(); return DescribeBody(); }
            public string Start(PoseRequest r) => PoseSystem.Start(r);
            public bool Stop(PoseRequest r) => PoseSystem.Stop(r);
            public bool Running(PoseRequest r) => Find(r) != null;
            public PoseReport Try(PoseRequest r) => PoseSystem.Try(r);
        }
    }
}
