using System;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Object3D.Player.Scripts.Other;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// Her breasts for the links: per side the nipple point (the game's piercing point, <c>PiasPosition</c> with a
    /// <c>ChikubiPiasController</c>; its +z points out of the nipple) and the breast bone it hangs under (<c>Breast_L/R</c>, under
    /// <c>BreastRotateL/R</c>; the bone DynamicBone / BreastPhysics move). As NippleTether. Found again when her avatar changes.
    /// </summary>
    internal static class HerBreasts
    {
        private static readonly Transform[] _nipple = new Transform[2], _breast = new Transform[2];
        private static IntPtr _avatar;

        /// <summary>Side 0 = her left, 1 = her right.</summary>
        public static Transform Nipple(int side) { Find(); return _nipple[side]; }
        public static Transform Breast(int side) { Find(); return _breast[side]; }

        /// <summary>A sphere for the breast: one radius behind the nipple, radius half the bone - nipple distance.</summary>
        public static bool Sphere(int side, out Vector3 centre, out float radius)
        {
            centre = default;
            radius = 0f;
            Find();
            Transform n = _nipple[side], b = _breast[side];
            if (n == null || b == null || !b.gameObject.activeInHierarchy) return false;
            radius = 0.5f * Vector3.Distance(n.position, b.position);
            centre = n.position - n.forward * radius;
            return radius > 0.01f;
        }

        private static void Find()
        {
            var anim = PlayerController.Instance?.Pca?.Animator;
            if (anim == null) { _avatar = IntPtr.Zero; return; }
            if (anim.Pointer == _avatar && _nipple[0] != null && _nipple[1] != null) return;
            _avatar = anim.Pointer;
            foreach (var c in anim.GetComponentsInChildren<ChikubiPiasController>(true))
            {
                Transform t = c.transform, parent = t.parent;
                if (parent == null) continue;
                int i = parent.name.EndsWith("_L", StringComparison.Ordinal) ? 0 : parent.name.EndsWith("_R", StringComparison.Ordinal) ? 1 : -1;
                if (i < 0) continue;
                _nipple[i] = t;
                _breast[i] = parent;
            }
        }
    }
}
