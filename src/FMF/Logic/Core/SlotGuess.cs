using System;
using System.Collections.Generic;

namespace FMF.Logic.Core
{
    /// <summary>
    /// A slot for items whose data does not say one. The game files its costume parts by series only (its CostumeCategory knows
    /// just Bra and Shoes), Cosplay Loader descriptors have no slot at all.
    /// <list type="bullet">
    /// <item><see cref="FromWeights"/>: from the body regions a mesh is skinned to (her bone names: Hips, Spine, Chest, Neck, Head,
    /// LeftEye, Selestia_hair_root, Cheek_*, Tang*, Shoulder_*, UpperArm_*, LowerArm_*, Hand_*, finger bones, Breast*, UpperLeg_*,
    /// LowerLeg_*, Foot_*, Toes_* ...). Only joints she has count (a leash's proxy bones do not).</item>
    /// <item><see cref="FromGameFlags"/>: from a game part's record (IsHat, IsStocking, IsEyeMaskEffect, CostumeCategory, what it
    /// hides).</item>
    /// </list>
    /// A guess: a table FMF ships (or the pack's data) overrides it. Verified: unit tests; the two installed packs -> Neck.
    /// </summary>
    public static class SlotGuess
    {
        public enum Region { None, Head, Neck, Torso, Arms, Hips, Thighs, Shins, Feet }

        /// <summary>The body region of one of her bones (by name; case-insensitive patterns).</summary>
        public static Region RegionOf(string bone)
        {
            if (string.IsNullOrEmpty(bone)) return Region.None;
            string b = bone.ToLowerInvariant();
            if (b.Contains("toe") || b.Contains("foot")) return Region.Feet;
            if (b.Contains("lowerleg") || b.Contains("knee") || b.Contains("calf") || b.Contains("shin")) return Region.Shins;
            if (b.Contains("upperleg") || b.Contains("thigh")) return Region.Thighs;
            if (b.Contains("hand") || b.Contains("arm") || b.Contains("thumb") || b.Contains("index") || b.Contains("middle") ||
                b.Contains("ring") || b.Contains("little") || b.Contains("finger")) return Region.Arms;
            if (b == "neck" || b.StartsWith("neck")) return Region.Neck;
            if (b.Contains("head") || b.Contains("eye") || b.Contains("hair") || b.Contains("cheek") || b.Contains("tang") ||
                b.Contains("jaw") || b.Contains("ear")) return Region.Head;
            if (b.Contains("hips") || b.Contains("pelvis") || b.Contains("butt")) return Region.Hips;
            if (b.Contains("spine") || b.Contains("chest") || b.Contains("breast") || b.Contains("shoulder")) return Region.Torso;
            return Region.None;
        }

        /// <param name="jointNames">the mesh's joints</param>
        /// <param name="joints">4 joint indices per vertex</param>
        /// <param name="weights">4 weights per vertex</param>
        /// <param name="herBones">her bone names (only these count); null = every joint counts</param>
        public static Slot FromWeights(IReadOnlyList<string> jointNames, int[] joints, float[] weights, ICollection<string> herBones)
        {
            var share = new Dictionary<Region, double>();
            double total = 0;
            for (int i = 0; i < joints.Length && i < weights.Length; i++)
            {
                float w = weights[i];
                if (w <= 0) continue;
                string name = joints[i] >= 0 && joints[i] < jointNames.Count ? jointNames[joints[i]] : null;
                if (name == null || (herBones != null && !herBones.Contains(name))) continue;
                var r = RegionOf(name);
                if (r == Region.None) continue;
                share[r] = (share.TryGetValue(r, out double s) ? s : 0) + w;
                total += w;
            }
            if (total <= 0) return Slot.Accessories;
            double Part(Region r) => share.TryGetValue(r, out double s) ? s / total : 0;
            if (Part(Region.Feet) >= 0.4) return Slot.Feet;
            if (Part(Region.Neck) >= 0.4) return Slot.Neck;
            if (Part(Region.Head) >= 0.5) return Slot.Head;
            if (Part(Region.Arms) >= 0.5) return Slot.ArmsHands;
            if (Part(Region.Thighs) + Part(Region.Shins) >= 0.5 && Part(Region.Hips) < 0.2) return Slot.Legs;
            if (Part(Region.Torso) >= 0.4) return Slot.Top;
            if (Part(Region.Hips) + Part(Region.Thighs) >= 0.4) return Slot.Bottom;
            return Slot.Accessories;
        }

        /// <param name="costumeCategory">the game's CostumeCategory: 0 Shoes, 1 Bra, -1 Default</param>
        /// <param name="hides">the game's HiddenBodyPartsByCostumeType flags (1 chest, 2 hip, 4 crotch, 8 back, 16 hip crouching)</param>
        public static Slot FromGameFlags(bool isHat, bool isStocking, bool isEyeMask, int costumeCategory, int hides)
        {
            if (isHat) return Slot.Head;
            if (isEyeMask) return Slot.Face;
            if (costumeCategory == 0) return Slot.Feet;
            if (costumeCategory == 1) return Slot.Underwear;
            if (isStocking) return Slot.Legs;
            if (hides == Coverage.Everything) return Slot.Top;
            if ((hides & (1 | 8)) != 0) return Slot.Top;
            if ((hides & (2 | 4 | 16)) != 0) return Slot.Bottom;
            return Slot.Accessories;
        }
    }
}
