using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Master.Cosplay;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Scripts.InGame;
using FMF.Clothing;
using FMF.Logic.Core;

namespace FMF.Ui
{
    /// <summary>
    /// A registry clothing item as the game knows it: series, index, unique id (10000 x series + index); owned and worn from the
    /// game's equipped table (<c>PlayerCosplayPartsDict</c>: a key = owned, the value = worn; observed 2026-11-27); putting on /
    /// taking off through <c>PlayerFacade.SetCosplayActive</c>, where the game's costume menu ends (it recalculates coverage and
    /// effects). Game parts: <c>game/&lt;series&gt;/&lt;index&gt;</c>; FMF items: their record.
    /// Not yet: the menu's own checks before that call (the coat rule) and its equip motion.
    /// </summary>
    internal static class Clothes
    {
        public static bool Resolve(ItemDef item, out CosplayType series, out int index, out int uid)
        {
            series = default; index = -1; uid = 0;
            if (item == null) return false;
            if (item.Source == ItemSource.Game)
            {
                var parts = item.Id.Split('/');
                if (parts.Length != 3 || !Enum.TryParse(parts[1], out series) || !int.TryParse(parts[2], out index)) return false;
                uid = (int)series * 10000 + index;
                return true;
            }
            foreach (var c in CostumeRecords.Items)
                if (Logic.ItemId.Same(c.Id, item.Id) && c.Added)
                {
                    series = c.Series;
                    index = c.RuntimeId;
                    uid = c.Uid;
                    return true;
                }
            return false;
        }

        public static bool IsOwned(ItemDef item)
        {
            if (!Resolve(item, out _, out _, out int uid)) return false;
            var dict = GameState.GameStateData?.PlayerCosplayPartsDict;
            return dict != null && dict.ContainsKey(uid);
        }

        public static bool IsWorn(ItemDef item)
        {
            if (!Resolve(item, out _, out _, out int uid)) return false;
            var dict = GameState.GameStateData?.PlayerCosplayPartsDict;
            return dict != null && dict.ContainsKey(uid) && dict[uid];
        }

        /// <summary>The unique ids the game counts as owned right now (keys of its equipped table).</summary>
        public static HashSet<int> OwnedNow()
        {
            var set = new HashSet<int>();
            var dict = GameState.GameStateData?.PlayerCosplayPartsDict;
            if (dict != null) foreach (var kv in dict) set.Add(kv.Key);
            return set;
        }

        public static int Uid(ItemDef item) => Resolve(item, out _, out _, out int uid) ? uid : 0;

        /// <summary>Removes the item's key (its "owned"): putting a part on adds the key, so a preview of an unowned part must
        /// take it away again (observed 2026-11-27: the test ring became owned by being previewed).</summary>
        public static void Forget(ItemDef item)
        {
            var dict = GameState.GameStateData?.PlayerCosplayPartsDict;
            int uid = Uid(item);
            if (dict != null && uid != 0 && dict.ContainsKey(uid) && !dict[uid]) dict.Remove(uid);
        }

        /// <summary>Puts it on or takes it off now. Null when done, else why not.</summary>
        public static string Set(ItemDef item, bool on)
        {
            if (!Resolve(item, out var series, out int index, out _)) return "not a costume part the game has";
            var facade = PlayerFacade.Instance;
            if (facade == null) return "she is not in a stage";
            facade.SetCosplayActive(series, index, on);
            return null;
        }
    }
}
