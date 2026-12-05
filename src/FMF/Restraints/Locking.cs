using System;
using ExposureUnnoticed2.Master.Item;
using ExposureUnnoticed2.Scripts.InGame;
using RestraintHub.Logic;
using UnityEngine;

namespace RestraintHub
{
    /// <summary>
    /// (2.4) The player's locks on worn wearables (<c>Keys.Lock</c>, the panel, the phone): a locked one can't be struggled out
    /// of; the game's Handcuff Key (an inventory item, <c>ItemType.HandcuffKey</c>) opens it and takes it off. Locking needs no
    /// key. Saved with the game (<see cref="SaveKey"/>); a lock ends when its restraint comes off any other way (a mission, the
    /// escape key).
    /// </summary>
    internal static class Locking
    {
        internal const string SaveKey = "RestraintHub.KeyLocks";
        internal static readonly KeyLocks Locks = new KeyLocks();
        private static float _saidAt = -10f;

        /// <summary>She carries the Handcuff Key (not dropped somewhere).</summary>
        internal static bool HasKey()
        {
            try { return GameStateFacade.IsBringItem(ItemType.HandcuffKey); }
            catch (Exception e) { HubController.Fail("asking for the handcuff key", e); return false; }
        }

        /// <summary>The player may lock <paramref name="r"/>: a lockable panel wearable, or the in-use wearable of a placeable that
        /// allows it (2.5 <see cref="Placeable.Lockable"/>).</summary>
        internal static bool Lockable(Wearable r) => r != null && r.Lockable && (r.InPanel || InLockablePlaceable(r));

        private static bool InLockablePlaceable(Wearable r)
        {
            foreach (var p in Hub.Places) if (p.InUse == r) return p.Lockable;
            return false;
        }

        internal static bool IsLocked(Wearable r) => r != null && Locks.IsLocked(r.Id);

        /// <summary>Lock <paramref name="r"/>, or open it with the key and take it off. Says what happened. Returns true when
        /// something changed.</summary>
        internal static bool Toggle(Wearable r)
        {
            if (r == null) return false;
            bool locked = Locks.IsLocked(r.Id);
            var result = Locks.Toggle(r.Id, r.Worn, Lockable(r), locked && HasKey());
            Plugin.Logger.LogInfo("[SFM-ACCEPT] lock: " + r.Id + " " + result);
            switch (result)
            {
                case LockResult.Locked:
                    Hub.Message("The " + r.Name + " is locked - only the Handcuff Key opens it.");
                    return true;
                case LockResult.NoKey:
                    Hub.Message("The " + r.Name + " is locked - you need the Handcuff Key.");
                    return false;
                case LockResult.Unlocked:
                    if (Missions.StruggleLocked(r))
                    {
                        Hub.Message("You unlock the " + r.Name + ", but a mission still holds it.");
                        return true;
                    }
                    Hub.Message("You unlock the " + r.Name + " with the Handcuff Key and take it off.");
                    Missions.TakeOff(r, "key");
                    return true;
                default:
                    Hub.Message(!r.Worn ? "The " + r.Name + " is not on." : "The " + r.Name + " can't be locked.");
                    return false;
            }
        }

        /// <summary>The player tried to struggle out of a locked restraint: say why not (at most every 3 s).</summary>
        internal static void SayLocked(Wearable r)
        {
            if (Time.unscaledTime - _saidAt < 3f) return;
            _saidAt = Time.unscaledTime;
            Hub.Message("The " + r.Name + " is locked - " + (HasKey()
                ? "press " + KeySpec.Short(Plugin.LockKey.Value) + " to open it with the Handcuff Key."
                : "you need the Handcuff Key."));
        }

        /// <summary>Every frame in game: locks of restraints that came off end.</summary>
        internal static void Tick()
        {
            foreach (string id in Locks.Tick(Time.deltaTime, i => HubController.Find(i)?.Worn == true))
                Plugin.Logger.LogInfo("[SFM-ACCEPT] lock: " + id + " ended (came off)");
        }

        /// <summary>"locked: Yoke; key: yes" (diagnostics).</summary>
        internal static string Status =>
            "locked: " + (Locks.Count == 0 ? "none" : string.Join(", ", Locks.Ids)) + "; key: " + (HasKey() ? "yes" : "no");

        internal static void OnLoad(string saved)
        {
            Locks.Restore(saved);
            if (Locks.Count > 0) Plugin.Logger.LogInfo("[SFM-ACCEPT] load: key locks " + string.Join(", ", Locks.Ids));
        }

        internal static void OnNewGame() => Locks.Clear();
    }
}
