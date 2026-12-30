using System;
using System.Collections.Generic;
using FMF.Logic.Pose;
using UnityEngine;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace FMF.Pose
{
    /// <summary>
    /// Her skeleton for FMF Pose: the bones of the four limbs (index = <see cref="RestraintHub.Limb"/>), the body bones the
    /// joint frames come from, the forearms' twist bones, and the bone lengths as the game draws them.
    /// <para>Facts (L3 2026-12-29, AgentProbe <c>pose frames</c>): every limb bone's length runs along its local +Y; a
    /// <c>PlayerBoneScaleAdjuster</c> node (no rotation, scale 1 at the default body) sits between each bone and its parent;
    /// <c>UpperArm_twist</c> / <c>LowerArm_twist</c> sit at the elbow / wrist under the adjusters and nothing drives them; the
    /// knees bend about the thigh's local X (within 5 degrees, idle and walking); the avatar's pre-rotation Z of the lower bone,
    /// times minus its limit sign's z, gives the same hinge side for elbows and knees.</para>
    /// </summary>
    internal sealed class HerRig
    {
        public readonly Animator Anim;
        public readonly IntPtr Pointer;
        public Transform Hips, Spine, Chest, Neck, Head;
        public readonly Transform[] Upper = new Transform[4], Lower = new Transform[4], End = new Transform[4], Twist = new Transform[4];
        /// <summary>The end bones' tips (middle finger's base, toes), the shoulders' clavicle bones, and each limb's fingers or
        /// toes (humanoid-mapped bones only: the animator writes them every frame, so setting them leaves nothing behind).</summary>
        public readonly Transform[] Tip = new Transform[4], Clavicle = new Transform[2];
        public readonly List<Transform>[] Digits = { new List<Transform>(), new List<Transform>(), new List<Transform>(), new List<Transform>() };
        public readonly NV[] HingeLocal = new NV[4], EndAxisLocal = new NV[4], TwistAxis = new NV[4];
        private readonly Quaternion[] _twistRest = new Quaternion[4];
        private readonly bool[] _twisted = new bool[4];
        public bool Ok;
        public string Problem = "";

        private static HerRig _last;

        /// <summary>Her rig for this animator (built once per avatar object).</summary>
        public static HerRig For(Animator anim)
        {
            if (anim == null) return null;
            if (_last != null && _last.Pointer == anim.Pointer && _last.Anim != null) return _last;
            _last = new HerRig(anim);
            return _last;
        }

        private HerRig(Animator anim)
        {
            Anim = anim;
            Pointer = anim.Pointer;
            Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
            Hips = B(HumanBodyBones.Hips);
            Spine = B(HumanBodyBones.Spine);
            Chest = B(HumanBodyBones.UpperChest) ?? B(HumanBodyBones.Chest);
            Neck = B(HumanBodyBones.Neck);
            Head = B(HumanBodyBones.Head);
            var bones = new[]
            {
                (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal),
                (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal),
                (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
                (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
            };
            Ok = Hips != null && Spine != null && Chest != null && Neck != null && Head != null;
            for (int i = 0; i < 4; i++)
            {
                var (u, l, e, tip) = bones[i];
                Upper[i] = B(u);
                Lower[i] = B(l);
                End[i] = B(e);
                if (Upper[i] == null || Lower[i] == null || End[i] == null) { Ok = false; continue; }
                HingeLocal[i] = Hinge(anim, l, Upper[i], Lower[i]);
                var tipT = B(tip);
                Tip[i] = tipT;
                EndAxisLocal[i] = tipT == null ? NV.UnitY : N(Quaternion.Inverse(End[i].rotation) * (tipT.position - End[i].position).normalized);
                TwistAxis[i] = N(Quaternion.Inverse(Lower[i].rotation) * (End[i].position - Lower[i].position).normalized);
                if (i < 2)
                {
                    Twist[i] = FindTwist(Lower[i]);
                    if (Twist[i] != null) _twistRest[i] = Twist[i].localRotation;
                }
            }
            if (!Ok) Problem = "her skeleton is missing a bone";
            Clavicle[0] = B(HumanBodyBones.LeftShoulder);
            Clavicle[1] = B(HumanBodyBones.RightShoulder);
            for (var b = HumanBodyBones.LeftThumbProximal; b <= HumanBodyBones.LeftLittleDistal; b++) AddDigit(0, B(b));
            for (var b = HumanBodyBones.RightThumbProximal; b <= HumanBodyBones.RightLittleDistal; b++) AddDigit(1, B(b));
            AddDigit(2, B(HumanBodyBones.LeftToes));
            AddDigit(3, B(HumanBodyBones.RightToes));
            if (Ok) ReadRest();
            _drawnBones = new List<Transform> { Spine, Chest, Neck, Head };
            _drawnBones.AddRange(Upper);
            _drawnBones.AddRange(Lower);
            _drawnBones.AddRange(End);
            _drawnBones.RemoveAll(t => t == null);
            _animated = new Vector3[_drawnBones.Count];
            _offset = new Vector3[_drawnBones.Count];
        }

        /// <summary>The lower bone's hinge in the upper bone's frame, from the avatar (pre-rotation Z of the lower bone, its side by
        /// the limit sign); zero when the avatar does not say.</summary>
        private static NV Hinge(Animator anim, HumanBodyBones lower, Transform up, Transform lo)
        {
            try
            {
                var av = anim.avatar;
                if (av == null) return NV.Zero;
                int id = (int)lower;
                Vector3 z = av.GetPreRotation(id) * Vector3.forward; // in the lower bone's parent: the adjuster, turned as the upper bone
                float sign = av.GetLimitSign(id).z;
                Quaternion parentToUpper = Quaternion.Inverse(up.rotation) * (lo.parent != null ? lo.parent.rotation : up.rotation);
                Vector3 h = parentToUpper * z * (sign < 0f ? 1f : -1f);
                return h.sqrMagnitude > 0.5f ? N(h.normalized) : NV.Zero;
            }
            catch (Exception) { return NV.Zero; }
        }

        private void AddDigit(int limb, Transform t)
        {
            if (t != null) Digits[limb].Add(t);
        }

        // ------------------------------------------------------------------ her rest pose (the model's bind pose)
        // The body's SkinnedMeshRenderer holds each skinning bone's bind pose (its world-to-local matrix at bind time, relative to
        // the renderer): the inverse's rotation is the bone's rotation then. A bone's rest local rotation is its parent's bind
        // rotation (the adjuster nodes in between carry none) undone from its own. GetHumanPose / humanDescription close this
        // game, so the avatar's own T-pose cannot be asked for.
        private readonly Dictionary<IntPtr, NQ> _rest = new Dictionary<IntPtr, NQ>();
        public bool HasRest;
        public string RestHow = "not read";

        private void ReadRest()
        {
            try
            {
                SkinnedMeshRenderer body = null;
                int bestCount = 0;
                var key = new HashSet<IntPtr>();
                foreach (var t in new[] { Hips, Spine, Chest, Neck, Head, Upper[0], Upper[1], Lower[0], Lower[1], End[0], End[1], Upper[2], Upper[3], Lower[2], Lower[3], End[2], End[3] })
                    if (t != null) key.Add(t.Pointer);
                foreach (var smr in Anim.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    var bones = smr.bones;
                    if (bones == null) continue;
                    int n = 0;
                    foreach (var b in bones) if (b != null && key.Contains(b.Pointer)) n++;
                    if (n > bestCount) { bestCount = n; body = smr; }
                }
                if (body == null || bestCount < key.Count - 2) { RestHow = "no mesh is skinned to her skeleton"; return; }
                var bonesB = body.bones;
                var poses = body.sharedMesh.bindposes;
                if (poses == null || poses.Length != bonesB.Length) { RestHow = "bind poses missing on '" + body.name + "'"; return; }
                var bind = new Dictionary<IntPtr, NQ>();
                for (int j = 0; j < bonesB.Length; j++)
                {
                    if (bonesB[j] == null) continue;
                    var q = RotationOf(poses[j]);
                    if (q.HasValue) bind[bonesB[j].Pointer] = NQ.Conjugate(q.Value);
                }
                NQ? BindOf(Transform t)
                {
                    NQ acc = NQ.Identity;
                    for (int depth = 0; t != null && depth < 8; depth++, t = t.parent)
                    {
                        if (bind.TryGetValue(t.Pointer, out var w)) return w * acc;
                        acc = Q(t.localRotation) * acc; // an adjuster between two skinning bones
                    }
                    return null;
                }
                var want = new List<Transform> { Spine, Chest, Neck, Head, Clavicle[0], Clavicle[1] };
                want.AddRange(Upper);
                want.AddRange(Lower);
                want.AddRange(End);
                foreach (var d in Digits) want.AddRange(d);
                int ok = 0, missing = 0;
                foreach (var t in want)
                {
                    if (t == null) continue;
                    if (!bind.TryGetValue(t.Pointer, out var own) || !(BindOf(t.parent) is NQ parent)) { missing++; continue; }
                    _rest[t.Pointer] = NQ.Normalize(NQ.Conjugate(parent) * own);
                    ok++;
                }
                bool core = true;
                foreach (var t in new[] { Spine, Chest, Neck, Upper[0], Upper[1], Lower[0], Lower[1], End[0], End[1], Upper[2], Upper[3], Lower[2], Lower[3], End[2], End[3] })
                    core &= t != null && _rest.ContainsKey(t.Pointer);
                HasRest = core;
                // how her arms hang at rest: the upper arm's angle to the spine's down (a T-pose reads about 90)
                string arms = "-";
                if (core && bind.TryGetValue(Upper[1].Pointer, out var ua) && bind.TryGetValue(Spine.Pointer, out var sp))
                {
                    NV armDir = NV.Transform(N(Quaternion.Inverse(Upper[1].rotation) * (Lower[1].position - Upper[1].position)), ua);
                    NV spineDir = NV.Transform(N(Quaternion.Inverse(Spine.rotation) * (Chest.position - Spine.position)), sp);
                    arms = PoseMath.AngleDeg(armDir, -spineDir).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                }
                RestHow = (HasRest ? "from '" : "incomplete, from '") + body.name + "': " + ok + " bones" + (missing > 0 ? " (" + missing + " without)" : "") + ", arms " + arms + " deg from her sides";
            }
            catch (Exception e)
            {
                HasRest = false;
                RestHow = "failed: " + e.Message;
            }
        }

        /// <summary>The rotation part of a Unity matrix (column vectors), its axes' scale removed; null when degenerate.</summary>
        private static NQ? RotationOf(Matrix4x4 m)
        {
            var x = new NV(m.m00, m.m10, m.m20);
            var y = new NV(m.m01, m.m11, m.m21);
            var z = new NV(m.m02, m.m12, m.m22);
            if (x.LengthSquared() < 1e-12f || y.LengthSquared() < 1e-12f || z.LengthSquared() < 1e-12f) return null;
            x = NV.Normalize(x);
            y = NV.Normalize(y);
            z = NV.Normalize(z);
            // System.Numerics matrices take row vectors: row i = the image of axis i
            var n = new System.Numerics.Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f);
            var q = NQ.CreateFromRotationMatrix(n);
            return PoseMath.Finite(q) && q.LengthSquared() > 0.5f ? NQ.Normalize(q) : (NQ?)null;
        }

        /// <summary>A bone's local rotation at rest (false when not known).</summary>
        public bool RestLocal(Transform t, out NQ q)
        {
            q = NQ.Identity;
            return t != null && _rest.TryGetValue(t.Pointer, out q);
        }

        /// <summary>Puts a bone in its rest relation to its parent.</summary>
        public void SetRest(Transform t)
        {
            if (RestLocal(t, out var q)) t.localRotation = U(q);
        }

        /// <summary>Limb <paramref name="i"/> as it would be at rest under its parent as it is now (the joints where the rest pose
        /// puts them, the bones' rest rotations): the reference <see cref="PoseReference.Rest"/> solves from.</summary>
        public Limb3 ReadRest(int i)
        {
            var u = Upper[i];
            var lo = Lower[i];
            var e = End[i];
            if (!RestLocal(u, out var ru) || !RestLocal(lo, out var rl) || !RestLocal(e, out var re)) return Read(i);
            NQ uNow = Q(u.rotation), lNow = Q(lo.rotation);
            NQ rootRot = NQ.Normalize(Q(u.parent.rotation) * ru);
            NQ midRot = NQ.Normalize(rootRot * NQ.Conjugate(uNow) * Q(lo.parent.rotation) * rl);
            NQ endRot = NQ.Normalize(midRot * NQ.Conjugate(lNow) * Q(e.parent.rotation) * re);
            NV root = N(u.position);
            NV mid = root + NV.Transform(NV.Transform(N(lo.position - u.position), NQ.Conjugate(uNow)), rootRot);
            NV end = mid + NV.Transform(NV.Transform(N(e.position - lo.position), NQ.Conjugate(lNow)), midRot);
            return new Limb3
            {
                Root = root, Mid = mid, End = end, RootRot = rootRot, MidRot = midRot, EndRot = endRot,
                HingeLocal = HingeLocal[i], EndAxisLocal = EndAxisLocal[i],
            };
        }

        /// <summary>
        /// Where <paramref name="t"/> would be with every bone between her hips and it in its rest relation (her hips as now;
        /// transforms without a rest - adjusters, breast bones - as they are): proportions measured this way do not depend on her
        /// pose. Its position now when it is not under her hips.
        /// </summary>
        public NV RestPosition(Transform t)
        {
            if (t == null) return NV.Zero;
            var path = new List<Transform>();
            for (var x = t; x != null && x.Pointer != Hips.Pointer; x = x.parent)
            {
                path.Add(x);
                if (path.Count > 64) return N(t.position);
            }
            if (path.Count == 0) return N(Hips.position);
            var top = path[path.Count - 1].parent;
            if (top == null || top.Pointer != Hips.Pointer) return N(t.position);
            NV pos = N(Hips.position);
            NQ rot = Q(Hips.rotation);
            for (int k = path.Count - 1; k >= 0; k--)
            {
                var x = path[k];
                var p = x.parent;
                NV off = NV.Transform(N(x.position - p.position), NQ.Conjugate(Q(p.rotation)));
                pos += NV.Transform(off, rot);
                rot = NQ.Normalize(rot * (RestLocal(x, out var q) ? q : Q(x.localRotation)));
            }
            return pos;
        }

        /// <summary>The limb's fingers or toes to rest (after its end bone is placed).</summary>
        public void RestDigits(int i)
        {
            foreach (var d in Digits[i]) SetRest(d);
        }

        private static Transform FindTwist(Transform lower)
        {
            // LowerArm_twist_L sits under the forearm's adjuster (L3 2026-12-29); search two levels for a "twist" bone that is not an end
            for (int i = 0; i < lower.childCount; i++)
            {
                var c = lower.GetChild(i);
                if (IsTwist(c)) return c;
                for (int k = 0; k < c.childCount; k++) if (IsTwist(c.GetChild(k))) return c.GetChild(k);
            }
            return null;
        }

        private static bool IsTwist(Transform t) => t != null && t.name.IndexOf("twist", StringComparison.OrdinalIgnoreCase) >= 0 && !t.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase);

        public bool Alive => Anim != null && Ok && Hips != null;

        // ------------------------------------------------------------------ reading and writing

        public Limb3 Read(int i) => new Limb3
        {
            Root = N(Upper[i].position), Mid = N(Lower[i].position), End = N(End[i].position),
            RootRot = Q(Upper[i].rotation), MidRot = Q(Lower[i].rotation), EndRot = Q(End[i].rotation),
            HingeLocal = HingeLocal[i], EndAxisLocal = EndAxisLocal[i],
        };

        public void Write(int i, LimbSolution s, float twistShare)
        {
            if (!s.Changed) return;
            Upper[i].rotation = U(s.RootRot);
            Lower[i].rotation = U(s.MidRot);
            End[i].rotation = U(s.EndRot);
            var tw = Twist[i];
            if (tw == null) return;
            var share = LimbSolver.TwistShare(s.EndTwist, twistShare, TwistAxis[i]);
            if (share.IsIdentity && !_twisted[i]) return;
            tw.localRotation = U(share) * _twistRest[i];
            _twisted[i] = !share.IsIdentity;
        }

        /// <summary>Every twist bone back as the game left it (nothing animates them: while a blend mixes into them, they start
        /// each frame from there).</summary>
        public void ResetTwists()
        {
            for (int i = 0; i < 4; i++)
            {
                if (Twist[i] != null) Twist[i].localRotation = _twistRest[i];
                _twisted[i] = false;
            }
        }

        /// <summary>A limb no request holds any more: its twist bone back as the game left it.</summary>
        public void Release(int i)
        {
            if (!_twisted[i] || Twist[i] == null) return;
            Twist[i].localRotation = _twistRest[i];
            _twisted[i] = false;
        }

        public BodyFrame Thorax() => BodyFrame.Thorax(N(Chest.position), N(Neck.position), N(Upper[0].position), N(Upper[1].position));
        public BodyFrame Pelvis() => BodyFrame.Pelvis(N(Hips.position), N(Spine.position), N(Upper[2].position), N(Upper[3].position));

        // ------------------------------------------------------------------ drawn lengths
        // Between LateUpdate and the render the game changes bones' local positions, building on what it finds (the Yoke's
        // workaround, 2026-10-24; copied in Binders, Hogtie, WallRestraint): record drawn - animated per bone in onPreCull, solve with
        // animated + offset in LateUpdate, then put the animated values back. Not reproduced at the default body settings
        // (2026-12-29), kept for other settings. The hips are left out: a hip drop moves them and must stay.
        private readonly List<Transform> _drawnBones;
        private readonly Vector3[] _animated, _offset;
        private bool _haveAnimated, _haveOffset;
        public float DrawnDiff; // largest drawn - animated offset seen (m), diagnostics

        public void UseDrawnLengths()
        {
            for (int i = 0; i < _drawnBones.Count; i++)
            {
                var t = _drawnBones[i];
                _animated[i] = t.localPosition;
                if (_haveOffset && _offset[i] != Vector3.zero) t.localPosition = _animated[i] + _offset[i];
            }
            _haveAnimated = true;
        }

        public void RestoreAnimated()
        {
            if (!_haveAnimated) return;
            for (int i = 0; i < _drawnBones.Count; i++)
                if (_haveOffset && _offset[i] != Vector3.zero) _drawnBones[i].localPosition = _animated[i];
        }

        public void RecordDrawn()
        {
            if (!_haveAnimated) return;
            float worst = 0f;
            for (int i = 0; i < _drawnBones.Count; i++)
            {
                Vector3 d = _drawnBones[i].localPosition - _animated[i];
                _offset[i] = d.sqrMagnitude < 1e-12f ? Vector3.zero : d;
                worst = Math.Max(worst, d.magnitude);
            }
            DrawnDiff = worst;
            _haveOffset = true;
            _haveAnimated = false;
        }

        public void ForgetDrawn() => _haveAnimated = _haveOffset = false;

        // ------------------------------------------------------------------ conversions
        public static NV N(Vector3 v) => new NV(v.x, v.y, v.z);
        public static NQ Q(Quaternion q) => new NQ(q.x, q.y, q.z, q.w);
        public static Vector3 U(NV v) => new Vector3(v.X, v.Y, v.Z);
        public static Quaternion U(NQ q) => new Quaternion(q.X, q.Y, q.Z, q.W);
    }
}
