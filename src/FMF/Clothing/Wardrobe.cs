using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using FMF.Logic;
using HarmonyLib;
using UnityEngine;

namespace FMF.Clothing
{
    /// <summary>
    /// What she wears of FMF's clothing, by item id: saved in the slot under <see cref="SaveKey"/>, handed to the game's equipped
    /// table after a load (the game then equips it like its own costume parts when the stage starts), read back from that table
    /// right before a save.
    /// </summary>
    internal static class Wardrobe
    {
        public const string SaveKey = "FMF.Worn";
        public const string OwnedKey = "FMF.Owned";
        public const string ClKeptKey = "FMF.ClKept";

        public static WornSet Worn = new WornSet();
        /// <summary>FMF items bought in the Online Shop (priced items only; free items are always owned). Same format as the worn set.</summary>
        public static WornSet Owned = new WornSet();

        /// <summary>Config "everything available": every FMF item counts as owned.</summary>
        public static bool EverythingAvailable;

        public static bool IsOwned(ClothingItem item) => item.Price <= 0 || EverythingAvailable || Owned.Contains(item.Id);

        public static void SetOwned(string id, bool owned) => Owned.Set(id, owned);
        private static IntPtr _owner;          // the GameStateData the worn set belongs to (a new game replaces it)
        private static bool _toTable;          // a save was loaded: hand its worn set to the game's table once the records exist
        public static string LastLoad = "-", LastSave = "-"; // diagnostics

        public static void Apply(Harmony harmony)
        {
            var me = typeof(Wardrobe);
            harmony.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save)), postfix: new HarmonyMethod(me, nameof(SavePostfix)));
            harmony.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Load)), postfix: new HarmonyMethod(me, nameof(LoadPostfix)));
        }

        public static bool IsSystemSave() => SaveRapper.IsSystemData || SaveRapper.currentDataPath == SaveRapper.SystemDataPath;

        private static void LoadPostfix()
        {
            try
            {
                if (IsSystemSave()) return;
                Worn = WornSet.Parse(SaveRapper.Load(SaveKey, ""), out int skipped);
                Owned = WornSet.Parse(SaveRapper.Load(OwnedKey, ""), out int skippedOwned);
                skipped += skippedOwned;
                var kept = ClKept.Parse(SaveRapper.Load(ClKeptKey, ""), out int skippedKept);
                skipped += skippedKept;
                ClLegacy.Migrate(Worn, kept);
                _owner = GameState.GameStateData == null ? IntPtr.Zero : GameState.GameStateData.Pointer;
                _toTable = true;
                LastLoad = Worn.Count + " worn (" + string.Join(", ", Worn.Ids) + "), " + Owned.Count + " bought (" + string.Join(", ", Owned.Ids) + ")" + (skipped > 0 ? ", " + skipped + " invalid lines skipped" : "") + ", path=" + SaveRapper.currentDataPath;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] load: " + LastLoad);
                ToGameTable();
            }
            catch (Exception e) { Plugin.Fail("wardrobe: load", e); }
        }

        private static void SavePostfix()
        {
            try
            {
                if (IsSystemSave() || GameState.GameStateData == null) return;
                SaveRapper.Save(SaveKey, Worn.Serialize());
                SaveRapper.Save(OwnedKey, Owned.Serialize());
                SaveRapper.Save(ClKeptKey, ClLegacy.Kept.Serialize());
                LastSave = Worn.Count + " worn (" + string.Join(", ", Worn.Ids) + "), " + Owned.Count + " bought, " + ClLegacy.Kept.Count + " Cosplay Loader ids kept, path=" + SaveRapper.currentDataPath;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] save: " + LastSave);
            }
            catch (Exception e) { Plugin.Fail("wardrobe: save", e); }
        }

        /// <summary>After a load or a new game, once the records exist: FMF's items into the game's equipped table
        /// (<c>PlayerCosplayPartsDict</c>: a key = owned - the Online Shop's "Purchased" and the costume menu read that - the value =
        /// worn; observed 2026-11-27). Owned (free, bought, everything available) or worn items get their key; unbought priced
        /// items lose theirs (a new game gives every record one). Then the safety net for the other entries
        /// (<see cref="CostumeRecords.EnsureEntries"/>).</summary>
        public static void ToGameTable()
        {
            var data = GameState.GameStateData;
            if (data == null || data.PlayerCosplayPartsDict == null) return;
            CheckOwner(data.Pointer);
            if (_toTable)
            {
                bool any = false;
                foreach (var item in CostumeRecords.Items)
                {
                    if (!item.Added) continue;
                    bool worn = Worn.Contains(item.Id);
                    if (worn || IsOwned(item)) data.PlayerCosplayPartsDict[item.Uid] = worn;
                    else data.PlayerCosplayPartsDict.Remove(item.Uid);
                    any = true;
                }
                if (any) _toTable = false;
            }
            CostumeRecords.EnsureEntries();
        }

        /// <summary>Before a save: what the game has worn now, and which priced items it owns (a key in its table: the shop added it
        /// when bought), for every installed FMF item (ids of missing items stay as loaded).</summary>
        public static void FromGameTable()
        {
            var data = GameState.GameStateData;
            if (data == null) return;
            CheckOwner(data.Pointer);
            if (_toTable) return; // loaded but not yet handed over: the loaded set is still right
            var dict = data.PlayerCosplayPartsDict;
            foreach (var item in CostumeRecords.Items)
            {
                if (!item.Added) continue;
                Worn.Set(item.Id, CostumeRecords.WornInGame(item));
                if (item.Price > 0 && dict != null && dict.ContainsKey(item.Uid) && !Owned.Contains(item.Id))
                {
                    Owned.Set(item.Id, true);
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] bought: " + item.Id + " (" + item.Price + " RP; found in the game's table)");
                }
            }
        }

        private static void CheckOwner(IntPtr data)
        {
            if (data == _owner) return;
            // Another game data without a load through SaveManager (new game): nothing of the old save is worn.
            _owner = data;
            Worn = new WornSet();
            Owned = new WornSet();
            ClLegacy.Kept = new ClKept();
            _toTable = true; // a new game made keys for every record: take the unbought ones away again
        }

        public static string Status()
        {
            var parts = new List<string>();
            foreach (var item in CostumeRecords.Items)
                parts.Add(item.Id + ": " + (CostumeRecords.WornInGame(item) ? "worn" : "off") + (BodyObjects.Shown(item) ? ", shown" : ""));
            return "set [" + string.Join(", ", Worn.Ids) + "]; game: " + string.Join("; ", parts) + "; last load " + LastLoad + "; last save " + LastSave;
        }
    }
}
