using System;
using System.Collections.Generic;
using System.Linq;
using FMF.Logic.Core;
using RestraintHub;

namespace FMF.Tests
{
    internal static partial class Program
    {
        private static ItemDef Cloth(string id, Slot slot, string set = "S", ItemSource source = ItemSource.Pack) =>
            new ItemDef { Id = id, Kind = ItemKind.Clothing, Slot = slot, Set = set, Source = source, Name = id.Substring(id.LastIndexOf('/') + 1) };

        private static void CoreTests()
        {
            Console.WriteLine("Core: registry, slots, try-on");
            var reg = new Registry();
            reg.Add(Cloth("cl/PetCollar/PetCollar", Slot.Neck, "Pet Collar"), "clothing");
            reg.Add(Cloth("cl/ChainCollar/ChainCollar", Slot.Neck, "Chain Collar"), "clothing");
            reg.Add(Cloth("game/Sweater/0", Slot.Top, "Adult Sweater", ItemSource.Game), "game");
            reg.Add(Cloth("game/Sweater/1", Slot.Underwear, "Adult Sweater", ItemSource.Game), "game");
            reg.Add(Cloth("np/crystal", Slot.PiercingsBody, "NipplePiercings", ItemSource.Mod), "piercings");
            reg.Add(new ItemDef { Id = "rh/SpreaderBar", Kind = ItemKind.Restraint, Source = ItemSource.Mod, Set = "SpreaderBar", Name = "Spreader Bar", Holds = BodyParts.Legs }, "hub");
            Check(reg.Count == 6 && reg.Get("CL/petcollar/PETCOLLAR")?.Slot == Slot.Neck, "ids are found ignoring case");
            int v = reg.Version;
            ThrowsAny(() => reg.Add(Cloth("cl/PetCollar/PetCollar", Slot.Neck), "other"), "a second item with the same id is refused, naming the first source");
            ThrowsAny(() => reg.Add(Cloth("NoSlash", Slot.Neck), "x"), "an id without a pack part is refused");
            Check(reg.Version == v, "refusals change nothing");
            Check(reg.Query(ItemKind.Clothing, Slot.Neck).Select(i => i.Name).SequenceEqual(new[] { "ChainCollar", "PetCollar" }), "query by kind and slot, sorted by set");
            Check(reg.Query(ItemKind.Clothing).Select(i => i.Slot).SequenceEqual(new[] { Slot.Neck, Slot.Neck, Slot.Top, Slot.Underwear, Slot.PiercingsBody }), "clothing in the Wardrobe's slot order");
            Check(reg.Query(text: "sweater").Count == 2 && reg.Query(text: "pet coll").Count == 1, "search matches every word in the name or the set");
            reg.Add(Cloth("game/WildBeast/0", Slot.Top, "Wild Beast", ItemSource.Game), "game");
            Check(reg.Sets(ItemKind.Clothing).Select(kv => kv.Key + ":" + kv.Value).SequenceEqual(new[] { "Adult Sweater:2", "Wild Beast:1", "Chain Collar:1", "NipplePiercings:1", "Pet Collar:1" }),
                "sets with counts for 'By set': the game's first, then packs and mods, each in name order");
            var refused = reg.ReplaceSource("game", new[] { Cloth("game/Sweater/0", Slot.Top), Cloth("cl/PetCollar/PetCollar", Slot.Neck) });
            Check(reg.Get("game/Sweater/1") == null && reg.Get("game/Sweater/0") != null && refused.Count == 1 && refused[0].StartsWith("cl/PetCollar/PetCollar"),
                "ReplaceSource swaps a source's items; an id another source owns is refused");
            Check(reg.SourceOf("rh/SpreaderBar") == "hub", "the source is remembered");

            // Slots
            Check(Slots.TryParse("arms & hands", out var s1) && s1 == Slot.ArmsHands && Slots.TryParse("PiercingsBody", out var s2) && s2 == Slot.PiercingsBody
                  && Slots.TryParse("NECK", out var s3) && s3 == Slot.Neck && !Slots.TryParse("elbow", out _), "slot names parse (shown name or enum name, any case)");
            Check(Slots.IsExclusive(Slot.Feet) && !Slots.IsExclusive(Slot.Neck) && !Slots.IsExclusive(Slot.Top) && !Slots.IsExclusive(Slot.Underwear), "only Feet is exclusive");

            // Slot guesses
            var names = new[] { "Hips", "Spine", "Chest", "Neck", "Head", "UpperLeg_L", "LowerLeg_L", "Foot_L", "Hand_R", "PetLeashSeg_000" };
            Slot Guess(params (int joint, float w)[] verts)
            {
                var j = new List<int>(); var w = new List<float>();
                foreach (var (joint, weight) in verts) { j.AddRange(new[] { joint, 0, 0, 0 }); w.AddRange(new[] { weight, 0f, 0f, 0f }); }
                return SlotGuess.FromWeights(names, j.ToArray(), w.ToArray(), new HashSet<string>(names.Take(9)));
            }
            Check(Guess((3, 1), (3, 1), (9, 1), (9, 1), (9, 1)) == Slot.Neck, "a collar with a long leash on proxy bones: Neck (the leash does not count)");
            Check(Guess((7, 1), (7, 1), (6, 1)) == Slot.Feet && Guess((5, 1), (6, 1), (6, 1)) == Slot.Legs && Guess((2, 1), (1, 1), (0, 0.2f)) == Slot.Top
                  && Guess((0, 1), (5, 1)) == Slot.Bottom && Guess((4, 1)) == Slot.Head && Guess((8, 1)) == Slot.ArmsHands, "feet, legs, top, bottom, head, arms from the weights");
            Check(Guess((9, 1)) == Slot.Accessories, "nothing on her bones: Accessories");
            Check(SlotGuess.RegionOf("Selestia_hair_root") == SlotGuess.Region.Head && SlotGuess.RegionOf("LowerArm_twist_L") == SlotGuess.Region.Arms
                  && SlotGuess.RegionOf("Breast_L.001") == SlotGuess.Region.Torso && SlotGuess.RegionOf("Toes_R") == SlotGuess.Region.Feet && SlotGuess.RegionOf("Cheek_root_L") == SlotGuess.Region.Head,
                "her bone names fall into regions");
            Check(SlotGuess.FromGameFlags(true, false, false, -1, 0) == Slot.Head && SlotGuess.FromGameFlags(false, false, false, 0, 0) == Slot.Feet
                  && SlotGuess.FromGameFlags(false, false, false, 1, 1) == Slot.Underwear && SlotGuess.FromGameFlags(false, true, false, -1, 0) == Slot.Legs
                  && SlotGuess.FromGameFlags(false, false, true, -1, 0) == Slot.Face && SlotGuess.FromGameFlags(false, false, false, -1, 1 | 8) == Slot.Top
                  && SlotGuess.FromGameFlags(false, false, false, -1, 4) == Slot.Bottom && SlotGuess.FromGameFlags(false, false, false, -1, 0) == Slot.Accessories,
                "game parts: hat, shoes, bra, stockings, eye mask, covers chest, covers crotch, nothing");

            // Try-on (only Feet is exclusive: the game layers everything else)
            reg.Add(Cloth("game/GeneralLeg/10", Slot.Feet, "General (Feet)", ItemSource.Game), "game");
            reg.Add(Cloth("game/GeneralLeg/11", Slot.Feet, "General (Feet)", ItemSource.Game), "game");
            var worn = new[] { "game/GeneralLeg/10", "cl/PetCollar/PetCollar", "np/crystal" };
            var t = new TryOn(reg, worn);
            t.Toggle("game/GeneralLeg/11");
            var ch = t.Changes();
            Check(ch.Count == 2 && !ch[0].On && ch[0].Id == "game/GeneralLeg/10" && ch[0].Reason == "same slot as 11" && ch[1].On && ch[1].Id == "game/GeneralLeg/11",
                "shoes take the worn shoes off: offs first, with the reason");
            t.Toggle("cl/ChainCollar/ChainCollar");
            Check(t.Result().Contains("cl/PetCollar/PetCollar") && t.Result().Contains("cl/ChainCollar/ChainCollar"), "a second collar layers (Neck is not exclusive)");
            t.Toggle("np/crystal");
            Check(!t.Result().Contains("np/crystal") && t.Changes().Count(c => !c.On) == 2, "clicking a worn item takes it off");
            t.Toggle("game/GeneralLeg/10");
            var back = t.Changes();
            Check(t.Result().Contains("game/GeneralLeg/10") && !t.Result().Contains("game/GeneralLeg/11") && !back.Any(c => c.Id.StartsWith("game/GeneralLeg/")),
                "putting the first shoes back: the second pair leaves the list, no net change for the first");
            t.Toggle("game/GeneralLeg/11");
            t.Toggle("game/GeneralLeg/10");
            t.Toggle("cl/ChainCollar/ChainCollar");
            t.Toggle("np/crystal");
            Check(t.IsEmpty && t.Changes().Count == 0 && t.Result().SequenceEqual(worn), "clicking everything again: no change");
            var layered = new TryOn(reg, worn);
            layered.Toggle("rh/SpreaderBar");
            Check(layered.Changes().Count == 1 && layered.Result().Count == 4, "a restraint has no slot: nothing comes off for it here (the hub's rules decide)");

            // Slot table
            var problems = new List<string>();
            var table = SlotTable.Parse("# comment\ngame/A/0 = Top   # Shirt\n\ngame/A/1 = arms & hands\nbad line\ngame/A/0 = Neck\nNoPack = Top\ngame/A/2 = Elbow\n", problems);
            Check(table.Count == 2 && table.TryGet("GAME/a/0", out var ta) && ta == Slot.Top && table.TryGet("game/A/1", out var tb) && tb == Slot.ArmsHands, "table lines, comments, any case");
            Check(problems.Count == 4 && problems.Exists(x => x.Contains("listed twice")), "bad lines, a duplicate, a bad id and a bad slot are reported");
            string shipped = FindUp("src/FMF/Data/game-slots.txt");
            if (shipped == null) Console.WriteLine("  SKIP  the shipped game-slots.txt not found");
            else
            {
                var p2 = new List<string>();
                var t2 = SlotTable.Parse(System.IO.File.ReadAllText(shipped), p2);
                Check(t2.Count == 188 && p2.Count == 0 && t2.TryGet("game/GeneralLeg/10", out var heels) && heels == Slot.Feet && t2.TryGet("game/Sweater/1", out var pan) && pan == Slot.Underwear,
                    "the shipped table: 188 game parts, every line valid (problems: " + string.Join("; ", p2) + ")");
            }

            // The coat rule (the game's costume menu, observed 2026-11-27)
            Check(CoatRule.MayPutOn(0, true, 30f), "covering nothing: on anywhere");
            Check(CoatRule.MayPutOn(9, false, 30f), "covering, coat not dropped here (she wears it): on");
            Check(CoatRule.MayPutOn(9, true, 0.98f) && !CoatRule.MayPutOn(9, true, 1.0f) && !CoatRule.MayPutOn(-1, true, 2.6f),
                "covering, coat dropped here: only within 1 m of it (0.98 yes, 1.0 no; -1 = covers everything)");

            // Map names for the Placed tab
            Check(FMF.Logic.MapNames.Display("Apart") == "Apartment" && FMF.Logic.MapNames.Display("StationFront") == "Station Front"
                  && FMF.Logic.MapNames.Display("Park") == "Park" && FMF.Logic.MapNames.Display("TokyoStreet") == "Tokyo Street" && FMF.Logic.MapNames.Display(null) == "-",
                "map names: the table, split at capitals otherwise");

            // Settings tab steps
            Check(FMF.Logic.SettingSteps.Step(0, 1, false) == 0.025 && FMF.Logic.SettingSteps.Step(0, 10, false) == 0.25 && FMF.Logic.SettingSteps.Step(1, 10, true) == 1
                  && FMF.Logic.SettingSteps.Step(0, 1000, true) == 20, "steps: 1/40 of a decimal range, 1 (or 1/50 of a wide range) for whole numbers, round");
            Check(FMF.Logic.SettingSteps.Next(3, 1, 10, true, 1) == 4 && FMF.Logic.SettingSteps.Next(10, 1, 10, true, 1) == 10 && FMF.Logic.SettingSteps.Next(1, 1, 10, true, -1) == 1,
                "whole numbers move by 1 and stop at the ends");
            Check(FMF.Logic.SettingSteps.Next(0.5, 0, 1, false, 1) == 0.525 && FMF.Logic.SettingSteps.Next(0.51, 0, 1, false, 1) == 0.525 && FMF.Logic.SettingSteps.Next(0.51, 0, 1, false, -1) == 0.5,
                "decimals snap to the grid, then step");

            // Saved outfits
            var outfit = new Outfit { Title = "Night walk", Created = new DateTime(2026, 11, 27, 22, 0, 0, DateTimeKind.Utc) };
            outfit.Parts.Add(new OutfitPart { Id = "cl/PetCollar/PetCollar" });
            outfit.Parts.Add(new OutfitPart { Id = "game/SuitChic/0" });
            var bar = new OutfitPart { Kind = OutfitPart.Restraint, Id = "SpreaderBar" };
            bar.Settings["width"] = 26.5;
            outfit.Parts.Add(bar);
            var readBack = Outfit.Parse(outfit.Serialize(), out string outfitProblem);
            Check(readBack != null && outfitProblem == null && readBack.Title == "Night walk" && readBack.Created == outfit.Created && readBack.Parts.Count == 3
                  && readBack.Parts[2].Kind == OutfitPart.Restraint && readBack.Parts[2].Settings["WIDTH"] == 26.5 && readBack.Parts[1].Id == "game/SuitChic/0",
                "an outfit survives writing and reading (title, date, parts, a restraint's settings)");
            Check(readBack.Summary() == "2 items + 1 restraint" && new Outfit().Summary() == "empty", "the card's summary");
            Check(Outfit.Parse("{\"kind\":\"item\"}", out var op1) == null && op1.StartsWith("not an outfit") && Outfit.Parse("{\"kind\":\"outfit\",\"version\":9}", out var op2) == null
                  && op2.Contains("newer") && Outfit.Parse("nope", out var op3) == null && op3.StartsWith("not valid"), "other cards, newer formats and broken files are refused, saying why");
            Check(Outfit.NextTitle(new[] { "Outfit 1", "outfit 2", "Night walk" }) == "Outfit 3" && Outfit.FileName("Night/walk: 2?") == "Night_walk_ 2_.json" && Outfit.FileName("  ") == "outfit.json",
                "new titles count up; file names are safe");

            // Equip / unequip events
            var (onNow, offNow) = WornDiff.Changes(new[] { "game/Cow/1", "cl/PetCollar/PetCollar" }, new[] { "GAME/cow/1", "game/Sweater/0", "game/Bunny/2" });
            Check(onNow.SequenceEqual(new[] { "game/Bunny/2", "game/Sweater/0" }) && offNow.SequenceEqual(new[] { "cl/PetCollar/PetCollar" }),
                "equipped / unequipped between two snapshots, ignoring case, sorted");
            var (none1, none2) = WornDiff.Changes(null, null);
            Check(none1.Count == 0 && none2.Count == 0, "no snapshots: no changes");

            // Live reload: changed pack folders
            var stampA = FMF.Logic.Packs.PackChanges.Stamp(new[] { ("a/pack.json", 100L), ("a/m.glb", 300L) });
            Check(stampA.Files == 2 && stampA.Newest == 300, "a folder's stamp: file count and the newest write");
            var before = new Dictionary<string, FMF.Logic.Packs.FolderStamp> { ["a"] = stampA, ["b"] = new FMF.Logic.Packs.FolderStamp(1, 50), ["gone"] = new FMF.Logic.Packs.FolderStamp(1, 1) };
            var after = new Dictionary<string, FMF.Logic.Packs.FolderStamp> { ["a"] = new FMF.Logic.Packs.FolderStamp(2, 301), ["b"] = new FMF.Logic.Packs.FolderStamp(1, 50), ["new"] = new FMF.Logic.Packs.FolderStamp(3, 9) };
            Check(FMF.Logic.Packs.PackChanges.Changed(before, after).SequenceEqual(new[] { "a", "gone", "new" }), "changed: a newer file, a folder gone, a new folder; an untouched one not");

            // Cosplay Loader outfits kept for a later load
            var kept = new FMF.Logic.ClKept();
            kept.Add(17, 170005, true);
            kept.Add(17, 170004, false);
            kept.Add(9, 90009, false);
            var keptBack = FMF.Logic.ClKept.Parse(kept.Serialize() + "garbage\n1\tx\t1\n", out int keptSkipped);
            Check(keptBack.Count == 3 && keptSkipped == 2 && keptBack.Worn(170005) && !keptBack.Worn(170004)
                  && keptBack.BySeries().SequenceEqual(new[] { (9, 1), (17, 2) }), "kept ids survive the save key, broken lines skipped");
            Check(FMF.Logic.ClKept.Merge(new[] { 170004, 30001 }, keptBack).OrderBy(x => x).SequenceEqual(new[] { 30001, 90009, 170004, 170005 }),
                "the migration gets the save's ids and the kept ones, each once");
            var gaps = new[] { new FMF.Logic.ClMigration.Gap { Series = 17, Uids = new List<int> { 170004, 170005 }, Reason = "x" } };
            var keptNext = FMF.Logic.ClKept.FromGaps(gaps, uid => uid == 170005);
            Check(keptNext.Count == 2 && keptNext.Worn(170005) && !keptNext.Worn(170004) && FMF.Logic.ClKept.FromGaps(null, _ => false).Count == 0,
                "what is still not carried over is kept again, with what was worn");
        }

        private static string FindUp(string relative)
        {
            for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string p = System.IO.Path.Combine(dir.FullName, relative);
                if (System.IO.File.Exists(p)) return p;
            }
            return null;
        }

        private static void ThrowsAny(Action action, string name)
        {
            try { action(); Check(false, name); }
            catch (Exception) { Check(true, name); }
        }
    }
}
