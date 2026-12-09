using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Master.Cosplay;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Object3D.Player.Scripts.Costume;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using ExposureUnnoticed2.Scripts.UI;
using FMF.Logic;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FMF.Clothing
{
    /// <summary>
    /// FMF clothing as records of the game's costume series, managed by the game like its own (menu, equip motion, the equipped
    /// table, <c>PlayerCosplayManager.CalcCostumeEffect</c> for coverage and bonuses) - with three differences:
    /// <list type="bullet">
    /// <item>The record is appended at runtime; its number depends on what else is installed, so it is <b>never saved</b>: right
    ///   before the game writes a slot, every FMF id is taken out of the game's tables (and put back after). What she wears is
    ///   saved by item id in FMF's own key (<see cref="Wardrobe"/>).</item>
    /// <item>The game has no body object for it: <c>CosplayController.SetActiveParts</c> / <c>IsActiveParts</c> skip FMF ids
    ///   (FMF draws the item itself).</item>
    /// <item>Lookups the game answers from tables built at start (<c>MCosplay.GetParts</c>) or from saved data (owned, options) are
    ///   answered for FMF ids.</item>
    /// </list>
    /// Only FMF's own ids are answered, so other mods appending to the same series (NipplePiercings, PaimonPiercings, Cosplay
    /// Loader) keep working.
    /// </summary>
    internal static class CostumeRecords
    {
        private static readonly List<ClothingItem> _items = new List<ClothingItem>();
        private static readonly Dictionary<int, ClothingItem> _byUid = new Dictionary<int, ClothingItem>();
        private static bool _added;
        public static string Status = "not added"; // diagnostics

        public static IReadOnlyList<ClothingItem> Items => _items;

        public static void Register(ClothingItem item)
        {
            ItemId.Require(item.Id);
            if (_added) throw new InvalidOperationException("register clothing before the game's costume list is ready");
            foreach (var other in _items)
                if (ItemId.Same(other.Id, item.Id)) throw new InvalidOperationException("duplicate item id " + item.Id);
            _items.Add(item);
        }

        public static ClothingItem Find(string id)
        {
            foreach (var item in _items)
                if (ItemId.Same(item.Id, id)) return item;
            return null;
        }

        public static void Apply(Harmony harmony)
        {
            var me = typeof(CostumeRecords);
            void Prefix(System.Reflection.MethodBase target, string name) => harmony.Patch(target, prefix: new HarmonyMethod(me, name));
            Prefix(AccessTools.Method(typeof(MCosplay), nameof(MCosplay.GetParts)), nameof(GetPartsPrefix));
            Prefix(AccessTools.Method(typeof(GameStateFacade), nameof(GameStateFacade.IsBringCosplayParts)), nameof(IsBringPrefix));
            Prefix(AccessTools.Method(typeof(GameStateFacade), nameof(GameStateFacade.AddCosplayParts)), nameof(AddCosplayPartsPrefix));
            Prefix(AccessTools.Method(typeof(GameStateFacade), nameof(GameStateFacade.GetCosplayPartsOptionData)), nameof(OptionDataPrefix));
            Prefix(AccessTools.Method(typeof(CosplayController), nameof(CosplayController.SetActiveParts)), nameof(SetActivePartsPrefix));
            Prefix(AccessTools.Method(typeof(CosplayController), nameof(CosplayController.IsActiveParts)), nameof(IsActivePartsPrefix));
            // The game equips from its table when a stage starts: FMF's entries must be in it first.
            Prefix(AccessTools.Method(typeof(PlayerCosplayManager), nameof(PlayerCosplayManager.SetupCostumeFromGameState)), nameof(BeforeSetup));
            harmony.Patch(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save)),
                          prefix: new HarmonyMethod(me, nameof(SavePrefix)), postfix: new HarmonyMethod(me, nameof(SavePostfix)));
            harmony.Patch(AccessTools.Method(typeof(Localizer), nameof(Localizer.Trans), new[] { typeof(string) }),
                          postfix: new HarmonyMethod(me, nameof(TransPostfix)));
        }

        /// <summary>Appends the records once the game's costume list is loaded (at the title, see <see cref="InitializeAtTitle"/>);
        /// true once done.</summary>
        public static bool TryAdd()
        {
            if (_added) return true;
            var series = MCosplay.dict ?? InitializeAtTitle();
            if (series == null) return false;
            ApiGarments.Take(); // code mods' garments (API 2.6): every plugin's Load has run by the title
            ClLegacy.RegisterPacks(series);
            foreach (var item in _items)
                if (!series.ContainsKey(item.Series)) return false;
            var added = new List<string>();
            foreach (var group in GroupBySeries())
            {
                RCosplay record = series[group.Key];
                var parts = record.PartsRecords;
                if (parts == null || parts.Length == 0) return false;
                var grown = new Il2CppReferenceArray<RCosplayParts>(parts.Length + group.Value.Count);
                for (int i = 0; i < parts.Length; i++) grown[i] = parts[i];
                int next = parts.Length;
                foreach (var item in group.Value)
                {
                    item.Record = MakeRecord(item, next);
                    item.RuntimeId = next;
                    item.Uid = item.Record.UniqueId;
                    grown[next++] = item.Record;
                    _byUid[item.Uid] = item;
                    added.Add(item.Id + " = " + group.Key + " #" + item.RuntimeId + " (unique " + item.Uid + ")");
                }
                record.PartsRecords = grown;
            }
            _added = true;
            Status = added.Count + " items: " + string.Join("; ", added);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] clothing: " + Status);
            Wardrobe.ToGameTable();
            return true;
        }

        private static bool _initTried;

        /// <summary>
        /// The game's costume list (<c>MCosplay.dict</c>) is lazy: without Cosplay Loader it stays null at the title and is made only
        /// during the first load, so FMF's records came after it and the load gave them no entries (spike 2). Initialised once when the
        /// title menu is up - as Cosplay Loader's injection there does, and NipplePiercings 1.0.3 - the records are appended before any
        /// load and the game makes their entries itself. Not with Cosplay Loader installed: it initialises the list itself, and a mod that
        /// initialises it first gets its records before the loader's outfits, whose ids the loader keeps in the save (observed with
        /// NipplePiercings 2026-11-26); left to it, FMF appends after them.
        /// </summary>
        private static Il2CppSystem.Collections.Generic.Dictionary<CosplayType, RCosplay> InitializeAtTitle()
        {
            if (_initTried || TitleSceneView.Instance == null) return null;
            _initTried = true;
            if (ClLegacy.Installed) return null;
            try
            {
                MCosplay.CheckInitialize();
                Plugin.Logger.LogInfo("[SFM-ACCEPT] clothing: the game's costume list initialised at the title (" +
                                      (MCosplay.dict == null ? "still empty" : MCosplay.dict.Count + " series") + ")");
            }
            catch (Exception e) { Plugin.Logger.LogWarning("clothing: the game's costume list could not be initialised at the title, the records come after the load: " + e.Message); }
            return MCosplay.dict;
        }

        private static Dictionary<CosplayType, List<ClothingItem>> GroupBySeries()
        {
            var groups = new Dictionary<CosplayType, List<ClothingItem>>();
            foreach (var item in _items)
            {
                if (!groups.TryGetValue(item.Series, out var list)) groups[item.Series] = list = new List<ClothingItem>();
                list.Add(item);
            }
            return groups;
        }

        private static RCosplayParts MakeRecord(ClothingItem item, int id)
        {
            var r = ScriptableObject.CreateInstance<RCosplayParts>();
            r.name = "FMF " + item.Id;
            r.hideFlags = HideFlags.DontUnloadUnusedAsset;
            r.Id = id;
            r.ParentCosplayType = item.Series;
            // the game lifts her by a part's HeelSize only when its category is Shoes (EffectType Heel alone does not; observed
            // 2026-12-03: her model 9.0 cm up with Shoes + 0.09, none with Default + 0.09)
            r.CostumeCategory = item.HeelSize > 0f ? ExposureUnnoticed2.Master.Costume.CostumeCategory.Shoes : ExposureUnnoticed2.Master.Costume.CostumeCategory.Default;
            r.NameKey = item.NameKey;
            r.DescriptionKey = item.DescriptionKey;
            r.HiddenPartsType = (PlayerStateModel.HiddenBodyPartsByCostumeType)item.Covers;
            r.StrangeBonus = item.StrangeBonus;
            r.RpBonus = item.RpBonus;
            r.DokidokiBonus = item.DokidokiBonus;
            r.HeelSize = item.HeelSize;
            // her feet are shaped into the heel by the record's HeelToeShapeScale (her body's Foot_hill = 100 x it; a new record has
            // the game's 1) [observed 2026-12-09: 2 -> Foot_hill 200]
            r.HeelToeShapeScale = item.HeelSize > 0f ? item.HeelShape : 0f;
            // Priced items are sold in the PC Online Shop like the game's (ownership is FMF's: Wardrobe.Owned); free ones are owned.
            r.IsNotSell = item.Price <= 0;
            r.Price = item.Price > 0 ? item.Price : 0;
            r.ReleaseRank = item.Price > 0 ? item.Rank : 0;
            r.CanChangeColor = false;
            r.IsShowCustomizeButton = false;
            // Read of every equipped record when the costume changes; null throws there (NipplePiercings 1.0.1).
            r.ShrinkTypes = new Il2CppStructArray<ShrinkType>(0);
            return r;
        }

        public static bool Ours(int uid, out ClothingItem item) => _byUid.TryGetValue(uid, out item);

        /// <summary>Worn as the game has it (its equipped table).</summary>
        public static bool WornInGame(ClothingItem item)
        {
            var dict = GameState.GameStateData?.PlayerCosplayPartsDict;
            return item.Added && dict != null && dict.ContainsKey(item.Uid) && dict[item.Uid];
        }

        /// <summary>
        /// Every FMF record has the entries the game keeps for each record: equipped (<c>PlayerCosplayPartsDict</c>) and its
        /// enhancement (<c>CosplayPartsReinforceEffectDict</c>, <c>CosplayReinforceLockState</c>). The game makes them when it loads a slot,
        /// but only for records that exist then - FMF's are added later unless the costume list was initialised at the title - and FMF
        /// keeps them out of the save; without them
        /// <c>RCosplayParts.EffectIds</c> throws KeyNotFoundException for a worn record and the stage start stops before she is
        /// placed (she stood outside the map; spike 2, 2026-11-26).
        /// </summary>
        public static void EnsureEntries()
        {
            var data = GameState.GameStateData;
            if (data == null) return;
            var entries = new RecordEntries(data);
            var what = new List<string>();
            int added = 0;
            foreach (var item in _items)
                if (item.Added) added += entries.Write(item.Uid, reset: false, what, equipped: Wardrobe.IsOwned(item) || Wardrobe.Worn.Contains(item.Id));
            if (added == 0) return;
            EntriesAdded += added;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] clothing: " + added + " entries of FMF records added (the game had not made them): " + string.Join(", ", what));
        }

        public static int EntriesAdded; // diagnostics: entries EnsureEntries added since the start

        // --- hooks (each fails open: on an exception the game's own code runs) -------------------------------------------------

        private static bool GetPartsPrefix(int uniqueId, ref RCosplayParts __result)
        {
            if (!Ours(uniqueId, out var item)) return true;
            __result = item.Record;
            return false;
        }

        private static bool IsBringPrefix(int uniqueId, ref bool __result)
        {
            if (!Ours(uniqueId, out var item)) return true;
            __result = Wardrobe.IsOwned(item);
            return false;
        }

        /// <summary>The game adds a bought costume part here (when it calls it; the shop may add the key directly): FMF records the
        /// purchase. The key the game adds is stripped from the save like FMF's other entries.</summary>
        private static bool AddCosplayPartsPrefix(int uniqueId)
        {
            try
            {
                if (!Ours(uniqueId, out var item)) return true;
                Wardrobe.SetOwned(item.Id, true);
                Plugin.Logger.LogInfo("[SFM-ACCEPT] bought: " + item.Id + " (" + item.Price + " RP)");
                return true; // the game adds its key too (the shop shows "Purchased" from it); FMF strips it from the save
            }
            catch (Exception e) { Plugin.Fail("buying", e); return true; }
        }

        private static bool OptionDataPrefix(int uniqueId, ref CosplayPartsOptionData __result)
        {
            if (!Ours(uniqueId, out var item)) return true;
            // Option data is what the shop reads as "bought" (test 2026-11-27): none for an FMF item that is neither owned nor worn.
            __result = Wardrobe.IsOwned(item) || WornInGame(item) ? new CosplayPartsOptionData(uniqueId) : null;
            return false;
        }

        /// <summary>True for an FMF record's number in a controller that has no body object for it.</summary>
        private static bool NoBodyObject(CosplayController controller, int id)
        {
            bool ours = false;
            foreach (var item in _items)
                if (item.RuntimeId == id) { ours = true; break; }
            if (!ours) return false;
            var parts = controller == null ? null : controller.parts;
            return parts == null || id < 0 || id >= parts.Length || parts[id] == null;
        }

        private static bool SetActivePartsPrefix(CosplayController __instance, int id) => !NoBodyObject(__instance, id);

        private static bool IsActivePartsPrefix(CosplayController __instance, int id, ref bool __result)
        {
            if (!NoBodyObject(__instance, id)) return true;
            __result = false;
            return false;
        }

        private static void BeforeSetup(PlayerCosplayManager __instance)
        {
            try
            {
                Wardrobe.ToGameTable();
                BodyObjects.Ensure(__instance == null || __instance.pca == null ? null : __instance.pca.Animator);
            }
            catch (Exception e) { Plugin.Fail("clothing: before the costume setup", e); }
        }

        // --- the game's save never holds FMF ids ---------------------------------------------------------------------------------

        private static Action _putBack;
        public static int Stripped; // diagnostics: entries taken out at the last save

        private static void SavePrefix()
        {
            _putBack = null;
            Stripped = 0;
            try
            {
                var data = GameState.GameStateData;
                if (data == null || _byUid.Count == 0 || Wardrobe.IsSystemSave()) return;
                Wardrobe.FromGameTable(); // what she wears now, by item id, before the ids leave the table
                if (Plugin.DebugNoStrip) { Plugin.Logger.LogWarning("save: DebugNoStrip - FMF records left in the game's tables (test only)"); return; }
                foreach (int uid in _byUid.Keys)
                {
                    int u = uid;
                    var effects = data.CosplayPartsReinforceEffectDict;
                    if (effects != null && effects.ContainsKey(u)) { var v = effects[u]; effects.Remove(u); _putBack += () => effects[u] = v; Stripped++; }
                    var locks = data.CosplayReinforceLockState;
                    if (locks != null && locks.ContainsKey(u)) { var v = locks[u]; locks.Remove(u); _putBack += () => locks[u] = v; Stripped++; }
                    var owned = data.PlayerCosplayPartsDict;
                    if (owned != null && owned.ContainsKey(u)) { var v = owned[u]; owned.Remove(u); _putBack += () => owned[u] = v; Stripped++; }
                    var options = data.CosplayPartsOptionDataDict;
                    if (options != null && options.ContainsKey(u)) { var v = options[u]; options.Remove(u); _putBack += () => options[u] = v; Stripped++; }
                }
                Plugin.Logger.LogInfo("[SFM-ACCEPT] save: " + Stripped + " entries of FMF records kept out of the game's tables");
            }
            catch (Exception e) { Plugin.Fail("keeping FMF records out of the save", e); }
        }

        private static void SavePostfix()
        {
            try { _putBack?.Invoke(); }
            catch (Exception e) { Plugin.Fail("putting FMF records back after saving", e); }
            _putBack = null;
        }

        private static void TransPostfix(string key, ref string __result)
        {
            if (key == null || !key.StartsWith("fmf_", StringComparison.Ordinal)) return;
            foreach (var item in _items)
            {
                if (key == item.NameKey) { __result = item.Name; return; }
                if (key == item.DescriptionKey) { __result = item.Description; return; }
            }
        }
    }
}
