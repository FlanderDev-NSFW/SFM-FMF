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

        public static WornSet Worn = new WornSet();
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
                ClLegacy.Migrate(Worn);
                _owner = GameState.GameStateData == null ? IntPtr.Zero : GameState.GameStateData.Pointer;
                _toTable = true;
                LastLoad = Worn.Count + " worn (" + string.Join(", ", Worn.Ids) + ")" + (skipped > 0 ? ", " + skipped + " invalid lines skipped" : "") + ", path=" + SaveRapper.currentDataPath;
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
                LastSave = Worn.Count + " worn (" + string.Join(", ", Worn.Ids) + "), path=" + SaveRapper.currentDataPath;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] save: " + LastSave);
            }
            catch (Exception e) { Plugin.Fail("wardrobe: save", e); }
        }

        /// <summary>After a load: the loaded worn set into the game's equipped table (once the records exist) - the game makes no
        /// equipped entry for a record the save does not have (observed 2026-11-26), it is FMF's - then the safety net for the
        /// other entries (<see cref="CostumeRecords.EnsureEntries"/>).</summary>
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
                    data.PlayerCosplayPartsDict[item.Uid] = Worn.Contains(item.Id);
                    any = true;
                }
                if (any) _toTable = false;
            }
            CostumeRecords.EnsureEntries();
        }

        /// <summary>Before a save: what the game has worn now, for every installed FMF item (ids of missing items stay as loaded).</summary>
        public static void FromGameTable()
        {
            var data = GameState.GameStateData;
            if (data == null) return;
            CheckOwner(data.Pointer);
            if (_toTable) return; // loaded but not yet handed over: the loaded set is still right
            foreach (var item in CostumeRecords.Items)
                if (item.Added) Worn.Set(item.Id, CostumeRecords.WornInGame(item));
        }

        private static void CheckOwner(IntPtr data)
        {
            if (data == _owner) return;
            // Another game data without a load through SaveManager (new game): nothing of the old save is worn.
            _owner = data;
            Worn = new WornSet();
            _toTable = false;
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
