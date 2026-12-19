using System;
using System.Collections.Generic;

namespace FMF.Logic.Packs
{
    /// <summary>
    /// The 78 bones of her body renderer ('Selestia_body', <c>PlayerAvatarObjectReferencer.bodyMeshRenderer.bones</c>), read from the
    /// game 2026-11-27. A pack model binds by these names; the checker uses the list when no game is running.
    /// </summary>
    public static class HerSkeleton
    {
        public static readonly IReadOnlyList<string> Bones = new[]
        {
            "Hips", "Spine", "Chest", "Neck", "Head", "LeftEye", "RightEye", "Selestia_hair_root",
            "Cheek_root_L", "Cheek_L", "Cheek_L_end", "Cheek_root_R", "Cheek_R", "Cheek_R_end", "Tang", "Tang.001", "Tang.001_end",
            "Shoulder_L", "UpperArm_L", "LowerArm_L", "Hand_L",
            "ThumbProximal_L", "ThumbIntermediate_L", "ThumbDistal_L", "IndexProximal_L", "IndexIntermediate_L", "IndexDistal_L",
            "MiddleProximal_L", "MiddleIntermediate_L", "MiddleDistal_L", "RingProximal_L", "RingIntermediate_L", "RingDistal_L",
            "LittleProximal_L", "LittleIntermediate_L", "LittleDistal_L", "LowerArm_twist_L", "UpperArm_twist_L",
            "Shoulder_R", "UpperArm_R", "LowerArm_R", "Hand_R",
            "ThumbProximal_R", "ThumbIntermediate_R", "ThumbDistal_R", "IndexProximal_R", "IndexIntermediate_R", "IndexDistal_R",
            "MiddleProximal_R", "MiddleIntermediate_R", "MiddleDistal_R", "RingProximal_R", "RingIntermediate_R", "RingDistal_R",
            "LittleProximal_R", "LittleIntermediate_R", "LittleDistal_R", "LowerArm_twist_R", "UpperArm_twist_R",
            "Breast_L", "Breast_L.001", "Breast_L.001_end", "Breast_R", "Breast_R.001", "Breast_R.001_end",
            "UpperLeg_L", "LowerLeg_L", "Foot_L", "Toe_L", "UpperLeg_R", "LowerLeg_R", "Foot_R", "Toe_R",
            "Butt_L", "Butt_L_end", "Butt_R", "Butt_R_end", "Saccu_Skirt_root",
        };

        public static readonly HashSet<string> Set = new HashSet<string>(Bones, StringComparer.OrdinalIgnoreCase);

        /// <summary>Points that are not bones of the baked skeleton, for connectors: her nipples (the game's piercing points;
        /// local +z out of the nipple).</summary>
        public static readonly HashSet<string> Points = new HashSet<string>(new[] { "Nipple_L", "Nipple_R" }, StringComparer.OrdinalIgnoreCase);
    }
}
