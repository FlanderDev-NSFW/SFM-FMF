using System;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;

namespace RestraintHub
{
    /// <summary>
    /// Starts RestraintHub's logic inside FMF (FMF spike 3): the API and config are the RestraintHub plugin (same GUID, 2.x), the
    /// code that was its <c>Plugin.Load</c> after the config runs here, and the API's calls into it go through <see cref="Backend"/>.
    /// </summary>
    internal static class HubHost
    {
        public static void Start(BasePlugin host)
        {
            Backend.IsLockedFn = Locking.IsLocked;
            Backend.FailFn = HubController.Fail;
            Backend.MenuOpenFn = () => HubController.MenuOpenNow;
            Backend.InInteractAreaFn = () => HubController.InInteractAreaNow;
            Backend.ArousalValueFn = () => Arousal.Value;
            Backend.ArousalBlockedFn = () => Arousal.Blocked(out _);
            Backend.ArouseFn = Arousal.Arouse;
            Patches.Apply(new HarmonyLib.Harmony(Plugin.PluginGuid));
            ClassInjector.RegisterTypeInIl2Cpp<HubController>();
            host.AddComponent<HubController>();
            try { Missions.Init(); }
            catch (Exception e) { Plugin.Logger.LogWarning("connecting to Custom Missions v2 failed: " + e); }
            PhoneHook.Register(); // the "RestraintHub" app on Custom Missions v2's phone (only when it is installed)
            Plugin.Logger.LogInfo("[SFM-ACCEPT] load: the restraint logic runs in FMF (" + Hub.Wearables.Count + " wearables, " + Hub.Placeables.Count + " placeables registered so far)");
        }
    }
}
