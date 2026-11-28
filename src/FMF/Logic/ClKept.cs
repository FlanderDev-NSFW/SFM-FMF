using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FMF.Logic
{
    /// <summary>
    /// Cosplay Loader outfits of a save that could not be carried over (their packs are missing or changed): kept in FMF's key of the
    /// slot instead of being lost, and offered to the migration again on every load - once the right packs are installed they are
    /// carried over then. One line per id: <c>&lt;series&gt;\t&lt;id&gt;\t&lt;worn 0/1&gt;</c>. Pure.
    /// </summary>
    public sealed class ClKept
    {
        private readonly SortedDictionary<int, (int Series, bool Worn)> _ids = new SortedDictionary<int, (int, bool)>();

        public int Count => _ids.Count;
        public IEnumerable<int> Ids => _ids.Keys;
        public bool Worn(int uid) => _ids.TryGetValue(uid, out var v) && v.Worn;

        /// <summary>The series with kept ids and how many each (for the report).</summary>
        public IEnumerable<(int Series, int Count)> BySeries() =>
            _ids.Values.GroupBy(v => v.Series).OrderBy(g => g.Key).Select(g => (g.Key, g.Count()));

        public void Add(int series, int uid, bool worn) => _ids[uid] = (series, worn);

        public void Clear() => _ids.Clear();

        public string Serialize()
        {
            var sb = new StringBuilder();
            foreach (var kv in _ids)
                sb.Append(kv.Value.Series.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(kv.Key.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(kv.Value.Worn ? '1' : '0').Append('\n');
            return sb.ToString();
        }

        /// <summary>Reads the key's text; broken lines are skipped and counted.</summary>
        public static ClKept Parse(string text, out int skipped)
        {
            var kept = new ClKept();
            skipped = 0;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                var f = line.Split('\t');
                if (f.Length != 3 || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int series)
                    || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int uid) || (f[2] != "0" && f[2] != "1"))
                { skipped++; continue; }
                kept.Add(series, uid, f[2] == "1");
            }
            return kept;
        }

        /// <summary>The ids to hand the migration: the save file's and the kept ones (each once).</summary>
        public static List<int> Merge(IEnumerable<int> saved, ClKept kept) =>
            (saved ?? Enumerable.Empty<int>()).Concat(kept?.Ids ?? Enumerable.Empty<int>()).Distinct().ToList();

        /// <summary>What the migration could not carry over this time, to keep: every id of its gaps, worn as the save or the old
        /// kept list says.</summary>
        public static ClKept FromGaps(IEnumerable<ClMigration.Gap> gaps, Func<int, bool> worn)
        {
            var kept = new ClKept();
            foreach (var g in gaps ?? Enumerable.Empty<ClMigration.Gap>())
                foreach (int uid in g.Uids) kept.Add(g.Series, uid, worn(uid));
            return kept;
        }
    }
}
