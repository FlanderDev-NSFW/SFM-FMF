using System;
using System.Collections.Generic;

namespace FMF.Logic
{
    /// <summary>
    /// Which FMF items she wears, as saved in the slot (one id per line). Ids of items that are not installed right now are kept
    /// as they are, so removing a pack and adding it again does not lose that it was worn; they are only dropped when the player
    /// takes the item off. Verified: L1.
    /// </summary>
    public sealed class WornSet
    {
        private readonly List<string> _ids = new List<string>();

        public IReadOnlyList<string> Ids => _ids;
        public int Count => _ids.Count;

        public bool Contains(string id)
        {
            foreach (string s in _ids)
                if (ItemId.Same(s, id)) return true;
            return false;
        }

        /// <summary>True when the state changed.</summary>
        public bool Set(string id, bool worn)
        {
            ItemId.Require(id);
            int index = _ids.FindIndex(s => ItemId.Same(s, id));
            if (worn && index < 0) { _ids.Add(id); return true; }
            if (!worn && index >= 0) { _ids.RemoveAt(index); return true; }
            return false;
        }

        public void Clear() => _ids.Clear();

        public string Serialize() => string.Join("\n", _ids);

        /// <summary>Lines that are not valid ids are skipped (and counted), duplicates collapse.</summary>
        public static WornSet Parse(string text, out int skipped)
        {
            var set = new WornSet();
            skipped = 0;
            if (string.IsNullOrEmpty(text)) return set;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                if (!ItemId.IsValid(line)) { skipped++; continue; }
                set.Set(line, true);
            }
            return set;
        }
    }
}
