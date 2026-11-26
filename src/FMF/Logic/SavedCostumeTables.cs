using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace FMF.Logic
{
    /// <summary>
    /// The ids a save file holds in the game's costume tables, read from the slot's text (Easy Save 3 JSON, as
    /// <c>ES3.LoadRawString</c> returns it) - not from the game's tables after the load: the game adds an entry there for every record it
    /// has when it loads, so with records appended at the title (FMF, NipplePiercings 1.0.3, PaimonPiercings) the loaded tables hold
    /// their ids too, and a Cosplay Loader id the save holds can be the same number as one of them (observed 2026-11-26).
    /// <para>
    /// Format [observed 2026-11-26, slot 0 decrypted]: the top-level key <c>GameStateData</c> is <c>{"__type": ..., "value": {members}}</c>;
    /// each table is a member whose value is an object with bare integer keys (<c>{20011:false,10002:false,...}</c>, values: bool, int
    /// arrays, bool arrays, option objects). Tables of the same name nested deeper (loadouts) are not the game's tables and are skipped.
    /// Verified: L1 (tests), L3 with the dev copy's slots.
    /// </para>
    /// </summary>
    public sealed class SavedCostumeTables
    {
        public const string Equipped = "PlayerCosplayPartsDict";
        public static readonly string[] Tables = { Equipped, "CosplayPartsReinforceEffectDict", "CosplayReinforceLockState", "CosplayPartsOptionDataDict" };

        /// <summary>Every id in any of the tables.</summary>
        public HashSet<int> Ids { get; } = new HashSet<int>();

        /// <summary>The equipped table as saved (id -> equipped).</summary>
        public Dictionary<int, bool> EquippedById { get; } = new Dictionary<int, bool>();

        /// <summary>How many of <see cref="Tables"/> the save has.</summary>
        public int TablesFound { get; private set; }

        public bool IsEquipped(int uid) => EquippedById.TryGetValue(uid, out bool on) && on;

        /// <summary>Reads the tables; false (with the reason) when the text is not a save with the game's state or not readable.</summary>
        public static bool TryRead(string text, out SavedCostumeTables tables, out string error)
        {
            tables = null;
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "the save is empty"; return false; }
            var result = new SavedCostumeTables();
            bool state = false;
            try
            {
                var r = new Reader(text);
                r.Object(top =>
                {
                    if (top != "GameStateData") { r.Skip(); return; }
                    state = true;
                    r.ObjectOrSkip(wrapper =>
                    {
                        if (wrapper != "value") { r.Skip(); return; }
                        r.ObjectOrSkip(member => result.ReadMember(r, member));
                    });
                });
                r.End();
            }
            catch (FormatException e) { error = e.Message; return false; }
            if (!state) { error = "the save has no GameStateData"; return false; }
            if (result.TablesFound == 0) { error = "the save's GameStateData has none of the costume tables"; return false; }
            tables = result;
            return true;
        }

        private void ReadMember(Reader r, string member)
        {
            int table = Array.IndexOf(Tables, member);
            if (table < 0) { r.Skip(); return; }
            TablesFound++;
            r.ObjectOrSkip(key =>
            {
                if (!int.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int uid))
                    throw new FormatException(member + " has a key that is not an id: '" + key + "'");
                Ids.Add(uid);
                if (table == 0 && r.IsBare()) EquippedById[uid] = r.Bare() == "true";
                else r.Skip();
            });
        }

        /// <summary>A small reader for Easy Save 3's JSON (object keys may be bare numbers).</summary>
        private sealed class Reader
        {
            private const string Delimiters = ",:{}[]\"";
            private readonly string _s;
            private int _i;

            public Reader(string s) { _s = s; }

            private void Space()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            private char Peek()
            {
                Space();
                if (_i >= _s.Length) throw new FormatException("the save ends early");
                return _s[_i];
            }

            private void Expect(char c)
            {
                if (Peek() != c) throw new FormatException("expected '" + c + "' at " + _i + ", found '" + _s[_i] + "'");
                _i++;
            }

            private bool Take(char c)
            {
                if (Peek() != c) return false;
                _i++;
                return true;
            }

            public void End()
            {
                Space();
                if (_i < _s.Length) throw new FormatException("unexpected text after the save at " + _i);
            }

            public bool IsBare() => Delimiters.IndexOf(Peek()) < 0;

            public string Bare()
            {
                Space();
                int start = _i;
                while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && Delimiters.IndexOf(_s[_i]) < 0) _i++;
                if (_i == start) throw new FormatException("expected a value at " + _i);
                return _s.Substring(start, _i - start);
            }

            private string Quoted()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (_i >= _s.Length) throw new FormatException("a string does not end");
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (_i >= _s.Length) throw new FormatException("a string does not end");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (_i + 4 > _s.Length || !int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                throw new FormatException("a bad \\u escape at " + _i);
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
            }

            private string Key() => Peek() == '"' ? Quoted() : Bare();

            /// <summary>Reads an object; <paramref name="member"/> gets each key and must read its value.</summary>
            public void Object(Action<string> member)
            {
                Expect('{');
                if (Take('}')) return;
                do
                {
                    string key = Key();
                    Expect(':');
                    member(key);
                }
                while (Take(','));
                Expect('}');
            }

            /// <summary>Like <see cref="Object"/>, but a value that is not an object (null) is skipped.</summary>
            public void ObjectOrSkip(Action<string> member)
            {
                if (Peek() == '{') Object(member);
                else Skip();
            }

            public void Skip()
            {
                char c = Peek();
                if (c == '{') { Object(_ => Skip()); return; }
                if (c == '[')
                {
                    _i++;
                    if (Take(']')) return;
                    do Skip();
                    while (Take(','));
                    Expect(']');
                    return;
                }
                if (c == '"') { Quoted(); return; }
                Bare();
            }
        }
    }
}
