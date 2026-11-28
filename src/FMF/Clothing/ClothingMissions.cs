using System;
using System.Collections.Generic;
using System.Linq;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Scripts.InGame;
using FMF.Logic.Core;
using RestraintHub;
using UnityEngine;
using Clothes = FMF.Ui.Clothes;

namespace FMF.Clothing
{
    /// <summary>
    /// Clothing for Custom Missions v2 scripts (plan D: "clothing missions next to RtHub_*"): functions <c>FMF_*</c> to list, check,
    /// equip and unequip every clothing item FMF knows (the game's parts and pack items, by their stable ids), and the events
    /// <c>FMF_OnEquip</c> / <c>FMF_OnUnequip</c>. The rules are the Wardrobe's: only owned items, the game's coat rule; unequipping
    /// always works. Uses the hub's connection to Custom Missions (<see cref="Missions.Cm"/>); without it nothing is registered.
    /// Documented for mission authors in <c>docs/Missions.md</c>.
    /// </summary>
    internal static class ClothingMissions
    {
        public const int ApiVersion = 1;
        public static string Status = "not connected";

        private static readonly Dictionary<string, string> _lastError = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> _by = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // id -> mission that changed it
        private static List<string> _worn;
        private static IntPtr _player, _state;
        private static float _settleUntil;

        private static Cm2 Cm => Missions.Cm;
        private static Registry Reg => Items.Registry;

        public static void Init()
        {
            if (Cm == null) { Status = "Custom Missions v2 not connected"; return; }
            try
            {
                Register("FMF_ApiVersion", (a, t) => Cm.Of(ApiVersion));
                Register("FMF_Clothing", (a, t) =>
                {
                    string slot = Cm.Text(Cm.Arg(a, "slot", 0));
                    IEnumerable<ItemDef> items = Reg.Query(ItemKind.Clothing);
                    if (!string.IsNullOrEmpty(slot))
                    {
                        if (!Slots.TryParse(slot, out var s)) { SetError(t, "no slot '" + slot + "' (" + string.Join(", ", Slots.Order.Select(Slots.Name)) + ")"); return Cm.List(new List<object>()); }
                        items = items.Where(i => i.Slot == s);
                    }
                    SetError(t, "");
                    return Cm.List(items.Select(i => (object)Cm.Of(i.Id)).ToList());
                });
                Register("FMF_Equipped", (a, t) => Cm.List(Worn().Select(id => (object)Cm.Of(id)).ToList()));
                // Queries with an id: false / null for an unknown id, with the reason for FMF_LastError ("" when found).
                Register("FMF_IsEquipped", (a, t) => Query(t, a, item => Cm.Of(Clothes.IsWorn(item)), Cm.Of(false)));
                Register("FMF_IsOwned", (a, t) => Query(t, a, item => Cm.Of(Clothes.IsOwned(item)), Cm.Of(false)));
                Register("FMF_Name", (a, t) => Query(t, a, item => Cm.Of(item.Name), Cm.Null));
                Register("FMF_Slot", (a, t) => Query(t, a, item => Cm.Of(Slots.Name(item.Slot)), Cm.Null));
                Register("FMF_CanEquip", (a, t) => Answer(t, Find(a, out var item) ?? WhyNot(item)));
                Register("FMF_Equip", (a, t) => Answer(t, Equip(a, t)));
                Register("FMF_Unequip", (a, t) => Answer(t, Unequip(a, t)));
                Register("FMF_LastError", (a, t) => Cm.Of(_lastError.TryGetValue(Cm.ProgramOf(t) ?? "", out var e) ? e : ""));
                Status = "connected, API " + ApiVersion;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] missions: clothing functions FMF_* registered (API " + ApiVersion + ")");
            }
            catch (Exception e)
            {
                Status = "registering the clothing functions failed: " + e.Message;
                Plugin.Logger.LogWarning(Status + Environment.NewLine + e);
            }
        }

        private static void Register(string name, Func<object, object, object> fn)
        {
            Cm.Register(name, (a, t) =>
            {
                try { return fn(a, t); }
                catch (Exception e)
                {
                    Plugin.Fail(name, e);
                    SetError(t, "internal error: " + e.Message);
                    return Cm.Null;
                }
            });
        }

        private static object Query(object thread, object args, Func<ItemDef, object> answer, object otherwise)
        {
            string error = Find(args, out var item);
            SetError(thread, error ?? "");
            return error == null ? answer(item) : otherwise;
        }

        private static object Answer(object thread, string error)
        {
            SetError(thread, error ?? "");
            if (error != null) Plugin.Logger.LogInfo("[SFM-ACCEPT] mission '" + (Cm.ProgramOf(thread) ?? "?") + "': refused: " + error);
            return Cm.Of(error == null);
        }

        private static void SetError(object thread, string error) => _lastError[Cm.ProgramOf(thread) ?? ""] = error;

        private static bool InGame() => PlayerController.Instance != null && GameState.GameStateData != null;

        /// <summary>The item of argument "id" (position 0): null when found, else why not.</summary>
        private static string Find(object args, out ItemDef item)
        {
            string id = Cm.Text(Cm.Arg(args, "id", 0));
            item = string.IsNullOrEmpty(id) ? null : Reg.Get(id);
            if (string.IsNullOrEmpty(id)) return "no id given";
            if (item == null || item.Kind != ItemKind.Clothing) { item = null; return "no clothing item '" + id + "' (FMF_Clothing() lists them)"; }
            return null;
        }

        /// <summary>Why it can't be equipped now (the Wardrobe's rules), or null.</summary>
        private static string WhyNot(ItemDef item)
        {
            if (!InGame()) return "not in a stage";
            if (Clothes.IsWorn(item)) return item.Name + " is equipped already";
            if (!Clothes.IsOwned(item)) return item.Name + " is not owned" + (item.Price > 0 ? " (" + item.Price + " RP in the PC Online Shop)" : "");
            string coat = Clothes.CoatRefusal(item);
            if (coat != null) return coat;
            return null;
        }

        private static string Equip(object args, object thread)
        {
            string error = Find(args, out var item) ?? WhyNot(item);
            if (error != null) return error;
            error = Clothes.Set(item, true);
            if (error != null) return error;
            string program = Cm.ProgramOf(thread) ?? "?";
            _by[item.Id] = program;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] mission '" + program + "': equipped " + item.Id);
            return null;
        }

        private static string Unequip(object args, object thread)
        {
            string error = Find(args, out var item);
            if (error != null) return error;
            if (!InGame()) return "not in a stage";
            if (!Clothes.IsWorn(item)) return item.Name + " is not equipped";
            error = Clothes.Set(item, false);
            if (error != null) return error;
            string program = Cm.ProgramOf(thread) ?? "?";
            _by[item.Id] = program;
            Plugin.Logger.LogInfo("[SFM-ACCEPT] mission '" + program + "': unequipped " + item.Id);
            return null;
        }

        private static List<string> Worn() => InGame() ? Reg.Query(ItemKind.Clothing).Where(Clothes.IsWorn).Select(i => i.Id).ToList() : new List<string>();

        /// <summary>
        /// Every frame in game: the events for what was equipped or unequipped since the last look - by a mission (its name in "by")
        /// or the player ("player"). Not while FMF's screen is open (its previews come and go; what stays counts when it closes),
        /// and not for the first 3 s after a load or a new stage (the game dresses her from the save).
        /// </summary>
        public static void Tick()
        {
            if (Cm == null) return;
            if (!InGame()) { _worn = null; return; }
            IntPtr player = PlayerController.Instance.Pointer, state = GameState.GameStateData.Pointer;
            if (player != _player || state != _state)
            {
                _player = player;
                _state = state;
                _settleUntil = Time.unscaledTime + 3f;
                _worn = null;
            }
            if (Ui.FmfScreen.IsOpen || Ui.FmfScreen.Status == "open") return; // its previews; what stays counts once it has closed
            var now = Worn();
            if (_worn == null || Time.unscaledTime < _settleUntil) { _worn = now; _by.Clear(); return; }
            var (on, off) = WornDiff.Changes(_worn, now);
            _worn = now;
            foreach (string id in on) Event("FMF_OnEquip", id);
            foreach (string id in off) Event("FMF_OnUnequip", id);
        }

        private static void Event(string name, string id)
        {
            string by = _by.TryGetValue(id, out var p) ? p : "player";
            _by.Remove(id);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] event: " + name + " " + id + " by " + by);
            try
            {
                Cm.SetEvent(name, Cm.Named(new[]
                {
                    new KeyValuePair<string, object>("id", Cm.Of(id)),
                    new KeyValuePair<string, object>("name", Cm.Of(Reg.Get(id)?.Name ?? id)),
                    new KeyValuePair<string, object>("by", Cm.Of(by)),
                }));
            }
            catch (Exception e) { Plugin.Fail("event " + name, e); }
        }
    }
}
