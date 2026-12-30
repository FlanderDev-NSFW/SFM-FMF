using System;
using System.Collections.Generic;

namespace RestraintHub
{
    /// <summary>
    /// What the API needs from the restraint logic, which runs in FMF (it sets these in its <c>Load</c>). Until then: nothing is
    /// locked, no menu is open, failures are logged, arousal is refused.
    /// </summary>
    internal static class Backend
    {
        internal static Func<Wearable, bool> IsLockedFn;
        internal static Action<string, Exception> FailFn;
        internal static Func<bool> MenuOpenFn, InInteractAreaFn;
        internal static Func<float> ArousalValueFn;
        internal static Func<bool> ArousalBlockedFn;
        internal static Func<float, string> ArouseFn;
        internal static Func<Garment, bool> GarmentShownFn;
        internal static Func<IReadOnlyList<LinkInfo>> LinksFn;
        internal static Func<string, string, LinkKind, float, string, string> LinkFn;
        internal static Func<string, string, string, bool> UnlinkFn;
        internal static Func<string, string, int> UnlinkAllFn;
        internal static Func<string, string, float, bool> SetLinkLengthFn;
        /// <summary>(2.8) FMF Pose: the body model and pose requests (Pose.cs).</summary>
        internal static IPoseBackend Pose;
        /// <summary>FMF has added its costume records: garments registered now would get none.</summary>
        internal static bool GarmentsClosed;

        internal static bool IsLocked(Wearable w) => IsLockedFn != null && IsLockedFn(w);

        internal static void Fail(string where, Exception e)
        {
            if (FailFn != null) FailFn(where, e);
            else Plugin.Logger.LogError(where + " failed: " + e);
        }

        internal static bool MenuOpen() => MenuOpenFn != null && MenuOpenFn();
        internal static bool InInteractArea() => InInteractAreaFn != null && InInteractAreaFn();
        internal static float ArousalValue() => ArousalValueFn == null ? float.NaN : ArousalValueFn();
        internal static bool ArousalBlocked() => ArousalBlockedFn == null || ArousalBlockedFn();
        internal static bool GarmentShown(Garment g) => GarmentShownFn != null && GarmentShownFn(g);
        internal static string Arouse(float amount) => ArouseFn == null ? "FMF is not running" : ArouseFn(amount);
    }
}
