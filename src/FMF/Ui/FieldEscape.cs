using System;
using ExposureUnnoticed2.ObjectUI.ChooseDildoPanelView;
using HarmonyLib;

namespace FMF.Ui
{
    /// <summary>
    /// Escape inside one of FMF's text fields (search, outfit name, a free-text setting) only leaves the field - the game closed the
    /// whole screen before. FMF's screen is the game's dildo choice panel, whose <c>LateUpdate</c> looks at Escape and closes it
    /// (a prefix on <c>BasePanelView.CommonCheckClose</c> was never called - inlined); while a field has the focus (or had it a
    /// frame ago: the field may have handled Escape first) that <c>LateUpdate</c> is skipped for FMF's screen. The field itself
    /// handles Escape: it ends the edit and puts back the text from before it.
    /// </summary>
    internal static class FieldEscape
    {
        public static int Kept { get; private set; } // frames the screen's LateUpdate was skipped (diagnostics)

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(ChooseDildoPanelView), "LateUpdate"),
                    prefix: new HarmonyMethod(typeof(FieldEscape), nameof(Before)));
            }
            catch (Exception e) { Plugin.Logger.LogWarning("escape in text fields: not patched (" + e.Message + ")"); }
        }

        private static bool Before(ChooseDildoPanelView __instance)
        {
            try
            {
                if (!FmfScreen.IsView(__instance) || !UiKit.FieldFocusedJustNow) return true;
                Kept++;
                return false;
            }
            catch { return true; }
        }
    }
}
