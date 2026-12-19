using System;
using ExposureUnnoticed2.Master.Action;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.ObjectUI.InGame.RingMenu;
using ExposureUnnoticed2.ObjectUI.InGame.TempUnlockPanel;
using ExposureUnnoticed2.Scripts.Base;
using ExposureUnnoticed2.Scripts.InGame;
using HarmonyLib;
using RestraintHub.Logic;
using UnityEngine;

namespace RestraintHub
{
    /// <summary>Harmony hooks into the game, for all restraint mods. Every hook fails open: on an exception the game behaves
    /// as without the mods.</summary>
    internal static class Patches
    {
        public static void Apply(Harmony harmony)
        {
            var me = typeof(Patches);
            void Hook(System.Reflection.MethodBase target, string postfix) => harmony.Patch(target, postfix: new HarmonyMethod(me, postfix));
            Hook(AccessTools.Method(typeof(InputResolver), nameof(InputResolver.Resolve)), nameof(ResolvePostfix));
            // No hook on RingMenuParentView.OnInvokeCommandCommon: with it patched, saving crashed the game [observed 2026-10-11].
            Hook(AccessTools.Method(typeof(TempUnlockPanelView), nameof(TempUnlockPanelView.OnLateUpdate)), nameof(UnlockPanelPostfix));
            Hook(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Load)), nameof(LoadPostfix));
            Hook(AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save)), nameof(SavePostfix));
            // Worn items that hold her arms count as the game's handcuffs (GameCuffs).
            Hook(AccessTools.Method(typeof(GameStateFacade), nameof(GameStateFacade.IsAttachSomeHandcuffs)), nameof(SomeHandcuffsPostfix));
            // PlayerIsAttachMapHandcuffs is a field: a MonoMod hook on its interop getter, for mods that read it (GameCuffs).
            try { GameCuffs.HookMapHandcuffs(); }
            catch (Exception e) { Plugin.Logger.LogWarning("map handcuff answer not installed (mods reading PlayerIsAttachMapHandcuffs see the real field): " + e.Message); }
            // Which key types "+" / "-" on the player's layout (KeyBindings); optional - without it the key labels still count.
            try { Hook(AccessTools.Method(typeof(UnityEngine.InputSystem.Keyboard), nameof(UnityEngine.InputSystem.Keyboard.OnTextInput)), nameof(TextInputPostfix)); }
            catch (Exception e) { Plugin.Logger.LogWarning("typed-character hook not installed (keys are found by their labels only): " + e.Message); }
        }

        // --- input: F for the selected restraint; what the worn restraints take away ----------------------------------------

        private static float _refusedAt = -10f;

        private static void ResolvePostfix(InputData __result)
        {
            try
            {
                var c = HubController.Instance;
                if (c == null || __result == null) return;
                FMF.Ui.LinkMode.Hold(__result);
                c.InteractHeld = __result.Interact;
                Blocks blocks = Blocks.None;
                Wearable first = null;
                foreach (var r in Hub.All)
                {
                    if (!r.Worn) continue;
                    var b = Rules.Effective(r.Blocks?.Invoke() ?? Blocks.None, Plugin.BlockEachOther.Value);
                    if (first == null && (b & (Blocks.HandActions | Blocks.PoseSkills)) != 0) first = r;
                    blocks |= b;
                }
                // Only the selected item may be struggled with: while a mod restraint is selected, F does not start the game's
                // handcuff struggle (outside interaction areas only - there F is the area's).
                if (GameCuffs.Real() && !c.HandcuffsSelected && c.List.Selected != null && !c.InInteractAreaCached)
                    __result.Interact = false;
                if (blocks != Blocks.None && (Plugin.DebugDisable.Value & 1) == 0) Apply(__result, blocks, first);
                bool crouchBefore = __result.JustCrouch;
                foreach (var r in Hub.All)
                    if (r.OnInput != null && r.Worn) r.OnInput(__result);
                // The game refuses crouching in handcuffs; a worn item that asks for it (Binders keep her crawling) gets it.
                if (__result.JustCrouch && !crouchBefore) GameCuffs.AllowCrouch();
            }
            catch (Exception e) { HubController.Fail("input hook", e); }
        }

        private static void Apply(InputData i, Blocks b, Wearable handsBy)
        {
            var player = PlayerController.Instance;
            var action = player == null || player.Pca == null || player.Pca.PlayerState == null ? null : player.Pca.PlayerState.CurrentAction;
            bool inPose = action != null && MAction.IsPoseSkill(action.Type);
            if ((b & (Blocks.Running | Blocks.Moving)) != 0)
            {
                // Shift + move ends a pose skill (as in vanilla): it stays while one runs, unless she may not move at all.
                if (!inPose || (b & Blocks.Moving) != 0) i.Dash = false;
                i.JustAutoRun = i.JustAutoChase = false;
            }
            if ((b & Blocks.Moving) != 0)
            {
                i.Move = Vector3.zero;
                i.JustMove = i.Jump = i.MoveForwardOneHand = i.JustSlowSkill = false;
            }
            if ((b & Blocks.Crouching) != 0) i.JustCrouch = false;
            if ((b & Blocks.Pee) != 0) i.JustPee = false;
            bool refused = false;
            if ((b & Blocks.HandActions) != 0)
            {
                refused = i.JustOnaniNormal || i.JustRingDildo || i.JustRingHandcuff || i.JustRingEyeMask || i.JustEyeMask || i.JustDrinkWater
                          || i.JustDrop || i.JustDropHandcuffKey || i.JustDropVibeRemocon || i.JustBra || i.JustPants || i.JustOpenClothesA
                          || i.JustOpenClothesB || i.JustCloseClothesA || i.JustCloseClothesB;
                i.JustOnaniNormal = i.JustRingDildo = i.JustRingHandcuff = i.JustRingEyeMask = i.JustEyeMask = i.JustDrinkWater = false;
                i.JustDrop = i.JustDropHandcuffKey = i.JustDropVibeRemocon = i.JustBra = i.JustPants = false;
                i.JustOpenClothesA = i.JustOpenClothesB = i.JustCloseClothesA = i.JustCloseClothesB = false;
                i.MoveForwardOneHand = false;
            }
            if ((b & Blocks.PoseSkills) != 0)
            {
                refused |= i.JustPoseSkill != RingMenuParentView.RingItemType.None;
                i.JustPoseSkill = RingMenuParentView.RingItemType.None;
            }
            if (!refused || handsBy == null || Time.unscaledTime - _refusedAt < 1f) return;
            _refusedAt = Time.unscaledTime;
            Hub.Message("Can't do that with the " + handsBy.Name + " on.");
            Plugin.Logger.LogInfo("[SFM-ACCEPT] refused: an action blocked by " + handsBy.Id);
        }

        private static void SomeHandcuffsPostfix(ref bool __result) => GameCuffs.SomeHandcuffsPostfix(ref __result);

        private static void TextInputPostfix(char character)
        {
            try { KeyBindings.OnTextInput(character); }
            catch (Exception e) { HubController.Fail("text input hook", e); }
        }

        // --- the game's "Unlocking..." gauge shows the selected restraint's attempt ------------------------------------------

        private static void UnlockPanelPostfix(TempUnlockPanelView __instance)
        {
            try
            {
                if (__instance == null) return;
                float attempt = 0f;
                foreach (var r in Hub.All)
                    if (r.Selected && r.Attempt != null) attempt = Math.Max(attempt, r.Attempt());
                if (attempt <= 0f) return;
                if (__instance.contents != null && !__instance.contents.activeSelf) __instance.contents.SetActive(true);
                if (__instance.circleGauge != null) __instance.circleGauge.fillAmount = attempt;
            }
            catch (Exception e) { HubController.Fail("unlock gauge hook", e); }
        }

        // --- save / load: the missions' locks, the placed objects, then each item's own data (OnSave / OnLoad) -----------------
        // Written right after SaveManager.Save into the slot it just wrote [observed 2026-10-11, SpreaderBar].

        private static void SavePostfix()
        {
            try
            {
                if (HubController.Instance == null || SaveRapper.IsSystemData || SaveRapper.currentDataPath == SaveRapper.SystemDataPath) return;
                SaveRapper.Save(Missions.SaveKey, Missions.Locks.Serialize());
                SaveRapper.Save(Locking.SaveKey, Locking.Locks.Serialize());
                SaveRapper.Save(Placements.SaveKey, Placements.Serialize());
                FMF.Links.LinkSystem.OnSave();
                Plugin.Logger.LogInfo("[SFM-ACCEPT] save: " + Missions.Locks.Count + " mission locks, " + Locking.Locks.Count + " key locks, " + Placements.Store.All.Count + " placed objects, path=" + SaveRapper.currentDataPath);
                var slot = new SaveSlot(SaveRapper.currentDataPath);
                foreach (var item in HubController.Items())
                {
                    if (item.OnSave == null) continue;
                    try { item.OnSave(slot); }
                    catch (Exception e) { HubController.Fail(item.Id + ".OnSave", e); }
                }
            }
            catch (Exception e) { HubController.Fail("save hook", e); }
        }

        private static void LoadPostfix()
        {
            try
            {
                var c = HubController.Instance;
                if (c == null || SaveRapper.IsSystemData || SaveRapper.currentDataPath == SaveRapper.SystemDataPath) return;
                c.OnSaveLoaded();
                Missions.OnLoad(SaveRapper.Load(Missions.SaveKey, ""));
                Locking.OnLoad(SaveRapper.Load(Locking.SaveKey, ""));
                Placements.OnLoad(SaveRapper.Load(Placements.SaveKey, ""));
                FMF.Links.LinkSystem.OnLoad();
                Plugin.Logger.LogInfo("[SFM-ACCEPT] load: path=" + SaveRapper.currentDataPath);
                var slot = new SaveSlot(SaveRapper.currentDataPath);
                foreach (var item in HubController.Items())
                {
                    if (item.OnLoad == null) continue;
                    try { item.OnLoad(slot); }
                    catch (Exception e) { HubController.Fail(item.Id + ".OnLoad", e); }
                }
            }
            catch (Exception e) { HubController.Fail("load hook", e); }
        }
    }
}
