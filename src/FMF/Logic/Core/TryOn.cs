using System;
using System.Collections.Generic;

namespace FMF.Logic.Core
{
    /// <summary>One line of the try-on's change list.</summary>
    public sealed class Change
    {
        public string Id;
        /// <summary>True: goes on; false: comes off.</summary>
        public bool On;
        /// <summary>Why it comes off (e.g. "same slot as Chain Collar"), or null for what the player chose.</summary>
        public string Reason;
        public override string ToString() => (On ? "+ " : "- ") + Id + (Reason != null ? " (" + Reason + ")" : "");
    }

    /// <summary>
    /// The Wardrobe's try-on (UI decision 2026-11-27: left click = preview): what she wears now, the items the player clicked (each
    /// click toggles), and the resulting change list and outfit. An item clicked on goes on (or comes off when worn); an item in an
    /// exclusive slot takes the worn item there off. Nothing here touches the game: the result is shown on a copy of her and worn
    /// with "Wear all" in the change list's order (offs first). Verified: unit tests.
    /// </summary>
    public sealed class TryOn
    {
        private readonly Registry _registry;
        private readonly List<string> _base;
        private readonly List<string> _clicked = new List<string>();

        public TryOn(Registry registry, IEnumerable<string> wornNow)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _base = new List<string>(wornNow ?? Array.Empty<string>());
        }

        public IReadOnlyList<string> Clicked => _clicked;
        public bool IsEmpty => _clicked.Count == 0;

        public void Toggle(string id)
        {
            int i = _clicked.FindIndex(s => ItemId.Same(s, id));
            if (i >= 0) _clicked.RemoveAt(i);
            else _clicked.Add(id);
        }

        public void Clear() => _clicked.Clear();

        /// <summary>What she would wear: the base, then each clicked item in click order.</summary>
        public List<string> Result() => Plan(out _);

        /// <summary>Offs first (with their reason), then ons, in click order.</summary>
        public List<Change> Changes()
        {
            Plan(out var changes);
            var offs = changes.FindAll(c => !c.On);
            offs.AddRange(changes.FindAll(c => c.On));
            return offs;
        }

        private List<string> Plan(out List<Change> changes)
        {
            var worn = new List<string>(_base);
            var log = new List<Change>();
            bool Has(string id) => worn.Exists(s => ItemId.Same(s, id));
            void Remove(string id, string reason)
            {
                worn.RemoveAll(s => ItemId.Same(s, id));
                var put = log.Find(c => c.On && ItemId.Same(c.Id, id));
                if (put != null) log.Remove(put); // went on earlier in this try-on: simply not any more
                else log.Add(new Change { Id = id, On = false, Reason = reason });
            }
            foreach (string id in _clicked)
            {
                if (Has(id)) { Remove(id, null); continue; }
                var item = _registry.Get(id);
                if (item != null && Slots.IsExclusive(item.Slot))
                    foreach (string other in worn.ToArray())
                    {
                        var o = _registry.Get(other);
                        if (o != null && o.Kind == ItemKind.Clothing && o.Slot == item.Slot)
                            Remove(other, "same slot as " + item.Name);
                    }
                worn.Add(id);
                var took = log.Find(c => !c.On && ItemId.Same(c.Id, id));
                if (took != null) log.Remove(took); // it was worn before this try-on and taken off in it: back to no change
                else log.Add(new Change { Id = id, On = true });
            }
            changes = log;
            return worn;
        }
    }
}
