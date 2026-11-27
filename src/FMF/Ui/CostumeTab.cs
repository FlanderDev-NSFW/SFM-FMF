using System;
using BepInEx.Configuration;
using ExposureUnnoticed2.ObjectUI.InventoryPanel;
using HarmonyLib;

namespace FMF.Ui
{
    /// <summary>
    /// The game's Inventory -&gt; Costume tab opens FMF's Wardrobe instead (UI decision 2026-11-27: "costumes only in FMF"). A postfix
    /// on <c>InventoryPanelView.OnClickCategory</c> sees the view switch to the costume category (a click, Q / E): it hides the game's
    /// page, and the next frame the Inventory closes and FMF's screen opens on the Wardrobe (deferred, so the game finishes its own
    /// click first). (A prefix on <c>InventoryPanelCosplayView.Show</c> was never called by the tab - observed 2026-11-27.) Config <c>UI.CostumeTabOpensFmf</c> (on)
    /// brings the game's page back.
    /// </summary>
    internal static class CostumeTab
    {
        private static ConfigEntry<bool> _enabled;
        private static bool _pending;

        public static void Apply(Harmony h, ConfigFile config)
        {
            _enabled = config.Bind("UI", "CostumeTabOpensFmf", true,
                "The Costume tab of the game's Inventory opens FMF's Wardrobe (off: the game's own costume page).");
            try
            {
                h.Patch(AccessTools.Method(typeof(InventoryPanelView), nameof(InventoryPanelView.OnClickCategory)),
                    postfix: new HarmonyMethod(typeof(CostumeTab), nameof(CategoryPostfix)));
            }
            catch (Exception e) { Plugin.Logger.LogWarning("costume tab: not patched, the game's page stays (" + e.Message + ")"); }
        }

        private static void CategoryPostfix(InventoryPanelView __instance)
        {
            try
            {
                if (_enabled == null || !_enabled.Value || __instance == null || __instance.currentCategory != ItemCategory.Cosplay) return;
                _pending = true;
                __instance.cosplayView?.Hide(); // the game's costume page stays hidden until the Inventory closes
            }
            catch { }
        }

        private static int _openAt = -1;

        /// <summary>Every frame: after the Costume tab was chosen, close the Inventory (its own <c>Close</c>, as Escape does), and a
        /// few frames later, once it is gone and the TAB menu has the focus again, open FMF on the Wardrobe.</summary>
        public static void Tick()
        {
            if (_pending)
            {
                _pending = false;
                var inventory = InventoryPanelView.Instance;
                if (inventory != null) inventory.Close(); // the panel's own close, as Escape
                _openAt = UnityEngine.Time.frameCount + 3;
                return;
            }
            if (_openAt < 0 || UnityEngine.Time.frameCount < _openAt) return;
            _openAt = -1;
            if (InventoryPanelView.Instance != null) { _openAt = UnityEngine.Time.frameCount + 1; return; } // still closing
            FmfScreen.Open(0);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] costume tab: opened FMF's Wardrobe instead (" + FmfScreen.Status + ")");
        }
    }
}
