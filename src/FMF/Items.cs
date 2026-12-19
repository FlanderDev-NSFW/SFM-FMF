using System;
using System.Collections.Generic;
using System.Text;
using ExposureUnnoticed2.Master.Cosplay;
using ExposureUnnoticed2.Scripts.Base;
using FMF.Clothing;
using FMF.Logic;
using FMF.Logic.Core;
using RestraintHub;

namespace FMF
{
    /// <summary>
    /// FMF's item registry, filled from its sources as they appear:
    /// <list type="bullet">
    /// <item>"game": the game's own costume parts (records that are assets: positive instance id; records other mods add at runtime
    /// are negative and skipped), ids <c>game/&lt;series&gt;/&lt;index&gt;</c>, slot guessed from the record's flags
    /// (<see cref="SlotGuess.FromGameFlags"/>), name / price / rank from the record.</item>
    /// <item>"clothing": FMF's clothing records (packs, Cosplay Loader packs), slot from the item or guessed from the model's skin
    /// weights.</item>
    /// <item>"hub": the restraint mods' wearables and placeables (<c>rh/&lt;hub id&gt;</c>), refreshed when a mod registers more.</item>
    /// </list>
    /// Only data; the sources still put things on.
    /// </summary>
    internal static class Items
    {
        public static readonly Registry Registry = new Registry();
        private static bool _game, _clothing;
        private static int _hubCount = -1;
        public static string Status = "not filled yet";

        /// <summary>The shipped slot table of the game's parts (embedded <c>Data/game-slots.txt</c>).</summary>
        private static SlotTable GameSlots => _gameSlots ??= LoadGameSlots();
        private static SlotTable _gameSlots;

        private static SlotTable LoadGameSlots()
        {
            var problems = new List<string>();
            string text = "";
            using (var stream = typeof(Items).Assembly.GetManifestResourceStream("FMF.Data.game-slots.txt"))
                if (stream != null) using (var reader = new System.IO.StreamReader(stream)) text = reader.ReadToEnd();
            var table = SlotTable.Parse(text, problems);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] items: game-slots.txt " + table.Count + " parts" + (problems.Count > 0 ? "; problems: " + string.Join("; ", problems) : ""));
            return table;
        }

        /// <summary>Every frame once FMF's records are in the game's tables (cheap when nothing changed).</summary>
        public static void Tick()
        {
            if (!_clothing) { _clothing = true; Fill("clothing", ClothingItems()); }
            if (!_game && MCosplay.dict != null) { _game = true; Fill("game", GameParts(out int skipped), skipped > 0 ? skipped + " runtime records of other mods skipped" : null); }
            int hub = Hub.All.Count + Hub.Places.Count;
            if (hub != _hubCount) { _hubCount = hub; Fill("hub", HubItems()); }
        }

        private static void Fill(string source, List<ItemDef> items, string note = null)
        {
            var refused = Registry.ReplaceSource(source, items);
            Status = Describe();
            Plugin.Logger.LogInfo("[SFM-ACCEPT] items: " + source + " " + (items.Count - refused.Count) + (note != null ? " (" + note + ")" : "") +
                                  (refused.Count > 0 ? "; refused: " + string.Join("; ", refused) : "") + " -> " + Status);
        }

        private static List<ItemDef> ClothingItems()
        {
            var list = new List<ItemDef>();
            foreach (var item in CostumeRecords.Items)
            {
                ClOutfit outfit = null;
                foreach (var o in ClLegacy.Registered) if (Logic.ItemId.Same(o.ItemId, item.Id)) { outfit = o; break; }
                list.Add(new ItemDef
                {
                    Id = item.Id,
                    Kind = ItemKind.Clothing,
                    Source = ItemSource.Pack,
                    Set = item.Set ?? (outfit != null ? outfit.Folder : Logic.ItemId.Pack(item.Id)),
                    Price = item.Price,
                    Rank = item.Rank,
                    Name = item.Name,
                    Description = item.Description,
                    Slot = item.Slot != Slot.None ? item.Slot : outfit != null ? GlbDrawing.SlotOf(outfit) : Slot.Accessories,
                    Covers = item.Covers,
                    StrangeBonus = item.StrangeBonus,
                    Connectors = item.Connectors,
                });
            }
            return list;
        }

        private static List<ItemDef> GameParts(out int skipped)
        {
            var list = new List<ItemDef>();
            var table = new StringBuilder("id\tseries\tname\tguessed slot\tisHat\tisStocking\tisEyeMask\tcategory\thides\tprice\trank\tstrange\trp\tdokidoki\tsubclass\n");
            skipped = 0;
            int unlisted = 0;
            foreach (var kv in MCosplay.dict)
            {
                var series = kv.Value;
                if (series?.PartsRecords == null) continue;
                string setName = Translate(series.SeriesNameKey, kv.Key.ToString());
                foreach (var p in series.PartsRecords)
                {
                    if (p == null) continue;
                    if (p.GetInstanceID() < 0) { skipped++; continue; } // made at runtime: FMF's own or another mod's
                    string id = "game/" + kv.Key + "/" + p.Id;
                    var guess = GameSlots.TryGet(id, out var listed) ? listed : SlotGuess.FromGameFlags(p.IsHat, p.IsStocking, p.IsEyeMaskEffect, (int)p.CostumeCategory, (int)p.HiddenPartsType);
                    if (!GameSlots.TryGet(id, out _)) unlisted++;
                    table.Append("game/").Append(kv.Key).Append('/').Append(p.Id).Append('\t').Append(setName).Append('\t').Append(Translate(p.NameKey, "?")).Append('\t')
                         .Append(guess).Append('\t').Append(p.IsHat).Append('\t').Append(p.IsStocking).Append('\t').Append(p.IsEyeMaskEffect).Append('\t')
                         .Append(p.CostumeCategory).Append('\t').Append((int)p.HiddenPartsType).Append('\t').Append(p.Price).Append('\t').Append(p.ReleaseRank).Append('\t')
                         .Append(p.StrangeBonus).Append('\t').Append(p.RpBonus).Append('\t').Append(p.DokidokiBonus).Append('\t').Append(p.GetIl2CppType().Name).Append('\n');
                    list.Add(new ItemDef
                    {
                        Id = "game/" + kv.Key + "/" + p.Id,
                        Kind = ItemKind.Clothing,
                        Source = ItemSource.Game,
                        Set = setName,
                        Name = Translate(p.NameKey, kv.Key + " " + p.Id),
                        Description = Translate(p.DescriptionKey, ""),
                        Slot = guess,
                        Covers = (int)p.HiddenPartsType,
                        StrangeBonus = p.StrangeBonus,
                        Price = p.Price,
                        Rank = p.ReleaseRank,
                    });
                }
            }
            try
            {
                string dir = System.IO.Path.Combine(BepInEx.Paths.CachePath, "FMF");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "game-parts.tsv"), table.ToString());
            }
            catch (Exception e) { Plugin.Logger.LogWarning("items: game-parts.tsv not written: " + e.Message); }
            if (unlisted > 0) Plugin.Logger.LogWarning("items: " + unlisted + " game parts are not in game-slots.txt (a game update?) - their slots are guessed");
            return list;
        }

        private static List<ItemDef> HubItems()
        {
            var list = new List<ItemDef>();
            foreach (var w in Hub.All)
            {
                if (!w.InPanel) continue; // a placeable's in-use state: listed with the placeable
                list.Add(new ItemDef { Id = "rh/" + w.Id, Kind = ItemKind.Restraint, Source = ItemSource.Mod, Set = w.Id, Name = Label(w), Holds = w.Holds, Settings = Settings(w) });
            }
            foreach (var p in Hub.Places)
                list.Add(new ItemDef { Id = "rh/" + p.Id, Kind = ItemKind.Placeable, Source = ItemSource.Mod, Set = p.Id, Name = Label(p), Settings = Settings(p) });
            return list;
        }

        private static string Label(HubItem item)
        {
            try { return item.Label?.Invoke() ?? item.Id; }
            catch { return item.Id; }
        }

        private static IReadOnlyList<SettingDef> Settings(HubItem item)
        {
            var list = new List<SettingDef>();
            if (item.Settings != null)
                foreach (var s in item.Settings) list.Add(new SettingDef { Name = s.Name, Label = s.Name, Unit = s.Unit ?? "" });
            return list;
        }

        private static string Translate(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            try
            {
                string t = Localizer.Trans(key);
                return string.IsNullOrEmpty(t) || t == key ? fallback : t;
            }
            catch { return fallback; }
        }

        /// <summary>Counts by kind and source, clothing by slot.</summary>
        public static string Describe()
        {
            var kinds = new SortedDictionary<string, int>();
            var slots = new Dictionary<Slot, int>();
            foreach (var item in Registry.Query())
            {
                string k = item.Kind + "/" + item.Source;
                kinds[k] = (kinds.TryGetValue(k, out int n) ? n : 0) + 1;
                if (item.Kind == ItemKind.Clothing) slots[item.Slot] = (slots.TryGetValue(item.Slot, out int m) ? m : 0) + 1;
            }
            var sb = new StringBuilder(Registry.Count + " items: ");
            foreach (var kv in kinds) sb.Append(kv.Key).Append(' ').Append(kv.Value).Append(", ");
            sb.Append("clothing by slot:");
            foreach (var s in Slots.Order) if (slots.TryGetValue(s, out int c)) sb.Append(' ').Append(Slots.Name(s)).Append(' ').Append(c).Append(',');
            if (slots.TryGetValue(Slot.None, out int none)) sb.Append(" Other ").Append(none);
            return sb.ToString().TrimEnd(',');
        }

        /// <summary>Diagnostics: the items of one slot ("Top") or kind ("Restraint"), "id = name" each.</summary>
        public static string List(string what)
        {
            var sb = new StringBuilder();
            bool isSlot = Slots.TryParse(what, out var slot);
            bool isKind = Enum.TryParse(what, true, out ItemKind kind);
            foreach (var item in Registry.Query(isKind && !isSlot ? kind : (ItemKind?)null, isSlot ? slot : (Slot?)null))
                sb.Append(item.Id).Append(" = ").Append(item.Name).Append(item.Price > 0 ? " [" + item.Price + " RP, rank " + item.Rank + "]" : "").Append("; ");
            return sb.Length == 0 ? "none" : sb.ToString();
        }
    }
}
