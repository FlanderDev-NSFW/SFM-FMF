using System;
using System.Collections.Generic;
using FMF.Logic.Pose;
using UnityEngine;

namespace FMF.Pose
{
    /// <summary>
    /// Eases her between poses: when a pose starts or stops, the bones FMF poses are kept as she is drawn then (the hips in the
    /// world, the rest as local rotations), and for the blend's time each frame's result is mixed from there towards what the
    /// frame computed (the solved pose, or her animation once nothing holds her), eased in and out (<see cref="PoseMath.Ease"/>).
    /// A new start or stop during a blend starts from where she is drawn, so nothing jumps.
    /// </summary>
    internal sealed class PoseBlend
    {
        private readonly HerRig _rig;
        private readonly List<Transform> _bones = new List<Transform>();
        private Quaternion[] _from = Array.Empty<Quaternion>();
        private Vector3 _hipsAt;
        private Quaternion _hipsRot;
        private float _start, _seconds;

        public bool Active { get; private set; }
        public float Seconds => _seconds;

        public PoseBlend(HerRig rig)
        {
            _rig = rig;
            var seen = new HashSet<IntPtr>();
            void Add(Transform t)
            {
                if (t != null && t.Pointer != rig.Hips.Pointer && seen.Add(t.Pointer)) _bones.Add(t);
            }
            Add(rig.Spine);
            Add(rig.Chest);
            Add(rig.Neck);
            Add(rig.Head);
            foreach (var c in rig.Clavicle) Add(c);
            for (int i = 0; i < 4; i++)
            {
                Add(rig.Upper[i]);
                Add(rig.Lower[i]);
                Add(rig.End[i]);
                Add(rig.Twist[i]);
                foreach (var d in rig.Digits[i]) Add(d);
            }
            _from = new Quaternion[_bones.Count];
        }

        public bool For(HerRig rig) => ReferenceEquals(rig, _rig);

        /// <summary>From how she is drawn now, over <paramref name="seconds"/> (0: no blend).</summary>
        public void Begin(float seconds)
        {
            if (!(seconds > 0f) || !_rig.Alive) { Active = false; return; }
            _hipsAt = _rig.Hips.position;
            _hipsRot = _rig.Hips.rotation;
            for (int k = 0; k < _bones.Count; k++) _from[k] = _bones[k] != null ? _bones[k].localRotation : Quaternion.identity;
            _start = Time.time;
            _seconds = seconds;
            Active = true;
        }

        /// <summary>The eased weight of the computed pose now (1 = fully; also when no blend runs).</summary>
        public float Weight => Active ? PoseMath.Ease((Time.time - _start) / _seconds) : 1f;

        /// <summary>After the frame is computed: mixes it with the kept pose; ends the blend when it is through.</summary>
        public void Apply()
        {
            if (!Active) return;
            float w = Weight;
            if (w >= 1f) { Active = false; return; }
            var hips = _rig.Hips;
            hips.SetPositionAndRotation(Vector3.LerpUnclamped(_hipsAt, hips.position, w), Quaternion.Slerp(_hipsRot, hips.rotation, w));
            for (int k = 0; k < _bones.Count; k++)
            {
                var b = _bones[k];
                if (b != null) b.localRotation = Quaternion.Slerp(_from[k], b.localRotation, w);
            }
        }

        public void Stop() => Active = false;
    }
}
