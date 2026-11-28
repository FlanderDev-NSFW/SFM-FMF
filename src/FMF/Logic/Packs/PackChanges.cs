using System;
using System.Collections.Generic;
using System.Linq;

namespace FMF.Logic.Packs
{
    /// <summary>A pack folder's state for live reload: how many files, and the newest change (UTC ticks).</summary>
    public readonly struct FolderStamp : IEquatable<FolderStamp>
    {
        public readonly int Files;
        public readonly long Newest;
        public FolderStamp(int files, long newest) { Files = files; Newest = newest; }
        public bool Equals(FolderStamp o) => Files == o.Files && Newest == o.Newest;
        public override bool Equals(object o) => o is FolderStamp s && Equals(s);
        public override int GetHashCode() => Files * 397 ^ Newest.GetHashCode();
    }

    /// <summary>
    /// Live reload (plan: "a changed pack file is reloaded and the worn item rebuilt without restarting"): which pack folders
    /// changed between two looks - a file written, added or removed. A folder that appears or disappears counts as changed too
    /// (the loader then says that a restart is needed).
    /// </summary>
    public static class PackChanges
    {
        public static List<string> Changed(IReadOnlyDictionary<string, FolderStamp> before, IReadOnlyDictionary<string, FolderStamp> now)
        {
            var changed = new List<string>();
            foreach (var kv in now)
                if (!before.TryGetValue(kv.Key, out var was) || !was.Equals(kv.Value)) changed.Add(kv.Key);
            foreach (var key in before.Keys)
                if (!now.ContainsKey(key)) changed.Add(key);
            return changed.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The stamp of a folder's files (path, last write UTC ticks).</summary>
        public static FolderStamp Stamp(IEnumerable<(string Path, long Written)> files)
        {
            int n = 0;
            long newest = 0;
            foreach (var f in files) { n++; newest = Math.Max(newest, f.Written); }
            return new FolderStamp(n, newest);
        }
    }
}
