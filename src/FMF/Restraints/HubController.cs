using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using Il2CppInterop.Runtime.Attributes;
using RestraintHub.Logic;
using SfmKit.Game;
using UnityEngine;
using Key = UnityEngine.InputSystem.Key;
using Keyboard = UnityEngine.InputSystem.Keyboard;

namespace RestraintHub
{
    /// <summary>
    /// Runs the hub every frame: the panel (U), the list of worn items and its selection, the select key, F and + / - for
    /// the selected wearable, the list on screen. Bridge diagnostics: <c>game get RestraintHub.HubController::Status</c>,
    /// <c>game call RestraintHub.HubController SelectNext</c> (session with --allow-invoke).
    /// <para><b>Not API:</b> public only so the dev bridge can reach it (an injected MonoBehaviour). Wearable mods use
    /// <see cref="Hub"/> and <see cref="Wearable"/>; this class may change in any version.</para>
    /// </summary>
    public sealed class HubController : MonoBehaviour
    {
        internal static HubController Instance;
        public HubController(IntPtr pointer) : base(pointer) { }

        /// <summary>The game's own handcuffs in the list (id; not a registered restraint): F goes to the game when selected.</summary>
        internal const string HandcuffsId = "(handcuffs)";

        /// <summary>"selected X; list A, B; ..." for diagnostics.</summary>
        public static string Status = "";

        /// <summary>The panel: "open, tab Wearables, rows: ..." or "closed" (diagnostics).</summary>
        public static string PanelStatus => Instance?.Panel?.Status ?? "no hub";

        /// <summary>The placed objects on this map: "Apart: Hogtie (1.20, 0.00, -2.40) (3 in all)"; * = she is in it (diagnostics).</summary>
        public static string PlacedStatus => Placements.Describe();

        /// <summary>Diagnostics (AgentProbe): place the placeable with this id where she stands, as the panel's Place does.</summary>
        public static string Place(string id)
        {
            foreach (var p in Hub.Places)
                if (p.Id == id) return Placements.Place(p) ?? "placed";
            return "no placeable " + id;
        }

        /// <summary>The ecstasy gauge and what the hub adds: "0.420, worn 0.02/s, scale 1" (diagnostics).</summary>
        public static string ArousalStatus => Arousal.Status;

        /// <summary>The player's locks: "locked: Yoke; key: no" (diagnostics).</summary>
        public static string LockStatus => Locking.Status;

        /// <summary>Diagnostics (bridge, --allow-invoke): what Keys.Lock does for the restraint with this id.</summary>
        public static string ToggleLock(string id)
        {
            var r = Find(id);
            if (r == null) return "no restraint " + id;
            Locking.Toggle(r);
            return Locking.Status;
        }

        /// <summary>"2 effects follow the drawn body" or "off" (diagnostics).</summary>
        public static string EffectsStatus => EffectAnchors.Status;

        /// <summary>Diagnostics (bridge, --allow-invoke): Hub.Arouse(amount).</summary>
        public static string Arouse(float amount) => Arousal.Arouse(amount) ?? "ok";

        internal readonly WornList List = new WornList();
        internal HubPanel Panel;
        internal bool InteractHeld;         // F this frame (Patches.ResolvePostfix)
        internal bool HandcuffsSelected;    // the game's handcuffs are selected: F is theirs
        internal bool InInteractAreaCached; // she stands in an interaction area (F is the area's), this frame
        internal static bool MenuOpenNow, InInteractAreaNow; // Hub.MenuOpen / Hub.InInteractArea
        private readonly GameUi _ui = new GameUi();
        private readonly PlusMinusKeys _plusMinus = new PlusMinusKeys();
        private HudList _hud;
        private IntPtr _gameData;
        private bool _bindingsChecked;
        private static int _failures;

        internal static void Fail(string where, Exception e)
        {
            if (_failures++ < 20) Plugin.Logger.LogWarning(where + " failed: " + e);
        }

        private void Awake()
        {
            Instance = this;
            Panel = new HubPanel(this);
            _hud = new HudList();
        }

        private void Update()
        {
            try { Tick(); }
            catch (Exception e) { Fail("Update", e); }
        }

        [HideFromIl2Cpp]
        private void Tick()
        {
            bool panel = _ui.PanelOpen();
            TrackSaveIdentity();
            bool inGame = PlayerController.Instance != null && GameState.GameStateData != null;
            if (!inGame)
            {
                MenuOpenNow = InInteractAreaNow = false;
                _hud.Hide();
                return;
            }
            if (!_bindingsChecked) CheckBindings();
            try { Placements.Tick(); }
            catch (Exception e) { Fail("placed objects", e); }
            Panel.Tick(panel || GameUi.RingOpen());

            // What is worn now, in registration order (the list keeps the order things were put on).
            var worn = new List<string>();
            foreach (var r in Hub.All) if (r.Worn) worn.Add(r.Id);
            if (GameCuffs.Real()) worn.Add(HandcuffsId);
            if (List.Update(worn)) Plugin.Logger.LogInfo("[SFM-ACCEPT] list: " + Describe());
            try { EffectAnchors.Tick(worn.Count > (worn.Contains(HandcuffsId) ? 1 : 0) && (Plugin.DebugDisable.Value & 2) == 0); }
            catch (Exception e) { Fail("effects", e); }

            bool menus = panel || GameUi.RingOpen();
            WatchToggleKey(menus);
            Locking.Tick();
            if (Pressed(Plugin.LockKey.Value, ref _lockDown) && !menus)
            {
                var sel = Find(List.Selected);
                if (sel != null) Locking.Toggle(sel);
                else if (List.Selected != null) Hub.Message("The game's handcuffs have their own lock.");
            }
            if (!menus && SelectPressed() && List.Items.Count > 1)
            {
                List.Next();
                Plugin.Logger.LogInfo("[SFM-ACCEPT] select: " + Describe());
            }

            int step = menus ? 0 : _plusMinus.Poll();
            int held = menus ? 0 : _plusMinus.Direction;
            InInteractAreaCached = _ui.InInteractArea();
            MenuOpenNow = menus;
            InInteractAreaNow = InInteractAreaCached;
            bool struggle = InteractHeld && !menus && !InInteractAreaCached;
            HandcuffsSelected = List.Selected == HandcuffsId;
            foreach (var r in Hub.All)
            {
                r.Selected = r.Id == List.Selected;
                r.HeldStep = r.Selected ? held : 0;
                bool missionLock = Missions.StruggleLocked(r), keyLock = Locking.IsLocked(r);
                bool may = !missionLock && !keyLock; // a mission or the player's lock forbids struggling out
                if (r.Selected && step != 0) r.PendingStep = step;
                if (!r.Selected) r.PendingStep = 0;
                if (r.OnTap == null)
                {
                    r.StruggleHeld = r.Selected && struggle && may;
                    if (r.Selected && struggle && !may) SayLocked(r, missionLock);
                    continue;
                }
                // A tap of F is the restraint's own (OnTap); only holding it longer is the struggle.
                if (!r.Selected || menus || InInteractAreaCached)
                {
                    r.Tap.Cancel();
                    r.StruggleHeld = false;
                    continue;
                }
                bool tapped = r.Tap.Update(InteractHeld, Time.deltaTime);
                r.StruggleHeld = r.Tap.Holding && may;
                if (r.Tap.Holding && !may) SayLocked(r, missionLock);
                if (!tapped) continue;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] tap: " + r.Id);
                try { r.OnTap(); }
                catch (Exception e) { Fail(r.Id + ".OnTap", e); }
            }
            try { Missions.Tick(menus); }
            catch (Exception e) { Fail("missions", e); }
            try { Arousal.Tick(); }
            catch (Exception e) { Fail("arousal", e); }
            Status = Describe();
            _hud.Show(this);
        }

        [HideFromIl2Cpp]
        private static void SayLocked(Wearable r, bool byMission)
        {
            if (byMission) Missions.SayLocked(r); else Locking.SayLocked(r);
        }

        [HideFromIl2Cpp]
        internal string Describe()
        {
            var s = "selected " + (List.Selected == null ? "none" : NameOf(List.Selected)) + "; list";
            foreach (string id in List.Items) s += " " + NameOf(id) + ";";
            return s;
        }

        [HideFromIl2Cpp]
        internal static string NameOf(string id)
        {
            if (id == HandcuffsId) return "Handcuffs";
            foreach (var r in Hub.All) if (r.Id == id) return r.Name;
            return id;
        }

        [HideFromIl2Cpp]
        internal static Wearable Find(string id)
        {
            foreach (var r in Hub.All) if (r.Id == id) return r;
            return null;
        }

        /// <summary>The worn restraints' labels and parts, with the game's handcuffs (they hold her arms).</summary>
        [HideFromIl2Cpp]
        internal static List<(string, BodyParts)> WornParts()
        {
            var worn = new List<(string, BodyParts)>();
            foreach (var r in Hub.All) if (r.Worn) worn.Add((r.Name, r.Holds));
            if (GameState.GameStateData != null && GameCuffs.Real())
                worn.Add(("handcuffs", BodyParts.Arms));
            return worn;
        }

        /// <summary>A wearable chosen in the panel: select it if it is worn; else put it on unless something worn holds the same
        /// part (with blocking on). Returns true when it went on (the panel closes).</summary>
        [HideFromIl2Cpp]
        internal bool Choose(Wearable r)
        {
            try
            {
                if (r.Worn)
                {
                    List.Select(r.Id);
                    Hub.Message(Missions.StruggleLocked(r) ? r.Name + " is locked - you can't struggle out."
                                : Locking.IsLocked(r) ? r.Name + " is locked - only the Handcuff Key opens it (" + KeySpec.Short(Plugin.LockKey.Value) + ")."
                                : r.Name + " is on - hold F to struggle free.");
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] select: " + Describe());
                    return false;
                }
                // Blocking off (toggle key): wearables may overlap - whichever poses a body part last wins it.
                var busy = Plugin.BlockEachOther.Value ? Rules.Conflict(r.Holds, WornParts()) : null;
                if (busy != null)
                {
                    string other = busy.Value.Label;
                    Hub.Message("Can't use the " + r.Name + ": the " + other + (other.EndsWith("s") ? " hold " : " holds ") + Rules.Describe(busy.Value.Shared) + ".");
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] refused: " + r.Id + " conflicts with " + other + " (" + busy.Value.Shared + ")");
                    return false;
                }
                string why = r.PutOn();
                if (why != null)
                {
                    Hub.Message("Can't use the " + r.Name + ": " + why);
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] refused: " + r.Id + ": " + why);
                    return false;
                }
                Plugin.Logger.LogInfo("[SFM-ACCEPT] put on: " + r.Id);
                return true;
            }
            catch (Exception e) { Fail("choosing " + r.Id, e); return false; }
        }

        /// <summary>A placeable chosen in the panel: place one. Returns true when it was placed (the panel closes).</summary>
        [HideFromIl2Cpp]
        internal bool Place(Placeable p)
        {
            try
            {
                string why = Placements.Place(p);
                if (why != null)
                {
                    Hub.Message("Can't place the " + p.Name + " here: " + why);
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] refused: place " + p.Id + ": " + why);
                    return false;
                }
                return true; // Placements logged it
            }
            catch (Exception e) { Fail("placing " + p.Id, e); return false; }
        }

        /// <summary>The panel's "Pick up" for a placeable: the nearest one on this map. Returns true when one was picked up.</summary>
        [HideFromIl2Cpp]
        internal bool PickUp(Placeable p)
        {
            try
            {
                string why = Placements.PickUp(p);
                if (why == null) return true;
                Hub.Message("Can't pick up the " + p.Name + ": " + why);
                Plugin.Logger.LogInfo("[SFM-ACCEPT] refused: pick up " + p.Id + ": " + why);
                return false;
            }
            catch (Exception e) { Fail("picking up " + p.Id, e); return false; }
        }

        /// <summary>Diagnostics: select the next worn restraint, as the select key does.</summary>
        public static string SelectNext()
        {
            var c = Instance;
            if (c == null) return "no hub";
            c.List.Next();
            return c.Describe();
        }

        // --- the hub's keys: select the next restraint, let restraints overlap -----------------------------------------------

        private bool _selectDown, _lockDown, _escaped, _escapeHinted;
        private readonly TapOrHold _toggle = new TapOrHold();

        [HideFromIl2Cpp]
        private static bool Pressed(string keyName, ref bool wasDown)
        {
            var kb = Keyboard.current;
            if (kb == null) return false;
            bool down = KeyBindings.Held(keyName);
            bool pressed = down && !wasDown;
            wasDown = down;
            return pressed;
        }

        [HideFromIl2Cpp]
        private bool SelectPressed() => Pressed(Plugin.SelectKey.Value, ref _selectDown);

        /// <summary>The toggle key: a tap flips whether restraints that hold the same body parts block each other, and whether
        /// they refuse her animations (hand actions, pose skills, peeing; saved in the config). Held for Keys.EscapeHoldSeconds
        /// it takes off every restraint - the way out of anything a mission locked.</summary>
        [HideFromIl2Cpp]
        private void WatchToggleKey(bool menus)
        {
            var kb = Keyboard.current;
            bool down = !menus && kb != null && KeyBindings.Held(Plugin.ToggleConflictsKey.Value);
            if (menus) { _toggle.Cancel(); _escaped = _escapeHinted = false; return; }
            bool tapped = _toggle.Update(down, Time.unscaledDeltaTime);
            if (!down) _escaped = _escapeHinted = false;
            if (tapped)
            {
                bool on = !Plugin.BlockEachOther.Value;
                Plugin.BlockEachOther.Value = on;
                Hub.Message(on ? "Restraints block each other and her actions again."
                               : "Restraints no longer block each other (they may overlap) or her actions.");
                Plugin.Logger.LogInfo("[SFM-ACCEPT] conflicts: " + (on ? "on" : "off"));
                return;
            }
            if (!_toggle.Holding || _escaped) return;
            if (!_escapeHinted && List.Items.Count > 0)
            {
                _escapeHinted = true;
                Hub.Message("Keep holding " + KeySpec.Short(Plugin.ToggleConflictsKey.Value) + " to take off all restraints.");
            }
            if (_toggle.HeldFor < Plugin.EscapeSeconds.Value) return;
            _escaped = true;
            Missions.EscapeAll();
        }

        /// <summary>Warn once for each of the hub's keys that is one of the game's own bindings (the game binds keys by action).</summary>
        [HideFromIl2Cpp]
        private void CheckBindings()
        {
            if (InputManager.Instance == null) return;
            _bindingsChecked = true;
            KeyBindings.LogSettings("start");
            foreach (var entry in Plugin.KeySettings()) CheckBinding(entry);
        }

        [HideFromIl2Cpp]
        private static void CheckBinding(BepInEx.Configuration.ConfigEntry<string> entry)
        {
            try
            {
                string name = entry.Definition.Section + "." + entry.Definition.Key;
                foreach (var key in KeyBindings.Resolve(entry.Value))
                {
                    var clashes = GameUses(key);
                    if (clashes.Count == 0) Plugin.Logger.LogInfo("[SFM-ACCEPT] keys: " + name + " " + key.keyCode + " is not bound by the game");
                    else Plugin.Logger.LogWarning(name + " " + key.keyCode + " is also the game's " + string.Join(", ", clashes) + " - pick another key.");
                }
            }
            catch (Exception e) { Fail("checking the game's key bindings", e); }
        }

        /// <summary>The game's actions bound to a key.</summary>
        [HideFromIl2Cpp]
        private static List<string> GameUses(UnityEngine.InputSystem.Controls.KeyControl key)
        {
            string want = "/" + key.name;
            var clashes = new List<string>();
            foreach (InputManager.InputType type in Enum.GetValues(typeof(InputManager.InputType)))
            {
                UnityEngine.InputSystem.InputAction action;
                try { action = InputManager.GetInputAction(type); }
                catch (Exception) { continue; } // types without an action ("None") throw KeyNotFoundException [observed 2026-10-24]
                if (action == null) continue;
                var bindings = action.bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    string path = bindings[i].effectivePath;
                    if (path != null && path.StartsWith("<Keyboard>", StringComparison.OrdinalIgnoreCase) && path.EndsWith(want, StringComparison.OrdinalIgnoreCase))
                        clashes.Add(type.ToString());
                }
            }
            return clashes;
        }

        /// <summary>Diagnostics: which game actions use each of the given keys ("J K L" -> "J: free; K: Costume; ...").</summary>
        public static string KeysInUse(string keyNames)
        {
            var parts = new List<string>();
            foreach (string k in keyNames.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var keys = KeyBindings.Resolve(k);
                if (keys.Count == 0) { parts.Add(k + ": not a key"); continue; }
                foreach (var key in keys)
                {
                    var uses = GameUses(key);
                    parts.Add(k + " (" + key.keyCode + "): " + (uses.Count == 0 ? "free" : string.Join(",", uses)));
                }
            }
            return string.Join("; ", parts);
        }

        /// <summary>Diagnostics: what each key setting means on the current layout.</summary>
        public static string KeySettings()
        {
            var parts = new List<string>();
            foreach (var e in Plugin.KeySettings()) parts.Add(e.Definition.Key + ": " + KeyBindings.Describe(e.Value));
            return string.Join(" | ", parts);
        }

        // --- save identity -------------------------------------------------------------------------------------------------

        /// <summary>A new game replaces the game data without a load: tell the items (<see cref="HubItem.OnNewGame"/>).</summary>
        [HideFromIl2Cpp]
        private void TrackSaveIdentity()
        {
            var data = GameState.GameStateData;
            IntPtr ptr = data == null ? IntPtr.Zero : data.Pointer;
            if (ptr == _gameData) return;
            _gameData = ptr;
            Missions.OnNewGame();
            Locking.OnNewGame();
            Placements.OnNewGame();
            Arousal.OnNewGame();
            FMF.Links.LinkSystem.OnNewGame();
            foreach (var item in Items())
            {
                if (item.OnNewGame == null) continue;
                try { item.OnNewGame(); }
                catch (Exception e) { Fail(item.Id + ".OnNewGame", e); }
            }
            Plugin.Logger.LogInfo("[SFM-ACCEPT] new game: game data replaced without a load");
        }

        internal void OnSaveLoaded()
        {
            _gameData = GameState.GameStateData == null ? IntPtr.Zero : GameState.GameStateData.Pointer;
        }

        /// <summary>Every registered item: wearables (with placeables' in-use ones), then placeables.</summary>
        [HideFromIl2Cpp]
        internal static IEnumerable<HubItem> Items()
        {
            foreach (var w in Hub.All) yield return w;
            foreach (var p in Hub.Places) yield return p;
        }

        private void OnDestroy()
        {
            _hud?.Destroy();
            Panel?.Close();
            EffectAnchors.Release();
            if (Instance == this) Instance = null;
        }
    }
}
