using System;
using System.Collections.Generic;

namespace FMF.Logic.Core
{
    /// <summary>
    /// A slot table: "id = Slot" lines (slot by enum or shown name, see <see cref="Slots.TryParse"/>), '#' starts a comment, blank
    /// lines skipped. FMF ships one for the game's own parts (<c>Data/game-slots.txt</c>). Bad lines are reported, not fatal.
    /// Verified: unit tests (and the shipped table: every line valid).
    /// </summary>
    public sealed class SlotTable
    {
        private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
        public int Count => _slots.Count;

        public bool TryGet(string id, out Slot slot) => _slots.TryGetValue(id ?? "", out slot);

        public static SlotTable Parse(string text, List<string> problems)
        {
            var table = new SlotTable();
            int n = 0;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                n++;
                string line = raw;
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0) continue;
                int eq = line.IndexOf('=');
                string id = eq > 0 ? line.Substring(0, eq).Trim() : "";
                string slotText = eq > 0 ? line.Substring(eq + 1).Trim() : "";
                if (!ItemId.IsValid(id) || !Slots.TryParse(slotText, out var slot)) { problems?.Add("line " + n + ": '" + raw.Trim() + "'"); continue; }
                if (table._slots.ContainsKey(id)) { problems?.Add("line " + n + ": " + id + " listed twice"); continue; }
                table._slots[id] = slot;
            }
            return table;
        }
    }
}
