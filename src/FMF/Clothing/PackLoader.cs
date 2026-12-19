using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using ExposureUnnoticed2.Master.Cosplay;
using FMF.Logic.Packs;

namespace FMF.Clothing
{
    /// <summary>
    /// FMF's own item packs (format 1, mods/FMF/docs/PackFormat.md) from <c>BepInEx/plugins/FMF/Packs/&lt;pack&gt;/</c>: each folder is read
    /// and checked (<see cref="PackFormat.Read"/>), every problem logged with its file and field, and each item without an error
    /// becomes FMF clothing (a runtime costume record in its series, drawn by <see cref="GlbDrawing"/> when first worn). A pack id
    /// that another pack already uses is refused. <see cref="Reload"/> reads a pack again while the game runs (live reload, see
    /// <see cref="PackWatcher"/>).
    /// </summary>
    internal static class PackLoader
    {
        public static readonly List<PackItem> Loaded = new List<PackItem>();
        public static string Status = "no packs read yet";

        /// <summary>The current version of each loaded item (the costume records' drawing reads it, so a reload takes effect).</summary>
        private static readonly Dictionary<string, PackItem> _current = new Dictionary<string, PackItem>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Pack folder -> its pack id, for the packs that were loaded at the start.</summary>
        private static readonly Dictionary<string, string> _folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Root => Path.Combine(Paths.PluginPath, "FMF", "Packs");

        private static Pack Read(string dir) =>
            PackFormat.Read(dir, File.Exists, File.ReadAllBytes,
                d => Directory.Exists(d) ? Directory.GetFiles(d, "*.json") : Array.Empty<string>(),
                new HashSet<string>(Enum.GetNames(typeof(CosplayType))), HerSkeleton.Set);

        private static (int Errors, int Warnings) Report(string dir, Pack pack)
        {
            int errors = 0, warnings = 0;
            foreach (var p in pack.Problems)
            {
                if (p.Severity == Severity.Error) errors++; else warnings++;
                Plugin.Logger.LogWarning("[SFM-ACCEPT] packs: " + Path.GetFileName(dir) + ": " + p);
            }
            return (errors, warnings);
        }

        public static void Register()
        {
            if (!Directory.Exists(Root)) { Status = "no Packs folder (" + Root + ")"; return; }
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int packs = 0, items = 0, errors = 0, warnings = 0;
            foreach (string dir in Directory.GetDirectories(Root))
            {
                Pack pack;
                try { pack = Read(dir); }
                catch (Exception e) { Plugin.Logger.LogWarning("packs: " + Path.GetFileName(dir) + " could not be read: " + e.Message); continue; }
                var (e1, w1) = Report(dir, pack);
                errors += e1;
                warnings += w1;
                if (pack.Id == null) continue;
                if (!ids.Add(pack.Id)) { Plugin.Logger.LogWarning("[SFM-ACCEPT] packs: " + Path.GetFileName(dir) + ": the pack id '" + pack.Id + "' is used by another pack - not loaded"); continue; }
                packs++;
                _folders[Path.GetFullPath(dir)] = pack.Id;
                foreach (var item in pack.Items)
                {
                    var it = item;
                    string id = it.Def.Id;
                    try
                    {
                        CostumeRecords.Register(new ClothingItem
                        {
                            Id = id,
                            Series = (CosplayType)Enum.Parse(typeof(CosplayType), it.Series),
                            Name = it.Def.Name,
                            Description = string.IsNullOrEmpty(it.Def.Description) ? "From the FMF pack '" + pack.Name + "'." : it.Def.Description,
                            Slot = it.Def.Slot,
                            Set = pack.Name,
                            Covers = it.Def.Covers,
                            StrangeBonus = it.StrangeBonus,
                            RpBonus = it.RpBonus,
                            DokidokiBonus = it.DokidokiBonus,
                            Price = it.Def.Price,
                            Rank = it.Def.Rank,
                            Connectors = it.Def.Connectors,
                            Build = bodyObject => GlbDrawing.Build(bodyObject, _current.TryGetValue(id, out var now) ? now : it),
                        });
                        Loaded.Add(it);
                        _current[id] = it;
                        items++;
                    }
                    catch (InvalidOperationException e) { Plugin.Logger.LogWarning("packs: " + id + " not added (" + e.Message + ")"); }
                }
            }
            Status = packs + " packs, " + items + " items, " + errors + " errors, " + warnings + " warnings";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] packs: " + Status);
        }

        /// <summary>
        /// Reads a pack again while the game runs: its problems are logged, each item that was loaded at the start takes the new
        /// version (model, textures, material - rebuilt on her if she wears it, its icon made again); what only a restart can change
        /// (items added or removed, a new pack, the name, slot, set, price, coverage, bonuses of a costume record) is said. Returns a
        /// line for the player.
        /// </summary>
        public static string Reload(string dir)
        {
            string full = Path.GetFullPath(dir);
            string folder = Path.GetFileName(full);
            if (!Directory.Exists(full)) return "pack '" + folder + "' removed - restart the game to drop its items";
            if (!_folders.TryGetValue(full, out string packId)) return "new pack '" + folder + "' - restart the game to load it";
            Pack pack;
            try { pack = Read(full); }
            catch (Exception e) { return "pack '" + folder + "' could not be read: " + e.Message; }
            var (errors, warnings) = Report(full, pack);
            if (pack.Id == null || !string.Equals(pack.Id, packId, StringComparison.OrdinalIgnoreCase))
                return "pack '" + folder + "': its id changed or is missing - restart the game";

            GlbDrawing.Forget(full);
            var rebuilt = new List<string>();
            var restart = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in pack.Items)
            {
                string id = item.Def.Id;
                seen.Add(id);
                if (!_current.TryGetValue(id, out var old)) { restart.Add(id + " (new)"); continue; }
                var changed = RecordChanges(old, item);
                if (changed.Count > 0) restart.Add(id + " (" + string.Join(", ", changed) + ")");
                _current[id] = item;
                int index = Loaded.IndexOf(old);
                if (index >= 0) Loaded[index] = item;
                Ui.Icons.Forget(id);
                BodyObjects.Rebuild(id);
                rebuilt.Add(id);
            }
            foreach (var id in _current.Keys.Where(k => k.StartsWith(packId + "/", StringComparison.OrdinalIgnoreCase) && !seen.Contains(k)).ToList())
                restart.Add(id + " (removed or now with an error)");

            string line = "pack '" + pack.Name + "' reloaded: " + rebuilt.Count + (rebuilt.Count == 1 ? " item" : " items") + " updated"
                          + (errors + warnings > 0 ? ", " + errors + " errors, " + warnings + " warnings (see the log)" : "")
                          + (restart.Count > 0 ? "; after a restart: " + string.Join("; ", restart) : "");
            Plugin.Logger.LogInfo("[SFM-ACCEPT] packs: " + line);
            return line;
        }

        /// <summary>What changed in the costume record's data (only a restart applies it).</summary>
        private static List<string> RecordChanges(PackItem a, PackItem b)
        {
            var list = new List<string>();
            if (a.Def.Name != b.Def.Name) list.Add("name");
            if (a.Def.Description != b.Def.Description) list.Add("description");
            if (a.Def.Slot != b.Def.Slot) list.Add("slot");
            if (a.Series != b.Series) list.Add("series");
            if (a.Def.Covers != b.Def.Covers) list.Add("covers");
            if (a.Def.Price != b.Def.Price || a.Def.Rank != b.Def.Rank) list.Add("price / rank");
            if (a.StrangeBonus != b.StrangeBonus || a.RpBonus != b.RpBonus || a.DokidokiBonus != b.DokidokiBonus) list.Add("bonuses");
            return list;
        }
    }
}
