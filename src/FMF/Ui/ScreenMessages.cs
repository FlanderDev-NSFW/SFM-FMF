using System;
using ExposureUnnoticed2.ObjectUI.InGame.MessagePanel;
using HarmonyLib;

namespace FMF.Ui
{
    /// <summary>
    /// The lines the game's message panel was asked to show (<c>MessagePanelView.AddMessage</c>: the hub's "Can't use the ...", "The
    /// Yoke is locked ..."), counted, so a tab can repeat the line its action caused in its own status text - FMF's screen covers
    /// the place where the game shows them.
    /// </summary>
    internal static class ScreenMessages
    {
        public static int Count { get; private set; }
        public static string Last { get; private set; } = "";

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(MessagePanelView), nameof(MessagePanelView.AddMessage)),
                    postfix: new HarmonyMethod(typeof(ScreenMessages), nameof(Added)));
            }
            catch (Exception e) { Plugin.Logger.LogWarning("screen messages: not patched (" + e.Message + ")"); }
        }

        private static void Added(string str)
        {
            try
            {
                Count++;
                Last = str ?? "";
            }
            catch { }
        }

        /// <summary>The newest line if one came after <paramref name="countBefore"/>, else null.</summary>
        public static string Since(int countBefore) => Count > countBefore ? Last : null;
    }
}
