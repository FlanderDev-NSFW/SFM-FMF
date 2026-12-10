using System;
using System.Collections.Generic;

namespace FMF.Logic.Core
{
    /// <summary>
    /// Every item FMF knows, from every source, by stable id (case-insensitive). Sources register their items as they appear (game
    /// parts once the game's tables exist, packs at the title, restraint mods when they register with the hub) and may replace
    /// their whole set (<see cref="ReplaceSource"/>, e.g. after live reload). Queries return items in the Wardrobe's order: kind,
    /// slot, set, name. Verified: unit tests.
    /// </summary>
    public sealed class Registry
    {
        private readonly Dictionary<string, ItemDef> _items = new Dictionary<string, ItemDef>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _sourceOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Changes with every add / remove (the UI rebuilds its lists when it differs).</summary>
        public int Version { get; private set; }
        public int Count => _items.Count;

        /// <param name="source">who registers it ("game", "clothing", "hub" ...), for <see cref="ReplaceSource"/></param>
        public void Add(ItemDef item, string source)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            ItemId.Require(item.Id);
            if (string.IsNullOrWhiteSpace(item.Name)) item.Name = item.Id;
            if (_items.TryGetValue(item.Id, out var existing))
                throw new InvalidOperationException("item '" + item.Id + "' is already registered (by " + _sourceOf[existing.Id] + ")");
            _items[item.Id] = item;
            _sourceOf[item.Id] = source ?? "";
            Version++;
        }

        /// <summary>Removes everything the source registered and adds its new set. Ids another source owns are refused (returned).</summary>
        public List<string> ReplaceSource(string source, IEnumerable<ItemDef> items)
        {
            var refused = new List<string>();
            var mine = new List<string>();
            foreach (var kv in _sourceOf) if (string.Equals(kv.Value, source, StringComparison.OrdinalIgnoreCase)) mine.Add(kv.Key);
            foreach (string id in mine) { _items.Remove(id); _sourceOf.Remove(id); }
            if (mine.Count > 0) Version++;
            foreach (var item in items)
            {
                try { Add(item, source); }
                catch (Exception e) when (e is InvalidOperationException || e is ArgumentException) { refused.Add(item?.Id + ": " + e.Message); }
            }
            return refused;
        }

        public ItemDef Get(string id) => id != null && _items.TryGetValue(id, out var item) ? item : null;

        public string SourceOf(string id) => id != null && _sourceOf.TryGetValue(id, out string s) ? s : null;

        /// <summary>Items matching every given filter (null = any), sorted for display.</summary>
        public List<ItemDef> Query(ItemKind? kind = null, Slot? slot = null, string set = null, string text = null, Func<ItemDef, bool> where = null)
        {
            var list = new List<ItemDef>();
            foreach (var item in _items.Values)
            {
                if (kind.HasValue && item.Kind != kind.Value) continue;
                if (slot.HasValue && item.Slot != slot.Value) continue;
                if (set != null && !string.Equals(item.Set, set, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(text) && !Matches(item, text)) continue;
                if (where != null && !where(item)) continue;
                list.Add(item);
            }
            list.Sort(Compare);
            return list;
        }

        /// <summary>The sets present (for "By set"), each with its count: the game's sets first, then those of packs and mods, each
        /// group in name order. A set counts as the game's when any of its items is.</summary>
        public List<KeyValuePair<string, int>> Sets(ItemKind kind)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var game = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _items.Values)
            {
                if (item.Kind != kind) continue;
                string set = item.Set ?? "";
                counts[set] = (counts.TryGetValue(set, out int n) ? n : 0) + 1;
                if (item.Source == ItemSource.Game) game.Add(set);
            }
            var list = new List<KeyValuePair<string, int>>();
            foreach (var kv in counts) if (game.Contains(kv.Key)) list.Add(kv);
            foreach (var kv in counts) if (!game.Contains(kv.Key)) list.Add(kv);
            return list;
        }

        private static bool Matches(ItemDef item, string text)
        {
            foreach (string word in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if ((item.Name ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (item.Set ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        private static int SlotRank(Slot s)
        {
            for (int i = 0; i < Slots.Order.Count; i++) if (Slots.Order[i] == s) return i;
            return Slots.Order.Count;
        }

        private static int Compare(ItemDef a, ItemDef b)
        {
            int c = a.Kind.CompareTo(b.Kind);
            if (c == 0) c = SlotRank(a.Slot).CompareTo(SlotRank(b.Slot));
            if (c == 0) c = string.Compare(a.Set, b.Set, StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            return c;
        }
    }
}
