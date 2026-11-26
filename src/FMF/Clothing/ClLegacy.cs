using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using ExposureUnnoticed2.Master.Cosplay;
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
        public static string LastMigration = "-", Packs = "-"; // diagnostics

        public static bool Installed => IL2CPPChainloader.Instance.Plugins.ContainsKey(Guid);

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
                        Build = null, // drawing GLB outfits is spike 5
                    });
                }
                catch (InvalidOperationException e) { Plugin.Logger.LogWarning("cosplay packs: " + o.ItemId + " not added (" + e.Message + ")"); }
            }
        }

        /// <summary>Right after a slot is loaded: Cosplay Loader's ids out of the game's tables, its worn outfits into <paramref name="worn"/>.</summary>
        public static void Migrate(WornSet worn)
        {
            var data = GameState.GameStateData;
            var series = MCosplay.dict;
            if (data == null) return;
            if (Installed) { LastMigration = "Cosplay Loader is installed: nothing to migrate"; return; }
            if (series == null) { LastMigration = "the game's costume list is not loaded: not checked"; Plugin.Logger.LogWarning("migration: " + LastMigration); return; }

            var gameRecords = new Dictionary<int, int>();
            foreach (var kv in series)
            {
                var parts = kv.Value == null ? null : kv.Value.PartsRecords;
                int own = 0;
                // The game's records are assets from its files (positive instance ids); records a mod made at runtime are negative.
                while (parts != null && own < parts.Length && parts[own] != null && parts[own].GetInstanceID() > 0) own++;
                gameRecords[(int)kv.Key] = own;
            }
            var saved = new List<int>();
            var owned = data.PlayerCosplayPartsDict;
            var effects = data.CosplayPartsReinforceEffectDict;
            var locks = data.CosplayReinforceLockState;
            var options = data.CosplayPartsOptionDataDict;
            if (owned != null) foreach (int k in owned.Keys) saved.Add(k);
            if (effects != null) foreach (int k in effects.Keys) saved.Add(k);
            if (locks != null) foreach (int k in locks.Keys) saved.Add(k);
            if (options != null) foreach (int k in options.Keys) saved.Add(k);

            var plan = ClMigration.Make(gameRecords, saved, Outfits(), uid => owned != null && owned.ContainsKey(uid) && owned[uid]);
            if (plan.Leftovers.Count == 0) { LastMigration = "nothing to migrate"; return; }
            foreach (var m in plan.Mapped)
                if (m.Worn) worn.Set(m.ItemId, true);
            foreach (int uid in plan.Leftovers)
            {
                if (owned != null) owned.Remove(uid);
                if (effects != null) effects.Remove(uid);
                if (locks != null) locks.Remove(uid);
                if (options != null) options.Remove(uid);
            }
            LastMigration = plan.Describe(s => ((CosplayType)s).ToString()) + "; " + plan.Leftovers.Count + " ids taken out of the game's tables";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] migration: " + LastMigration);
            foreach (var gap in plan.Unmapped)
                Plugin.Logger.LogWarning("migration: Cosplay Loader outfits in " + (CosplayType)gap.Series + " could not be carried over: " + gap.Reason);
        }
    }
}
