using System;
using System.Linq;
using ExposureUnnoticed2.ObjectUI.FastTravelPanel;
using ExposureUnnoticed2.Scripts.InGame;
using HarmonyLib;
using RestraintHub;
using UnityEngine;

namespace FMF.Links
{
    /// <summary>
    /// While a link holds her at a place, doors (<c>StageTransController.TransStageIfInCondition</c>, walking into a door's
    /// trigger) and fast travel (<c>FastTravelPanelView.OnClickFastTravel</c>, the panel's travel button; picking a destination
    /// in the list is only a selection) are refused with a message (decided 2026-12-19). Other
    /// map changes (missions, loads) go ahead; <see cref="LinkSystem"/> then unhooks the world links ("moved").
    /// </summary>
    internal static class TravelGuard
    {
        private static float _saidAt = -10f;
        public static int Refused;

        public static void Apply(Harmony h)
        {
            try
            {
                h.Patch(AccessTools.Method(typeof(StageTransController), nameof(StageTransController.TransStageIfInCondition)),
                    prefix: new HarmonyMethod(typeof(TravelGuard), nameof(DoorPrefix)));
                h.Patch(AccessTools.Method(typeof(FastTravelPanelView), nameof(FastTravelPanelView.OnClickFastTravel)),
                    prefix: new HarmonyMethod(typeof(TravelGuard), nameof(FastTravelPrefix)));
            }
            catch (Exception e) { Plugin.Logger.LogWarning("links: doors / fast travel not guarded (" + e.Message + ")"); }
        }

        /// <summary>Diagnostics: FMF's prefixes on both methods (installed or not).</summary>
        public static string Patched
        {
            get
            {
                string One(System.Reflection.MethodBase m)
                {
                    var info = Harmony.GetPatchInfo(m);
                    return m.DeclaringType.Name + "." + m.Name + ": " + (info == null ? "none" : string.Join(", ", info.Prefixes.Select(p => p.owner + "/" + p.PatchMethod.Name)));
                }
                return One(AccessTools.Method(typeof(StageTransController), nameof(StageTransController.TransStageIfInCondition))) + "; " +
                       One(AccessTools.Method(typeof(FastTravelPanelView), nameof(FastTravelPanelView.OnClickFastTravel)));
            }
        }

        private static bool DoorPrefix() => Allow("door");

        /// <summary>Refused: the panel closes, or it would hide the message (Move did nothing to see [observed 2026-12-19]).</summary>
        private static bool FastTravelPrefix(FastTravelPanelView __instance)
        {
            if (Allow("fast travel")) return true;
            try { __instance.OnClickClose(); } catch (Exception e) { Plugin.Fail("closing the fast travel panel", e); }
            return false;
        }

        private static bool Allow(string what)
        {
            try
            {
                if (!LinkSystem.HoldsAtPlace) return true;
                Refused++;
                if (Time.unscaledTime - _saidAt > 3f)
                {
                    _saidAt = Time.unscaledTime;
                    Hub.Message("She is chained here - unhook the link first (FMF, Links).");
                    Plugin.Logger.LogInfo("[SFM-ACCEPT] links: " + what + " refused (she is held at a place)");
                }
                return false;
            }
            catch (Exception e) { Plugin.Fail("travel guard", e); return true; }
        }
    }
}
