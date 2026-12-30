using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FMF.Logic;

namespace FMF.Tests
{
    internal static partial class Program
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

        private static int Main(string[] args)
        {
            int w = Array.IndexOf(args, "--write-test-pack");
            if (w >= 0 && w + 1 < args.Length)
            {
                WriteTestPack(args[w + 1]);
                Console.WriteLine("test pack written to " + args[w + 1]);
                return 0;
            }
            ItemIdTests();
            WornSetTests();
            CoverageTests();
            ClPackTests();
            ClMigrationTests();
            SavedCostumeTablesTests();
            GltfTests();
            var (lp, lf) = LinkChainSuite.Run();
            _passed += lp; _failed += lf;
            var (pp, pf) = PoseSuite.Run();
            _passed += pp; _failed += pf;
            Console.WriteLine(_passed + " passed, " + _failed + " failed");
            return _failed == 0 ? 0 : 1;
        }

        private static readonly Dictionary<string, int> Series = new Dictionary<string, int> { ["GeneralHead"] = 0, ["GeneralUpperBody"] = 1, ["Sweater"] = 17 };

        private static byte[] Glb(string json)
        {
            byte[] j = Encoding.UTF8.GetBytes(json);
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("glTF")); w.Write(2u); w.Write(20 + j.Length);
            w.Write(j.Length); w.Write(Encoding.ASCII.GetBytes("JSON")); w.Write(j);
            return ms.ToArray();
        }

        private const string GoodGltf = "{\"nodes\":[{\"name\":\"root\"},{\"mesh\":0,\"skin\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"JOINTS_0\":1,\"WEIGHTS_0\":2}}]}]}";

        private static string Desc(string model, string glb, string extra = "") =>
            "{\"modelName\":\"" + model + "\",\"displayName\":\"" + model + " name\",\"categoryType\":\"Sweater\",\"glb\":\"" + glb + "\",\"materialRef\":\"M\"" + extra + "}";

        private static void ClPackTests()
        {
            Console.WriteLine("ClPacks");
            var cats = Series;
            Check(ClPacks.CheckGlb(new MemoryStream(Glb(GoodGltf))) == null, "a skinned mesh with positions, joints, weights is usable");
            Check(ClPacks.CheckGlb(new MemoryStream(Glb("{\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0}}]}]}"))) == "no node with a mesh and a skin", "a mesh without a skin is not");
            Check(ClPacks.CheckGlb(new MemoryStream(Glb(GoodGltf.Replace(",\"WEIGHTS_0\":2", "")))) == "the skinned mesh has no WEIGHTS_0", "missing weights named");
            Check(ClPacks.CheckGlb(new MemoryStream(Encoding.ASCII.GetBytes("not a glb file at all!!"))) == "Not a GLB", "not a GLB");
            Check(ClPacks.ParseCategory("Sweater", cats) == 17 && ClPacks.ParseCategory("sweater", cats) == 17 && ClPacks.ParseCategory("17", cats) == 17, "category by name, any case, number");
            Check(ClPacks.ParseCategory("Swaeter", cats) == 0 && ClPacks.ParseCategory("99", cats) == 0, "unknown category = the first series, like the loader");
            string err;
            Check(ClPacks.ParseDescriptor("{\"name\":\"A\",\"displayName\":\"A\",\"categoryType\":\"Sweater\",\"glb\":\"a.glb\",\"textures\":{\"baseColor\":\"a.png\"}}", cats, out err) != null, "name + textures.baseColor accepted");
            Check(ClPacks.ParseDescriptor("{\"modelName\":\"A\",\"categoryType\":\"Sweater\",\"glb\":\"a.glb\",\"materialRef\":\"M\"}", cats, out err) == null && err == "Missing 'displayName'", "missing displayName refused");
            Check(ClPacks.ParseDescriptor("{\"modelName\":\"A\",\"displayName\":\"A\",\"categoryType\":\"Sweater\",\"glb\":\"a.glb\"}", cats, out err) == null && err == "'materialRef' Required", "no material refused");

            var files = new Dictionary<string, string>
            {
                [@"M\B\b.json"] = Desc("B", "b.glb"),
                [@"M\B\notes.json"] = "{\"something\":1}",
                [@"M\A\a.cosplay.json"] = Desc("A", "a.glb", ",\"hiddenPartsType\":9"),
                [@"M\A\other.json"] = Desc("Z", "a.glb"),
                [@"M\C\c.json"] = Desc("C", "missing.glb"),
            };
            var glbs = new Dictionary<string, byte[]> { ["a.glb"] = Glb(GoodGltf), ["b.glb"] = Glb(GoodGltf) };
            var folders = new List<ClFolder>
            {
                new ClFolder { Name = "B", Path = @"M\B", JsonFiles = new[] { @"M\B\b.json", @"M\B\notes.json" } },
                new ClFolder { Name = "A", Path = @"M\A", CosplayJsonFiles = new[] { @"M\A\a.cosplay.json" }, JsonFiles = new[] { @"M\A\a.cosplay.json", @"M\A\other.json" } },
                new ClFolder { Name = "C", Path = @"M\C", JsonFiles = new[] { @"M\C\c.json" } },
            };
            var notes = new List<string>();
            var outfits = ClPacks.Scan(folders, f => files[f], path => glbs.TryGetValue(Path.GetFileName(path), out var b) ? new MemoryStream(b) : throw new FileNotFoundException(path), cats, notes);
            Check(outfits.Count == 2 && outfits[0].ItemId == "cl/B/B" && outfits[1].ItemId == "cl/A/A", "folders in the given order; .cosplay.json wins over other json; ids cl/<folder>/<model>");
            Check(outfits[1].Covers == 9 && outfits[1].Category == 17 && outfits[1].DisplayName == "A name", "fields read");
            Check(notes.Count == 2 && notes.Exists(n => n.StartsWith("B/notes.json")) && notes.Exists(n => n.StartsWith("C/c.json: model not usable")), "a non-outfit json and an unreadable model are noted, not counted");
        }

        private static void ClMigrationTests()
        {
            Console.WriteLine("ClMigration");
            var game = new Dictionary<int, int> { [1] = 33, [17] = 4 };
            var outfits = new List<ClOutfit>
            {
                new ClOutfit { Folder = "ChainCollar", ModelName = "ChainCollar", Category = 17 },
                new ClOutfit { Folder = "PetCollar", ModelName = "PetCollar", Category = 17 },
            };
            var worn = new HashSet<int> { 170005, 10002 };
            var plan = ClMigration.Make(game, new[] { 10002, 170004, 170005, 170003, 170005 }, outfits, worn.Contains);
            Check(plan.Mapped.Count == 2 && plan.Mapped[0].Uid == 170004 && plan.Mapped[0].ItemId == "cl/ChainCollar/ChainCollar" && !plan.Mapped[0].Worn
                  && plan.Mapped[1].ItemId == "cl/PetCollar/PetCollar" && plan.Mapped[1].Worn, "the dev copy's save: PetCollar (the 2nd) worn, by rank");
            Check(plan.Leftovers.Count == 2 && plan.Unmapped.Count == 0, "the game's own ids are left alone");
            plan = ClMigration.Make(game, new[] { 170009, 170012 }, outfits, worn.Contains);
            Check(plan.Mapped.Count == 2 && plan.Mapped[0].Uid == 170009 && plan.Mapped[1].Uid == 170012, "any offset (other mods appended first) and gaps: rank decides");
            plan = ClMigration.Make(game, new[] { 170004, 170005 }, outfits.GetRange(1, 1), worn.Contains);
            Check(plan.Mapped.Count == 0 && plan.Unmapped.Count == 1 && plan.Unmapped[0].Uids.Count == 2 && plan.Unmapped[0].Reason.Contains("save has 2") && plan.Leftovers.Count == 2,
                  "a pack removed since: reported, nothing guessed, both ids still taken out");
            plan = ClMigration.Make(game, new[] { 990001 }, outfits, worn.Contains);
            Check(plan.Unmapped.Count == 1 && plan.Unmapped[0].Reason.StartsWith("not a costume series"), "an id outside every series is reported");
            var bad = new List<ClOutfit> { new ClOutfit { Folder = "Bad|Folder", ModelName = "X", Category = 17 } };
            plan = ClMigration.Make(game, new[] { 170004 }, bad, worn.Contains);
            Check(plan.Mapped.Count == 0 && plan.Unmapped.Count == 1 && plan.Unmapped[0].Reason.Contains("cannot be an FMF id"), "a name that cannot be an id is reported");
            Check(ClMigration.Make(game, new[] { 10000, 170000 }, outfits, worn.Contains).Describe(i => "s" + i) == "nothing to migrate", "a clean save: nothing to do");
        }

        // The shape of a slot as the game writes it (Easy Save 3, pretty-printed, bare integer keys), cut down.
        private const string SaveSlotText =
            "{\r\n\t\"Yoke.Chance\" : {\r\n\t\t\"__type\" : \"double\",\r\n\t\t\"value\" : 0\r\n\t},\r\n" +
            "\t\"Mod.Text\" : {\"__type\" : \"string\", \"value\" : \"a \\\"quoted\\\" {brace} [x] : , \\u0041\"},\r\n" +
            "\t\"GameStateData\" : {\r\n\t\t\"__type\" : \"ExposureUnnoticed2.Scripts.InGame.GameStateData,Assembly-CSharp\",\r\n\t\t\"value\" : {\r\n" +
            "\t\t\t\"CurrentStageType\" : 0,\r\n" +
            "\t\t\t\"CosplayPartsOptionDataDict\" : {30008:{\r\n\t\t\t\t\t\"r\" : 255,\r\n\t\t\t\t\t\"invisible\" : false\r\n\t\t\t\t},170005:{\"r\" : 1}\r\n\t\t\t},\r\n" +
            "\t\t\t\"CosplayReinforceLockState\" : {0:[\r\n\t\t\t\t\tfalse,false,false,false\r\n\t\t\t\t],90009:[false,true,false,false]\r\n\t\t\t},\r\n" +
            "\t\t\t\"LoadoutDataList\" : [{\"CosplayPartsOptionDataDict\" : {40008:{\"r\" : 2}}, \"PlayerCosplayPartsDict\" : {40009:true}}],\r\n" +
            "\t\t\t\"PlayerCosplayPartsDict\" : {20011:false,170004:false,170005:true,-3:false},\r\n" +
            "\t\t\t\"CosplayPartsReinforceEffectDict\" : {0:[\r\n\t\t\t\t\t0,0,0\r\n\t\t\t\t],5:[38,14,0],170004:[0,0,0]\r\n\t\t\t},\r\n" +
            "\t\t\t\"Ratio\" : -1.5E-3,\r\n\t\t\t\"Nothing\" : null\r\n\t\t}\r\n\t},\r\n" +
            "\t\"Yoke.Shortcuts\" : {\"__type\" : \"string\", \"value\" : \"\"}\r\n}";

        private static void SavedCostumeTablesTests()
        {
            Console.WriteLine("SavedCostumeTables");
            Check(SavedCostumeTables.TryRead(SaveSlotText, out var t, out string err) && err == null, "a slot as the game writes it is read");
            var expected = new HashSet<int> { 30008, 170005, 0, 90009, 20011, 170004, -3, 5 };
            Check(t.Ids.SetEquals(expected), "every id of the four tables, bare keys, negative ones too");
            Check(!t.Ids.Contains(40008) && !t.Ids.Contains(40009), "tables of the same name nested deeper (loadouts) are not the game's");
            Check(t.TablesFound == 4 && t.IsEquipped(170005) && !t.IsEquipped(170004) && !t.IsEquipped(30008), "the saved equipped state; ids not in that table are not equipped");
            Check(SavedCostumeTables.TryRead(SaveSlotText.Replace("\"PlayerCosplayPartsDict\" : {20011:false,170004:false,170005:true,-3:false}", "\"PlayerCosplayPartsDict\" : null"), out t, out err)
                  && t.TablesFound == 4 && t.EquippedById.Count == 0 && !t.Ids.Contains(20011), "a table saved as null holds nothing");
            Check(!SavedCostumeTables.TryRead("{\"Yoke.Chance\" : {\"__type\" : \"double\", \"value\" : 0}}", out t, out err) && t == null && err.Contains("no GameStateData"), "a file without the game's state");
            Check(!SavedCostumeTables.TryRead("{\"GameStateData\" : {\"__type\" : \"x\", \"value\" : {\"CurrentStageType\" : 0}}}", out _, out err) && err.Contains("none of the costume tables"), "a state without the tables (a changed format) is not trusted");
            bool cutRefused = true;
            for (int cut = 1; cut < SaveSlotText.Length - 1; cut += 7)
                cutRefused &= !SavedCostumeTables.TryRead(SaveSlotText.Substring(0, cut), out _, out err) && err != null;
            Check(cutRefused, "a file cut anywhere is refused with a reason, never half read");
            Check(!SavedCostumeTables.TryRead(SaveSlotText.Replace("20011:false", "abc:false"), out _, out err) && err.Contains("not an id"), "a key that is not a number");
            Check(!SavedCostumeTables.TryRead(SaveSlotText + " x", out _, out err) && err.Contains("after the save"), "text after the file");
            Check(!SavedCostumeTables.TryRead("", out _, out err) && !SavedCostumeTables.TryRead(null, out _, out _), "nothing to read");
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
