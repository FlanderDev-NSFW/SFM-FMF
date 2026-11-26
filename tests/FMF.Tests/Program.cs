using System;
using System.Collections.Generic;
using FMF.Logic;

namespace FMF.Tests
{
    internal static class Program
    {
        private static int _passed, _failed;

        private static void Check(bool ok, string name)
        {
            if (ok) { _passed++; Console.WriteLine("  PASS  " + name); }
            else { _failed++; Console.WriteLine("  FAIL  " + name); }
        }

        private static void Throws<T>(Action action, string name) where T : Exception
        {
            try { action(); Check(false, name); }
            catch (T) { Check(true, name); }
            catch (Exception other) { Console.WriteLine("        got " + other.GetType().Name); Check(false, name); }
        }

        private static int Main()
        {
            ItemIdTests();
            WornSetTests();
            CoverageTests();
            Console.WriteLine(_passed + " passed, " + _failed + " failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void ItemIdTests()
        {
            Console.WriteLine("ItemId");
            Check(ItemId.IsValid("fmf.spike/chest_band") && ItemId.IsValid("cl/Pet Collar/PetCollar"), "pack/item and deeper ids (spaces inside parts)");
            Check(!ItemId.IsValid("noslash") && !ItemId.IsValid("a//b") && !ItemId.IsValid("/b") && !ItemId.IsValid("a/"), "a pack and an item are both needed");
            Check(!ItemId.IsValid(" a/b") && !ItemId.IsValid("a /b") && !ItemId.IsValid("a/b\n") && !ItemId.IsValid("a|x/b") && !ItemId.IsValid("a\\b/c"), "no edge spaces, control characters, | or \\");
            Check(ItemId.Same("Pack/Item", "pack/item") && ItemId.Pack("pack/x/y") == "pack", "compared case-insensitively; pack part");
            Throws<ArgumentException>(() => ItemId.Require("bad"), "Require refuses an invalid id");
        }

        private static void WornSetTests()
        {
            Console.WriteLine("WornSet");
            var s = new WornSet();
            Check(s.Set("a/one", true) && !s.Set("A/ONE", true) && s.Count == 1, "putting on twice (any case) keeps one entry");
            s.Set("missing.pack/x", true);
            var back = WornSet.Parse(s.Serialize(), out int skipped);
            Check(back.Count == 2 && back.Contains("missing.pack/x") && skipped == 0, "round trip keeps ids of items that are not installed");
            var dirty = WornSet.Parse("a/one\r\n\nnot valid\na/one\nb/two", out skipped);
            Check(dirty.Count == 2 && skipped == 1, "CRLF, blank lines and duplicates tolerated, invalid lines skipped and counted");
            Check(dirty.Set("a/one", false) && !dirty.Contains("a/one") && !dirty.Set("a/one", false), "taking off removes it once");
            Check(WornSet.Parse(null, out _).Count == 0 && WornSet.Parse("", out _).Count == 0, "no data = nothing worn");
        }

        private static void CoverageTests()
        {
            Console.WriteLine("Coverage");
            Check(Coverage.Parse(new[] { "boobs", "back" }) == 9, "boobs + back = 9 (the game's suit shirt)");
            Check(Coverage.Parse(new[] { "Hip", "genitals" }) == 6 && Coverage.Parse(new[] { "genitals", "hipcrouch" }) == 20, "skirt 6, pants 20");
            Check(Coverage.Parse(new[] { "chest", "all" }) == Coverage.Everything, "everything wins");
            var unknown = new List<string>();
            Check(Coverage.Parse(new[] { "boobs", "elbows" }, unknown) == 1 && unknown.Count == 1 && unknown[0] == "elbows", "unknown names reported, not guessed");
            Check(Coverage.Describe(9) == "boobs, back" && Coverage.Describe(-1) == "everything" && Coverage.Describe(0) == "nothing", "described in words");
        }
    }
}
