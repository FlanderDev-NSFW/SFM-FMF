using System;
using System.Collections.Generic;

namespace FMF.Logic
{
    /// <summary>
    /// What a piece of clothing covers, in the game's terms (<c>PlayerStateModel.HiddenBodyPartsByCostumeType</c> flags on a
    /// costume record: Boobs 1, Hip 2, Genitals 4, SideOrBackUpperBody 8, HipCrouch 16; -1 = everything, as the game's maid dress
    /// and sweater use). Packs name the parts in words. Verified: L1.
    /// </summary>
    public static class Coverage
    {
        public const int Everything = -1;

        private static readonly Dictionary<string, int> Names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["boobs"] = 1, ["breasts"] = 1, ["chest"] = 1,
            ["hip"] = 2, ["butt"] = 2,
            ["genitals"] = 4, ["crotch"] = 4,
            ["back"] = 8, ["sideorbackupperbody"] = 8,
            ["hipcrouch"] = 16,
            ["everything"] = Everything, ["all"] = Everything,
        };

        /// <summary>Flags for a list of names; unknown names are reported, not guessed.</summary>
        public static int Parse(IEnumerable<string> names, List<string> unknown = null)
        {
            int flags = 0;
            if (names == null) return 0;
            foreach (string raw in names)
            {
                string name = raw?.Trim() ?? "";
                if (name.Length == 0) continue;
                if (!Names.TryGetValue(name, out int f)) { unknown?.Add(name); continue; }
                if (f == Everything) return Everything;
                flags |= f;
            }
            return flags;
        }

        public static string Describe(int flags)
        {
            if (flags == Everything) return "everything";
            if (flags == 0) return "nothing";
            var parts = new List<string>();
            if ((flags & 1) != 0) parts.Add("boobs");
            if ((flags & 2) != 0) parts.Add("hip");
            if ((flags & 4) != 0) parts.Add("genitals");
            if ((flags & 8) != 0) parts.Add("back");
            if ((flags & 16) != 0) parts.Add("hip (crouching)");
            return string.Join(", ", parts);
        }
    }
}
