using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using ExposureUnnoticed2.Master.Cosplay;
using FMF.Logic.Packs;

namespace FMF.Clothing
{
    /// <summary>
    /// FMF's own item packs (format 1, mods/FMF/docs/PackFormat.md) from <c>BepInEx/plugins/FMF/Packs/&lt;pack&gt;/</c>: each folder is read
    /// and checked (<see cref="PackFormat.Read"/>), every problem logged with its file and field, and each item without an error
    /// becomes FMF clothing (a runtime costume record in its series, drawn by <see cref="GlbDrawing"/> when first worn). A pack id
    /// that another pack already uses is refused.
    /// </summary>
    internal static class PackLoader
    {
        public static readonly List<PackItem> Loaded = new List<PackItem>();
        public static string Status = "no packs read yet";

        public static string Root => Path.Combine(Paths.PluginPath, "FMF", "Packs");

        public static void Register()
        {
            if (!Directory.Exists(Root)) { Status = "no Packs folder (" + Root + ")"; return; }
            var series = new HashSet<string>(Enum.GetNames(typeof(CosplayType)));
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int packs = 0, items = 0, errors = 0, warnings = 0;
            foreach (string dir in Directory.GetDirectories(Root))
            {
                Pack pack;
                try
                {
                    pack = PackFormat.Read(dir, File.Exists, File.ReadAllBytes,
                        d => Directory.Exists(d) ? Directory.GetFiles(d, "*.json") : Array.Empty<string>(), series, HerSkeleton.Set);
                }
                catch (Exception e) { Plugin.Logger.LogWarning("packs: " + Path.GetFileName(dir) + " could not be read: " + e.Message); continue; }
                foreach (var p in pack.Problems)
                {
                    if (p.Severity == Severity.Error) errors++; else warnings++;
                    Plugin.Logger.LogWarning("[SFM-ACCEPT] packs: " + Path.GetFileName(dir) + ": " + p);
                }
                if (pack.Id == null) continue;
                if (!ids.Add(pack.Id)) { Plugin.Logger.LogWarning("[SFM-ACCEPT] packs: " + Path.GetFileName(dir) + ": the pack id '" + pack.Id + "' is used by another pack - not loaded"); continue; }
                packs++;
                foreach (var item in pack.Items)
                {
                    var it = item;
                    try
                    {
                        CostumeRecords.Register(new ClothingItem
                        {
                            Id = it.Def.Id,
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
                            Build = bodyObject => GlbDrawing.Build(bodyObject, it),
                        });
                        Loaded.Add(it);
                        items++;
                    }
                    catch (InvalidOperationException e) { Plugin.Logger.LogWarning("packs: " + it.Def.Id + " not added (" + e.Message + ")"); }
                }
            }
            Status = packs + " packs, " + items + " items, " + errors + " errors, " + warnings + " warnings";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] packs: " + Status);
        }
    }
}
