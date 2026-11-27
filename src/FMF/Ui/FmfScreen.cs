using System;
using Common.CommonUI;
using Common.Scripts.UI;
using ExposureUnnoticed2.Object3D.IngameManager;
using HadakaCoat.ObjectsUi.Common.Button;
using TMPro;
using UnityEngine;

namespace FMF.Ui
{
    /// <summary>
    /// FMF's screen (spike 6: empty). Opened as a game panel (<c>InGameUiManager.Open</c> with the game's choice panel as the frame,
    /// docs/knowledge/api-notes/ui-and-input.md), so the game handles the cursor, holds her input and closes it with Escape; its title
    /// says FMF, the prefab's choice rows are removed, Close closes it.
    /// </summary>
    internal static class FmfScreen
    {
        public const string PanelName = "FmfScreen";
        private static BasePanelView _view;
        public static string Status = "closed";

        public static bool IsOpen => _view != null && _view.gameObject != null && _view.gameObject.activeInHierarchy;

        public static void Open()
        {
            var ui = InGameUiManager.Instance;
            var refs = AssetReferencer.Instance;
            if (ui == null || refs == null || refs.ChooseDildoPanel == null) { Status = "the game's UI is not ready"; return; }
            _view = ui.Open(refs.ChooseDildoPanel, false);
            if (_view == null) { Status = "the game did not open the panel"; return; }
            _view.gameObject.name = PanelName;
            var contents = _view.transform.Find("Contents");
            var title = contents.Find("Title").GetComponent<TextMeshProUGUI>();
            var loc = title.GetComponent<CommonTextView>();
            if (loc != null) UnityEngine.Object.DestroyImmediate(loc);
            title.text = "FMF";
            MenuEntry.Wire(contents.Find("CancelButton").gameObject, "Close", Close);
            var group = contents.GetComponentInChildren<ButtonGroupManager>(true);
            if (group != null)
            {
                for (int i = group.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(group.transform.GetChild(i).gameObject);
                group.ReSearchButton(true, true);
            }
            Status = "open";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: open");
        }

        public static void Close()
        {
            if (IsOpen) _view.Close();
            Status = "closed";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: closed (Close)");
        }

        /// <summary>Notices when the game closed it (Escape) - for the log.</summary>
        public static void Tick()
        {
            if (Status == "open" && !IsOpen)
            {
                Status = "closed";
                _view = null;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: closed by the game");
            }
        }
    }
}
