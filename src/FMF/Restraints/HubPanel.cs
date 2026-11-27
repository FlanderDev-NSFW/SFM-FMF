using System;
using Keyboard = UnityEngine.InputSystem.Keyboard;

namespace RestraintHub
{
    /// <summary>
    /// The hub's panel key (<c>Keys.OpenPanel</c>, U). Until FMF it opened the hub's own list panel (wearables, placeables, locks);
    /// FMF's screen took over all of it (Restraints and Placed tabs, 2026-11-27), so the key now opens FMF's screen on the tab used
    /// last (UI decision 2026-11-27: "U opens FMF on the last used tab") and closes it again.
    /// </summary>
    internal sealed class HubPanel
    {
        private bool _keyDown;

        /// <summary>FMF's screen state, for the old diagnostics (<c>game get RestraintHub.HubController::PanelStatus</c>).</summary>
        internal string Status => FMF.Ui.FmfScreen.Describe();

        public HubPanel(HubController hub) { }

        internal bool IsOpen => FMF.Ui.FmfScreen.IsOpen;

        /// <summary>Once per frame in game. <paramref name="otherMenu"/>: a game panel (FMF's screen is one) or the ring is open.</summary>
        internal void Tick(bool otherMenu)
        {
            bool down = Keyboard.current != null && KeyBindings.Held(Plugin.OpenPanelKey.Value), pressed = down && !_keyDown;
            _keyDown = down;
            if (!pressed || FMF.Ui.SettingsTab.KeysTaken) return; // the Settings tab is waiting for a key: it gets this one
            try
            {
                if (FMF.Ui.FmfScreen.IsOpen) FMF.Ui.FmfScreen.Close();
                else if (!otherMenu) FMF.Ui.FmfScreen.Open(); // also in an interaction area: she may stand at a placed object to pick it up
            }
            catch (Exception e) { HubController.Fail("the panel key", e); }
        }

        internal void Close()
        {
            try { if (IsOpen) FMF.Ui.FmfScreen.Close(); }
            catch (Exception e) { HubController.Fail("closing FMF's screen", e); }
        }
    }
}
