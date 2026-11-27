using System;
using Common.CommonUI;
using ExposureUnnoticed2.ObjectUI.InGameMenu;
using HadakaCoat.ObjectsUi.Common.Button;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FMF.Ui
{
    /// <summary>
    /// FMF's entry in the game's TAB menu (<c>InGameMenuPanel(Clone)/BaseBackGround/Grid</c>, a GridLayoutGroup of
    /// <c>InGameMenuItem</c> buttons): a copy of the last shown item with its own label and click, added whenever the menu is open
    /// (the panel is made anew each time), the button group re-scanned so keys / pad reach it.
    /// </summary>
    internal static class MenuEntry
    {
        public const string ButtonName = "InGameMenuItem FMF";
        public static string Status = "not added yet";

        public static void Tick()
        {
            var menu = InGameMenuView.Instance;
            if (menu == null || !menu.gameObject.activeInHierarchy) return;
            var grid = menu.transform.Find("BaseBackGround/Grid");
            if (grid == null || grid.Find(ButtonName) != null) return;

            Transform template = null;
            for (int i = grid.childCount - 1; i >= 0; i--)
            {
                var child = grid.GetChild(i);
                if (child.gameObject.activeSelf && child.GetComponent<ButtonView>() != null) { template = child; break; }
            }
            if (template == null) { Status = "no menu item to copy"; return; }
            var go = UnityEngine.Object.Instantiate(template.gameObject, grid, false);
            go.name = ButtonName;
            go.transform.SetAsLastSibling();
            Wire(go, "FMF", () => FmfScreen.Open());
            var info = go.transform.Find("InfoImage");
            if (info != null) info.gameObject.SetActive(false);
            var group = menu.buttonGroupManager ?? grid.GetComponent<ButtonGroupManager>();
            if (group != null) group.ReSearchButton(true, true);
            Status = "added after '" + template.GetComponentInChildren<TextMeshProUGUI>(true)?.text + "'";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] menu: FMF entry " + Status);
        }

        /// <summary>Own label and click for a copied game button (its localised text and persistent listeners removed).</summary>
        internal static void Wire(GameObject button, string label, Action click)
        {
            foreach (var text in button.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                var loc = text.GetComponent<CommonTextView>();
                if (loc != null) UnityEngine.Object.DestroyImmediate(loc);
                text.text = label;
            }
            // Game buttons click in one of two ways: the Unity Button's onClick (dialog rows), or ButtonView's own pointer handling,
            // which calls ButtonView.onClick and tells its ButtonGroupManager (the TAB menu's items: their Button.onClick is unused).
            // Both are set; one click runs the action once.
            int lastFrame = -1;
            var action = new Action(() =>
            {
                if (Time.frameCount == lastFrame) return;
                lastFrame = Time.frameCount;
                try { click(); }
                catch (Exception e) { Plugin.Fail("button " + label, e); }
            });
            var view = button.GetComponent<ButtonView>();
            var b = view != null ? view.button : button.GetComponent<Button>();
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>(action));
            if (view != null) view.onClick = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(action);
        }
    }
}
