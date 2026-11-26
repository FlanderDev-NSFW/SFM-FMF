using System;
using System.Collections.Generic;

namespace RestraintHub.Logic
{
    /// <summary>What the player asked of a lock (<see cref="KeyLocks.Toggle"/>).</summary>
    public enum LockResult
    {
        /// <summary>It was open and is locked now (no key needed).</summary>
        Locked,
        /// <summary>It was locked and the key opened it.</summary>
        Unlocked,
        /// <summary>It is locked and she has no key: stays locked.</summary>
        NoKey,
        /// <summary>It is not worn, or can't be locked: nothing changed.</summary>
        NotLockable,
    }

    /// <summary>
    /// The wearables the player locked: no struggling out of them until the game's Handcuff Key opens them. Locking needs no key.
    /// A lock ends when its restraint comes off (any way: a mission, the escape key, the mod). Pure: what is worn and whether she
    /// has the key come in from the caller.
    /// </summary>
    public sealed class KeyLocks
    {
        /// <summary>How long a locked restraint may take to show as worn after a load before its lock is dropped.</summary>
        public const float SeenTimeout = 5f;

        private sealed class Entry { public bool Seen; public float Waited; }

        private readonly Dictionary<string, Entry> _locks = new Dictionary<string, Entry>(StringComparer.Ordinal);

        public int Count => _locks.Count;
        public IEnumerable<string> Ids => _locks.Keys;

        public bool IsLocked(string id) => id != null && _locks.ContainsKey(id);

        /// <summary>Lock it if open, else open it with the key. <paramref name="worn"/> / <paramref name="lockable"/>: the
        /// restraint is on and may be locked; <paramref name="hasKey"/>: she carries the Handcuff Key.</summary>
        public LockResult Toggle(string id, bool worn, bool lockable, bool hasKey)
        {
            if (id == null) return LockResult.NotLockable;
            if (IsLocked(id))
            {
                if (!hasKey) return LockResult.NoKey;
                _locks.Remove(id);
                return LockResult.Unlocked;
            }
            if (!worn || !lockable) return LockResult.NotLockable;
            _locks[id] = new Entry { Seen = true };
            return LockResult.Locked;
        }

        public bool Drop(string id) => id != null && _locks.Remove(id);

        public void Clear() => _locks.Clear();

        /// <summary>Advance by <paramref name="dt"/> seconds: drop the locks of restraints that came off (or, after a load, never
        /// showed as worn within <see cref="SeenTimeout"/>). Returns the dropped ids.</summary>
        public List<string> Tick(float dt, Func<string, bool> worn)
        {
            var dropped = new List<string>();
            if (!(dt > 0f)) dt = 0f;
            foreach (var pair in new List<KeyValuePair<string, Entry>>(_locks))
            {
                var e = pair.Value;
                if (worn(pair.Key)) { e.Seen = true; e.Waited = 0f; continue; }
                if (!e.Seen)
                {
                    e.Waited += dt;
                    if (e.Waited <= SeenTimeout) continue;
                }
                _locks.Remove(pair.Key);
                dropped.Add(pair.Key);
            }
            return dropped;
        }

        // --- in the save file: the locked ids, one per line ---------------------------------------------------------------

        public string Serialize() => string.Join("\n", _locks.Keys);

        /// <summary>Replace the locks with the ones in <paramref name="text"/> (from <see cref="Serialize"/>). They are not yet
        /// seen worn: the restraints read their own state from the save after this.</summary>
        public void Restore(string text)
        {
            _locks.Clear();
            if (string.IsNullOrEmpty(text)) return;
            foreach (string line in text.Split('\n'))
            {
                string id = line.Trim();
                if (id.Length > 0) _locks[id] = new Entry();
            }
        }
    }
}
