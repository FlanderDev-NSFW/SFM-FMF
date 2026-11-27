using System;
using System.Collections.Generic;

namespace FMF.Logic.Core
{
    /// <summary>Where clothing sits on her - the Wardrobe's default categories (UI decision 2026-11-27).</summary>
    public enum Slot { None, Head, Face, Neck, Top, Bottom, Underwear, ArmsHands, Legs, Feet, PiercingsBody, Accessories }

    /// <summary>
    /// Slot names and rules. An exclusive slot holds one item at a time: putting another on there takes the first off (the
    /// try-on's change list says so). Only Feet is exclusive: the game layers everything else (a shirt under a jacket, a bra with
    /// panties, a scarf with a collar - seen in its 188 parts, 2026-11-27). FMF's rule for its own planning; the game keeps its
    /// own rules for its parts (its equip may still refuse, e.g. the coat rule). Verified: L1.
    /// </summary>
    public static class Slots
    {
        public static readonly IReadOnlyList<Slot> Order = new[]
        {
            Slot.Head, Slot.Face, Slot.Neck, Slot.Top, Slot.Bottom, Slot.Underwear, Slot.ArmsHands, Slot.Legs, Slot.Feet,
            Slot.PiercingsBody, Slot.Accessories,
        };

        private static readonly Dictionary<Slot, string> Names = new Dictionary<Slot, string>
        {
            [Slot.None] = "Other", [Slot.Head] = "Head", [Slot.Face] = "Face", [Slot.Neck] = "Neck", [Slot.Top] = "Top",
            [Slot.Bottom] = "Bottom", [Slot.Underwear] = "Underwear", [Slot.ArmsHands] = "Arms & hands", [Slot.Legs] = "Legs",
            [Slot.Feet] = "Feet", [Slot.PiercingsBody] = "Piercings & body", [Slot.Accessories] = "Accessories",
        };

        public static string Name(Slot slot) => Names.TryGetValue(slot, out string n) ? n : slot.ToString();

        public static bool IsExclusive(Slot slot) => slot == Slot.Feet;

        /// <summary>A slot from text (pack data, tables): the enum name or the shown name, any case; spaces, '&amp;', '-' and '_' ignored.</summary>
        public static bool TryParse(string text, out Slot slot)
        {
            slot = Slot.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string key = Normal(text);
            foreach (var kv in Names)
                if (Normal(kv.Key.ToString()) == key || Normal(kv.Value) == key) { slot = kv.Key; return true; }
            return false;
        }

        private static string Normal(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }
}
