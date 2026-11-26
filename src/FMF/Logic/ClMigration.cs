using System;
using System.Collections.Generic;
using System.Linq;

namespace FMF.Logic
{
    /// <summary>
    /// What to do with the ids Cosplay Loader left in a save. Cosplay Loader appends its outfits to the game's costume series and
    /// the game saves them by unique id (10000 x series + index), so after it is removed the save holds ids past the game's own
    /// records. Other mods (NipplePiercings, PaimonPiercings, FMF) keep theirs out of the save, so every such id is Cosplay Loader's,
    /// and the game keeps an entry for every record (equipped or not), so a save holds all of them. Within a series they are in
    /// the loader's order (<see cref="ClPacks"/>), whatever came before them: the k-th smallest leftover id is the k-th outfit of
    /// that series. That is only trusted when the counts match; otherwise the series is reported, never guessed. Verified: L1.
    /// </summary>
    public static class ClMigration
    {
        public sealed class Mapping
        {
            public int Uid;
            public string ItemId;
            public bool Worn;
        }

        public sealed class Gap
        {
            public int Series;
            public List<int> Uids = new List<int>();
            public string Reason;
        }

        public sealed class Plan
        {
            public List<Mapping> Mapped = new List<Mapping>();
            public List<Gap> Unmapped = new List<Gap>();
            /// <summary>Every leftover id (to take out of the game's tables).</summary>
            public List<int> Leftovers = new List<int>();

            public string Describe(Func<int, string> seriesName)
            {
                if (Leftovers.Count == 0) return "nothing to migrate";
                var parts = new List<string>();
                if (Mapped.Count > 0)
                    parts.Add("carried over " + string.Join(", ", Mapped.Select(m => m.Uid + " = " + m.ItemId + (m.Worn ? " (worn)" : ""))));
                foreach (var g in Unmapped)
                    parts.Add("NOT carried over in " + seriesName(g.Series) + ": " + string.Join(", ", g.Uids) + " (" + g.Reason + ")");
                return string.Join("; ", parts);
            }
        }

        /// <param name="gameRecords">series -> how many records the game itself has in it</param>
        /// <param name="savedUids">every id the save file holds in its costume tables (<see cref="SavedCostumeTables"/>) - not the
        /// loaded tables, where the game adds an entry for every record it has (mods' records too, when they are appended at the title)</param>
        /// <param name="outfits">Cosplay Loader's outfits now, in its order</param>
        /// <param name="wornInSave">whether the save has that id equipped</param>
        public static Plan Make(IReadOnlyDictionary<int, int> gameRecords, IEnumerable<int> savedUids, IReadOnlyList<ClOutfit> outfits, Func<int, bool> wornInSave)
        {
            var plan = new Plan();
            var bySeries = new SortedDictionary<int, List<int>>();
            foreach (int uid in savedUids.Distinct())
            {
                int series = uid / 10000, index = uid % 10000;
                if (uid < 0 || (gameRecords.TryGetValue(series, out int own) && index < own)) continue;
                if (!bySeries.TryGetValue(series, out var list)) bySeries[series] = list = new List<int>();
                list.Add(uid);
            }
            foreach (var kv in bySeries)
            {
                var uids = kv.Value;
                uids.Sort();
                plan.Leftovers.AddRange(uids);
                if (!gameRecords.ContainsKey(kv.Key))
                {
                    plan.Unmapped.Add(new Gap { Series = kv.Key, Uids = uids, Reason = "not a costume series of the game" });
                    continue;
                }
                var candidates = outfits.Where(o => o.Category == kv.Key).ToList();
                if (candidates.Count != uids.Count)
                {
                    plan.Unmapped.Add(new Gap
                    {
                        Series = kv.Key, Uids = uids,
                        Reason = "the save has " + uids.Count + " Cosplay Loader outfits here, the installed packs " + candidates.Count + " - packs were added, removed or changed since",
                    });
                    continue;
                }
                var invalid = new Gap { Series = kv.Key, Reason = "the pack's folder or model name cannot be an FMF id" };
                for (int i = 0; i < uids.Count; i++)
                {
                    if (!ItemId.IsValid(candidates[i].ItemId)) { invalid.Uids.Add(uids[i]); continue; }
                    plan.Mapped.Add(new Mapping { Uid = uids[i], ItemId = candidates[i].ItemId, Worn = wornInSave(uids[i]) });
                }
                if (invalid.Uids.Count > 0) plan.Unmapped.Add(invalid);
            }
            return plan;
        }
    }
}
