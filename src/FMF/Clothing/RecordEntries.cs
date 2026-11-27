using System.Collections.Generic;
using ExposureUnnoticed2.Scripts.InGame;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace FMF.Clothing
{
    /// <summary>
    /// The entries the game keeps for every costume record in its state, with the game's defaults: equipped
    /// (<c>PlayerCosplayPartsDict</c>, false), enhancement effects (<c>CosplayPartsReinforceEffectDict</c>, the game's default from
    /// <c>GameStateFacade.CreateDefaultReinforceEffectCosplayParts</c>, 3 ints) and lock state (<c>CosplayReinforceLockState</c>, 4 bools,
    /// the length taken from the game's entries). Options (<c>CosplayPartsOptionDataDict</c>) exist only for bought records.
    /// One instance per pass (the defaults are made once).
    /// </summary>
    internal sealed class RecordEntries
    {
        private readonly GameStateData _data;
        private Il2CppSystem.Collections.Generic.Dictionary<int, Il2CppStructArray<int>> _defaults;
        private int _lockLength = -1;

        public RecordEntries(GameStateData data)
        {
            _data = data;
        }

        /// <summary>Writes the record's missing entries - or, with <paramref name="reset"/>, all of them (and drops its options);
        /// returns how many were written, and names them in <paramref name="written"/> ("10033 equipped").
        /// <paramref name="equipped"/> false leaves the equipped table alone (its key means "owned": not for an unbought item).</summary>
        public int Write(int uid, bool reset, List<string> written = null, bool equipped = true)
        {
            int count = 0;
            void Note(string table)
            {
                count++;
                written?.Add(uid + " " + table);
            }
            var owned = _data.PlayerCosplayPartsDict;
            if (equipped && owned != null && (reset || !owned.ContainsKey(uid)))
            {
                owned[uid] = false;
                Note("equipped");
            }
            var effects = _data.CosplayPartsReinforceEffectDict;
            if (effects != null && (reset || !effects.ContainsKey(uid)))
            {
                _defaults ??= GameStateFacade.CreateDefaultReinforceEffectCosplayParts();
                effects[uid] = _defaults != null && _defaults.ContainsKey(uid) ? _defaults[uid] : new Il2CppStructArray<int>(3);
                Note("effects");
            }
            var locks = _data.CosplayReinforceLockState;
            if (locks != null && (reset || !locks.ContainsKey(uid)))
            {
                if (_lockLength < 0)
                {
                    _lockLength = 4; // the game's entries have 4 (observed); taken from one of them
                    foreach (var kv in locks)
                    {
                        if (kv.Value != null) _lockLength = kv.Value.Length;
                        break;
                    }
                }
                locks[uid] = new Il2CppStructArray<bool>(_lockLength);
                Note("lock state");
            }
            var options = _data.CosplayPartsOptionDataDict;
            if (reset && options != null && options.ContainsKey(uid))
            {
                options.Remove(uid);
                Note("options removed");
            }
            return count;
        }
    }
}
