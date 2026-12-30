using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using FMF.Clothing;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace FMF
{
    /// <summary>
    /// FMF - Flanders Manaka Framework. Plan: docs/plans/FMF.md in sfm-modkit. This is spike 1: clothing as runtime records of
    /// the game's costume series that the game manages like its own, never saved in the game's tables.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(RestraintHub.Plugin.PluginGuid)] // its API and config (spike 3); the restraint logic runs here
    [BepInDependency("SFM_custom_mission_v2", BepInDependency.DependencyFlags.SoftDependency)] // optional: missions use the restraints
    public sealed class Plugin : BasePlugin
    {
        public const string PluginGuid = "FlanderDev.SFM.FMF";
        public const string PluginName = "FMF";
        public const string PluginVersion = "1.1.0";

        internal static ManualLogSource Logger;

        /// <summary>Test switch (dev bridge only, never saved): leave FMF records in the game's tables when it saves - the negative
        /// control proving that a leak would be seen.</summary>
        public static bool DebugNoStrip;

        public override void Load()
        {
            Logger = Log;
            Wardrobe.EverythingAvailable = Config.Bind("Items", "EverythingAvailable", false,
                "Every FMF item is owned from the start (priced items are otherwise bought in the PC Online Shop).").Value;
            Spike.SpikeItems.Register();
            Clothing.PackWatcher.Init(Config);
            try { Clothing.PackLoader.Register(); }
            catch (Exception e) { Logger.LogError("packs failed: " + e); }
            var harmony = new Harmony(PluginGuid);
            CostumeRecords.Apply(harmony);
            Wardrobe.Apply(harmony);
            Ui.ScreenMessages.Apply(harmony);
            Ui.FieldEscape.Apply(harmony);
            Links.TravelGuard.Apply(harmony);
            Links.LinkSystem.Connect();
            Links.Anchors.Register();
            Links.NippleRings.Register();
            ClassInjector.RegisterTypeInIl2Cpp<Spike.FollowChest>();
            ClassInjector.RegisterTypeInIl2Cpp<FmfBehaviour>();
            AddComponent<FmfBehaviour>();
            RestraintHub.HubHost.Start(this);
            Pose.PoseSystem.Init(Config); // FMF Pose: Hub.Body and Hub.Pose (RestraintHub 2.8)
            ApiGarments.Connect();
            Clothing.ClothingMissions.Init(); // after the hub connected to Custom Missions v2
            string loader = ClLegacy.RemoveLoaderText();
            if (loader != null) Logger.LogWarning(loader);
            Logger.LogInfo("[SFM-ACCEPT] load: " + PluginName + " " + PluginVersion + " ready (" + CostumeRecords.Items.Count + " clothing items)");
        }

        private static readonly HashSet<string> _failed = new HashSet<string>();

        /// <summary>Logs a failure once per place (hooks and Update must never throw).</summary>
        internal static void Fail(string what, Exception e)
        {
            if (_failed.Add(what)) Logger.LogError(what + " failed: " + e);
        }

        /// <summary>Diagnostics for the dev bridge: game get 'FMF.Plugin::Status'.</summary>
        public static string Status => "records: " + CostumeRecords.Status + " | entries added by FMF: " + CostumeRecords.EntriesAdded + " | wardrobe: " + Wardrobe.Status() + " | last save stripped " + CostumeRecords.Stripped
                                     + " | body objects: " + BodyObjects.Status + " | packs: " + ClLegacy.Packs + " | migration: " + ClLegacy.LastMigration
                                     + " | drawing: " + GlbDrawing.Status + " | packs: " + Clothing.PackLoader.Status + " | garments: " + ApiGarments.Status + " | menu entry: " + Ui.MenuEntry.Status + " | screen: " + Ui.FmfScreen.Describe();

        /// <summary>Diagnostics: each drawn item that is shown - its skinned bounds' centre minus its Neck bone, in her space
        /// (rotated with her root), and the Neck's world position. Constant offsets while she walks = the drawing follows her.</summary>
        public static string Drawn => GlbDrawing.Follow();

        /// <summary>Diagnostics: the registry's counts (<c>game get 'FMF.Plugin::ItemCounts'</c>).</summary>
        public static string ItemCounts => Items.Describe();

        private static float _noticeAt = -1f;

        /// <summary>The migration's line for the player, once she is in the stage after a load (the message line exists then).</summary>
        internal static void ShowNotice()
        {
            if (ClLegacy.Notice == null) { _noticeAt = -1f; return; }
            if (ExposureUnnoticed2.Object3D.Player.Scripts.PlayerController.Instance == null) return;
            if (_noticeAt < 0f) { _noticeAt = UnityEngine.Time.unscaledTime + 3f; return; }
            if (UnityEngine.Time.unscaledTime < _noticeAt) return;
            SfmKit.Game.GameUi.Message(ClLegacy.Notice);
            Logger.LogInfo("[SFM-ACCEPT] migration notice: " + ClLegacy.Notice);
            ClLegacy.Notice = null;
        }

        /// <summary>Diagnostics: FMF Pose's body model and running pose requests (<c>game get 'FMF.Plugin::PoseStatus'</c>).</summary>
        public static string PoseStatus => Pose.PoseSystem.Describe();

        /// <summary>Diagnostics: check the running pose requests whose id contains <paramref name="id"/> against her skin now
        /// (<c>game call FMF.Plugin PoseCheck Yoke</c>); also logged as an <c>[SFM-ACCEPT] pose:</c> line.</summary>
        public static string PoseCheck(string id) => Pose.PoseSystem.CheckNow(id);

        /// <summary>Diagnostics: the items of a slot or kind, e.g. <c>game call FMF.Plugin ItemList Top</c>.</summary>
        public static string ItemList(string what) => Items.List(what);
    }

    public sealed class FmfBehaviour : MonoBehaviour
    {
        public FmfBehaviour(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            try
            {
                if (CostumeRecords.TryAdd())
                {
                    BodyObjects.Tick();
                    Items.Tick();
                }
            }
            catch (Exception e) { Plugin.Fail("update", e); }
            try
            {
                Ui.MenuEntry.Tick();
                Clothing.PackWatcher.Tick();
                Plugin.ShowNotice();
                Ui.FmfScreen.Tick();
                Ui.PlacingMode.Tick();
                Ui.LinkMode.Tick();
                Clothing.ClothingMissions.Tick(); // after the screen: it undoes its previews in the frame it notices it closed
            }
            catch (Exception e) { Plugin.Fail("menu entry", e); }
            try { Pose.PoseSystem.Tick(); }
            catch (Exception e) { Plugin.Fail("pose", e); }
        }

        private void LateUpdate()
        {
            try { Pose.PoseSystem.LateTick(); } // before the links: chains hang from where the pose put her
            catch (Exception e) { Plugin.Fail("pose (solve)", e); }
            try { Links.LinkSystem.LateTick(); }
            catch (Exception e) { Plugin.Fail("links", e); }
        }
    }
}
