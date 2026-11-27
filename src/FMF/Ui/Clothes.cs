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
    /// The menu's one check before that call is the coat rule (<see cref="CoatRefusal"/>); it plays no equip motion (observed
    /// 2026-11-27: <c>OnClickEquip</c> -> <c>GetDropClothesInSameArea</c> -> <c>PlayerCosplayManager.SetCosplayActive</c>, no action).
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

        /// <summary>The game's record of the item (its own or FMF's), or null.</summary>
        public static RCosplayParts Record(ItemDef item)
        {
            if (!Resolve(item, out _, out _, out int uid)) return null;
            try { return MCosplay.GetParts(uid); }
            catch { return null; }
        }

        /// <summary>
        /// The game's coat rule (<see cref="CoatRule"/>) for putting the item on now: null when allowed, else the game's own message
        /// ("You need to be near the coat to wear casual clothes."). Coverage from the game's record, so FMF items count alike.
        /// </summary>
        public static string CoatRefusal(ItemDef item)
        {
            var record = Record(item);
            if (record == null) return null;
            int covers = (int)record.HiddenPartsType;
            if (covers == 0) return null;
            var drop = ExposureUnnoticed2.Scripts.InGame.DroppedItemManager.Instance?.GetDropClothesInSameArea();
            var her = PlayerController.Instance;
            float distance = drop != null && her != null ? UnityEngine.Vector3.Distance(her.transform.position, drop.Position) : 0f;
            if (CoatRule.MayPutOn(covers, drop != null, distance)) return null;
            string text = null;
            try { text = ExposureUnnoticed2.Scripts.Base.Localizer.Trans("ui_cant_take_hide_costume_near_coat"); }
            catch { }
            return string.IsNullOrEmpty(text) || text == "ui_cant_take_hide_costume_near_coat" ? "You need to be near the coat to wear casual clothes." : text;
        }

        /// <summary>Puts it on or takes it off now (no checks; the game's menu plays no motion either). Null when done, else why not.</summary>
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
