using System;
using ExposureUnnoticed2.Scripts.InGame;
using MonoMod.RuntimeDetour;

namespace RestraintHub
{
    /// <summary>
    /// Worn items that hold her arms count as the game's handcuffs: a postfix on <c>GameStateFacade.IsAttachSomeHandcuffs</c>
    /// answers true while one is worn, so the game refuses everything it refuses in handcuffs (its <c>PlayerFacade.CanUseHand</c>
    /// asks it: masturbating, poses, the coat, picking up dropped clothes ...) and mods that ask the game see handcuffs. Items that
    /// also hold her in place (<see cref="BodyParts.Spot"/>: the hogtie, the wall restraint) count as handcuffs on an object in front
    /// for mods: <c>GameStateData.PlayerIsAttachMapHandcuffs</c> is a field of the game, so only managed readers of its interop
    /// property see the answer (Custom Missions v2, about once a frame); the game's own code reads the field and never sees it
    /// (<see cref="HookMapHandcuffs"/>). The game's own handcuff logic is not touched: its controller, struggle, arm pose and save read
    /// the real fields [observed 2026-11-14: with the answers faked, no model, no arm pose, no struggle, and a save written meanwhile
    /// loaded with both false]. Off while blocking is switched off (<c>V</c>) or with <c>General.ActAsHandcuffs</c> false. The hub
    /// itself reads the real state (<see cref="Real"/>).
    /// </summary>
    public static class GameCuffs
    {
        private static int _bypass;
        private static int _mapAsked, _mapAnswered;
        private static Hook _mapHook;   // kept: the detour lives as long as this object

        /// <summary>Bridge diagnostics (<c>game get RestraintHub.GameCuffs::Status</c>): how often a reader other than the hub asked
        /// <c>PlayerIsAttachMapHandcuffs</c> through the interop property, how often the hub answered true, and the real state.</summary>
        public static string Status
        {
            get
            {
                bool some = Real();
                var d = GameState.GameStateData;
                bool field;
                _bypass++;
                try { field = d != null && d.PlayerIsAttachMapHandcuffs; }
                finally { _bypass--; }
                return "map handcuffs asked " + _mapAsked + " times, answered true " + _mapAnswered + "; real: some " + some + ", map field " +
                       field + "; hook " + (_mapHook == null ? "not installed" : _mapHook.IsApplied ? "applied" : "not applied");
            }
        }

        /// <summary>The game's real handcuffs (either kind), without the hub's answer.</summary>
        internal static bool Real()
        {
            _bypass++;
            try { return GameStateFacade.IsAttachSomeHandcuffs() || (GameState.GameStateData != null && GameState.GameStateData.PlayerIsAttachMapHandcuffs); }
            finally { _bypass--; }
        }

        /// <summary>
        /// The answer for <c>PlayerIsAttachMapHandcuffs</c>, as a MonoMod hook on the interop property's getter. Not Harmony: the
        /// property wraps a field (no game method to detour), so Harmony's IL2CPP backend refused it on every start ("Failed to init
        /// IL2CPP patch backend ... is a field accessor, it can't be patched") and fell back to detouring the managed getter - this
        /// hook is that same managed detour, without the warning. The game's own code reads the field and never comes here: without a
        /// restraint about 1.2 reads a frame came through the getter, and only Custom Missions v2 and FMF reference it (L3 2026-11-26,
        /// docs/knowledge/api-notes/poses-and-restraints.md).
        /// </summary>
        internal static void HookMapHandcuffs()
        {
            var getter = typeof(GameStateData).GetProperty(nameof(GameStateData.PlayerIsAttachMapHandcuffs))?.GetGetMethod();
            if (getter == null) throw new MissingMethodException(nameof(GameStateData), "get_" + nameof(GameStateData.PlayerIsAttachMapHandcuffs));
            _mapHook = new Hook(getter, new Func<Func<GameStateData, bool>, GameStateData, bool>(MapHandcuffsHook));
        }

        private static bool MapHandcuffsHook(Func<GameStateData, bool> orig, GameStateData self)
        {
            bool result = orig(self);
            try
            {
                if (_bypass == 0) _mapAsked++;
                if (!result && Holding(true)) { result = true; _mapAnswered++; }
            }
            catch (Exception e) { HubController.Fail("map handcuff answer", e); }
            return result;
        }

        private static int _crouchFrame = -10;

        /// <summary>A worn item asked for a crouch this frame (its <c>OnInput</c> set <c>JustCrouch</c>): the game refuses crouching in
        /// handcuffs, so the answer is "not handcuffed" for this frame and the next. Without it the Binders (which keep her crawling)
        /// left her standing in their crawl pose - "a tortured cube" [user reports, reproduced 2026-11-15 with 2.3.1].</summary>
        internal static void AllowCrouch() => _crouchFrame = UnityEngine.Time.frameCount;

        /// <summary>A worn item holds her arms (and, for <paramref name="inPlace"/>, her place too) and the hub acts as handcuffs.</summary>
        internal static bool Holding(bool inPlace)
        {
            if (_bypass > 0 || !Plugin.ActAsHandcuffs.Value || !Plugin.BlockEachOther.Value) return false;
            if (UnityEngine.Time.frameCount - _crouchFrame <= 1) return false;
            foreach (var w in Hub.All)
            {
                if ((w.Holds & BodyParts.Arms) == 0 || (inPlace && (w.Holds & BodyParts.Spot) == 0)) continue;
                if (w.Worn) return true;
            }
            return false;
        }

        // Harmony postfix (Patches.Apply). Called often (several times a frame): keep it cheap; never throw.
        internal static void SomeHandcuffsPostfix(ref bool __result)
        {
            try { if (!__result && Holding(false)) __result = true; }
            catch (Exception e) { HubController.Fail("handcuff answer", e); }
        }
    }
}
