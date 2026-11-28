using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using ExposureUnnoticed2.Master.Cosplay;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using FMF.Logic;

namespace FMF.Clothing
{
    /// <summary>
    /// Cosplay Loader's outfit packs without Cosplay Loader: their outfits become FMF clothing (ids "cl/&lt;folder&gt;/&lt;model&gt;"),
    /// and a save it wrote is migrated right after it is loaded (<see cref="ClMigration"/>): its ids are taken out of the game's
    /// tables (left in, they break the game) and what she wore of them goes on as the FMF item. Nothing happens while Cosplay
    /// Loader itself is installed - then those ids are its own.
    /// </summary>
    internal static class ClLegacy
    {
        public const string Guid = "com.TetoraFetora.SFMCosplayLoaderMod";

        private static List<ClOutfit> _outfits;
        private static readonly List<string> _notes = new List<string>();
        private static bool _registered;
        /// <summary>The pack outfits FMF added as clothing.</summary>
        public static readonly List<ClOutfit> Registered = new List<ClOutfit>();
        public static string LastMigration = "-", Packs = "-"; // diagnostics
        /// <summary>The save's Cosplay Loader outfits not carried over (missing or changed packs): kept in FMF's key of the slot and
        /// tried again on every load (<see cref="ClKept"/>).</summary>
        public static ClKept Kept = new ClKept();
        /// <summary>A line for the player after a load (shown once in game), or null.</summary>
        public static string Notice;

        public static bool Installed => IL2CPPChainloader.Instance.Plugins.ContainsKey(Guid);

        /// <summary>FMF replaces Cosplay Loader (plan: "the package tells the player to remove Cosplay Loader"): with it installed, FMF
        /// leaves its outfits to it; this line says which file to remove. Null when it is not installed.</summary>
        public static string RemoveLoaderText()
        {
            if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(Guid, out var info)) return null;
            string file = null;
            try { file = string.IsNullOrEmpty(info.Location) ? null : Path.GetRelativePath(Paths.GameRootPath, info.Location); }
            catch { }
            return "FMF: Cosplay Loader is installed - FMF replaces it. Remove " + (file ?? "its DLL from BepInEx/plugins")
                   + " (keep the ModCosplays and ModMaterials folders: FMF reads them). Until then its outfits are left to it.";
        }

        public static string Root => Path.Combine(Paths.PluginPath, "ModCosplays");

        /// <summary>Cosplay Loader's outfits in its order (scanned once).</summary>
        private static List<ClOutfit> Outfits()
        {
            if (_outfits != null) return _outfits;
            var categories = new Dictionary<string, int>();
            foreach (CosplayType t in Enum.GetValues(typeof(CosplayType))) categories[t.ToString()] = (int)t;
            var folders = new List<ClFolder>();
            if (Directory.Exists(Root))
                foreach (string dir in Directory.GetDirectories(Root, "*", SearchOption.TopDirectoryOnly)) // the loader's call, so its order
                    folders.Add(new ClFolder
                    {
                        Name = Path.GetFileName(dir),
                        Path = dir,
                        CosplayJsonFiles = Directory.GetFiles(dir, "*.cosplay.json", SearchOption.TopDirectoryOnly),
                        JsonFiles = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly),
                    });
            _notes.Clear();
            _outfits = ClPacks.Scan(folders, File.ReadAllText, p => File.OpenRead(p), categories, _notes);
            Packs = _outfits.Count + " outfits in " + folders.Count + " folders" + (_notes.Count > 0 ? " (" + string.Join("; ", _notes) + ")" : "");
            Plugin.Logger.LogInfo("[SFM-ACCEPT] cosplay packs: " + Packs);
            return _outfits;
        }

        /// <summary>Before FMF adds its records: the packs' outfits as FMF clothing, unless Cosplay Loader is installed.</summary>
        public static void RegisterPacks(Il2CppSystem.Collections.Generic.Dictionary<CosplayType, RCosplay> series)
        {
            if (_registered) return;
            _registered = true;
            if (Installed)
            {
                Packs = "Cosplay Loader is installed: its packs stay its own";
                Plugin.Logger.LogInfo("cosplay packs: " + Packs);
                return;
            }
            foreach (var o in Outfits())
            {
                if (!ItemId.IsValid(o.ItemId) || !series.ContainsKey((CosplayType)o.Category))
                {
                    Plugin.Logger.LogWarning("cosplay packs: " + o.Folder + "/" + o.File + " not added (" + (ItemId.IsValid(o.ItemId) ? "no game series " + o.Category : "its names cannot be an FMF id") + ")");
                    continue;
                }
                var outfit = o;
                try
                {
                    CostumeRecords.Register(new ClothingItem
                    {
                        Id = o.ItemId,
                        Series = (CosplayType)o.Category,
                        Name = o.DisplayName,
                        Description = "From the Cosplay Loader pack '" + o.Folder + "'.",
                        Covers = o.Covers,
                        StrangeBonus = o.StrangeBonus,
                        RpBonus = o.RpBonus,
                        DokidokiBonus = o.DokidokiBonus,
                        Build = bodyObject => GlbDrawing.Build(bodyObject, outfit),
                    });
                    Registered.Add(outfit);
                }
                catch (InvalidOperationException e) { Plugin.Logger.LogWarning("cosplay packs: " + o.ItemId + " not added (" + e.Message + ")"); }
            }
        }

        /// <summary>Right after a slot is loaded: Cosplay Loader's ids out of the game's tables, its worn outfits into <paramref name="worn"/>;
        /// <paramref name="kept"/> (the slot's ids that earlier loads could not carry over) is offered again, and what still can't be
        /// carried over becomes <see cref="Kept"/>.</summary>
        public static void Migrate(WornSet worn, ClKept kept)
        {
            var data = GameState.GameStateData;
            var series = MCosplay.dict;
            Kept = kept ?? new ClKept();
            Notice = null;
            if (data == null) return;
            if (Installed)
            {
                LastMigration = "Cosplay Loader is installed: nothing to migrate" + (Kept.Count > 0 ? " (" + Kept.Count + " kept ids left as they are)" : "");
                Notice = RemoveLoaderText();
                return;
            }
            if (series == null) { LastMigration = "the game's costume list is not loaded: not checked"; Plugin.Logger.LogWarning("migration: " + LastMigration); return; }

            var gameRecords = new Dictionary<int, int>();
            var current = new HashSet<int>(); // ids of the records past the game's own that exist now (mods', appended at the title)
            foreach (var kv in series)
            {
                var parts = kv.Value == null ? null : kv.Value.PartsRecords;
                int own = 0;
                // The game's records are assets from its files (positive instance ids); records a mod made at runtime are negative.
                while (parts != null && own < parts.Length && parts[own] != null && parts[own].GetInstanceID() > 0) own++;
                gameRecords[(int)kv.Key] = own;
                for (int i = own; parts != null && i < parts.Length; i++)
                    if (parts[i] != null) current.Add(parts[i].UniqueId);
            }
            var owned = data.PlayerCosplayPartsDict;
            var effects = data.CosplayPartsReinforceEffectDict;
            var locks = data.CosplayReinforceLockState;
            var options = data.CosplayPartsOptionDataDict;

            // The ids the save holds - from the slot file: the game's tables also have an entry for every record there is now (the
            // records are appended at the title), and a Cosplay Loader id can be the number of one of them.
            IEnumerable<int> saved;
            Func<int, bool> wornInSave;
            string source;
            if (ReadSlot(out var file, out string why))
            {
                saved = file.Ids;
                wornInSave = file.IsEquipped;
                source = why;
            }
            else
            {
                var keys = new HashSet<int>();
                if (owned != null) foreach (int k in owned.Keys) keys.Add(k);
                if (effects != null) foreach (int k in effects.Keys) keys.Add(k);
                if (locks != null) foreach (int k in locks.Keys) keys.Add(k);
                if (options != null) foreach (int k in options.Keys) keys.Add(k);
                keys.ExceptWith(current);
                saved = keys;
                wornInSave = uid => owned != null && owned.ContainsKey(uid) && owned[uid];
                source = "the game's tables without the " + current.Count + " ids records have now - the save file could not be read (" + why + ")";
                Plugin.Logger.LogWarning("migration: going by " + source + "; a Cosplay Loader id with the number of such a record is missed");
            }

            // Outfits earlier loads kept: offered again (their packs may be back).
            var fromSave = wornInSave;
            var keptBefore = Kept;
            saved = ClKept.Merge(saved, keptBefore);
            wornInSave = uid => fromSave(uid) || keptBefore.Worn(uid);

            var plan = ClMigration.Make(gameRecords, saved, Outfits(), wornInSave);
            Kept = ClKept.FromGaps(plan.Unmapped, wornInSave);
            if (plan.Leftovers.Count == 0) { LastMigration = "nothing to migrate (" + source + ")"; return; }
            foreach (var m in plan.Mapped)
                if (m.Worn) worn.Set(m.ItemId, true);
            var entries = new RecordEntries(data);
            int reset = 0;
            foreach (int uid in plan.Leftovers)
            {
                if (current.Contains(uid))
                {
                    // A record has this number now: the saved values are the loader's outfit's, the record gets the game's defaults.
                    entries.Write(uid, reset: true);
                    reset++;
                    continue;
                }
                if (owned != null) owned.Remove(uid);
                if (effects != null) effects.Remove(uid);
                if (locks != null) locks.Remove(uid);
                if (options != null) options.Remove(uid);
            }
            LastMigration = plan.Describe(s => ((CosplayType)s).ToString()) + "; " + (plan.Leftovers.Count - reset) + " ids taken out of the game's tables"
                          + (reset > 0 ? ", " + reset + " that records have now set back to the game's defaults" : "") + " (" + source + ")";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] migration: " + LastMigration);
            foreach (var gap in plan.Unmapped)
                Plugin.Logger.LogWarning("migration: Cosplay Loader outfits in " + (CosplayType)gap.Series + " could not be carried over: " + gap.Reason + " - kept in the save for a later load");
            int back = plan.Mapped.Count(m => keptBefore.Ids.Contains(m.Uid));
            var notes = new List<string>();
            if (back > 0) notes.Add(back + " Cosplay Loader item" + (back == 1 ? "" : "s") + " kept from an earlier load carried over now");
            if (Kept.Count > 0)
                notes.Add(Kept.Count + " Cosplay Loader item" + (Kept.Count == 1 ? "" : "s") + " of this save need" + (Kept.Count == 1 ? "s" : "")
                          + " packs that are missing or changed - kept for later (Settings > FMF)");
            if (notes.Count > 0) Notice = "FMF: " + string.Join("; ", notes) + ".";
        }

        /// <summary>The costume ids of the slot just loaded, from its file (Easy Save 3 decrypts it with the game's settings); on
        /// success <paramref name="what"/> says where they came from, else why they could not be read.</summary>
        private static bool ReadSlot(out SavedCostumeTables tables, out string what)
        {
            tables = null;
            string path = SaveRapper.currentDataPath;
            if (string.IsNullOrEmpty(path)) { what = "no slot path"; return false; }
            string text;
            try
            {
                // A new game loads its (empty) slot too, before there is a file [observed 2026-11-26]: nothing saved, nothing to migrate.
                if (!ES3.FileExists(path))
                {
                    tables = new SavedCostumeTables();
                    what = "no save file yet (a new game)";
                    return true;
                }
                text = ES3.LoadRawString(path);
            }
            catch (Exception e) { what = path + ": " + e.Message; return false; }
            if (!SavedCostumeTables.TryRead(text, out tables, out what)) { what = path + ": " + what; return false; }
            what = "save file: " + tables.Ids.Count + " costume ids";
            return true;
        }
    }
}
