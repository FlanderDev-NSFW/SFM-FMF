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
        private static Preview _preview;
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
            // Spike 4: a live picture of her and the pack outfits' icons.
            var cancel = contents.Find("CancelButton").gameObject;
            _preview = Preview.Create(contents, new Vector2(-400f, 5f), new Vector2(170f, 210f));
            AddButton(cancel, contents, "<", new Vector2(-460f, -124f), () => _preview?.Turn(-45f));
            AddButton(cancel, contents, ">", new Vector2(-340f, -124f), () => _preview?.Turn(45f));
            float x = -190f;
            int icons = 0;
            var herBones = Clothing.GlbDrawing.HerBones();
            foreach (var outfit in Clothing.ClLegacy.Registered)
            {
                if (x > 470f) break;
                var o = outfit;
                var tex = Icons.Get(o.ItemId, Clothing.GlbDrawing.GlbPath(o), () => Clothing.GlbDrawing.IconSubject(o, herBones));
                AddIcon(contents, tex, o.DisplayName, new Vector2(x, 25f), title);
                if (tex != null) icons++;
                x += 150f;
            }
            Status = "open";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: open (preview camera on her layers, " + icons + " icons)");
        }

        private static void AddButton(GameObject template, Transform parent, string label, Vector2 position, Action click)
        {
            var go = UnityEngine.Object.Instantiate(template, parent, false);
            go.name = "FmfButton " + label;
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(100f, rt.sizeDelta.y);
            MenuEntry.Wire(go, label, click);
        }

        private static void AddIcon(Transform parent, Texture2D tex, string name, Vector2 position, TextMeshProUGUI style)
        {
            var go = new GameObject("FmfIcon " + name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(110f, 110f);
            var image = go.AddComponent<UnityEngine.UI.RawImage>();
            image.texture = tex;
            image.color = tex != null ? Color.white : new Color(1f, 1f, 1f, 0.1f);
            image.raycastTarget = false;
            var labelGo = new GameObject("Label");
            var lrt = labelGo.AddComponent<RectTransform>();
            lrt.SetParent(rt, false);
            lrt.anchoredPosition = new Vector2(0f, -72f);
            lrt.sizeDelta = new Vector2(140f, 30f);
            var text = labelGo.AddComponent<TextMeshProUGUI>();
            text.font = style.font;
            text.fontSize = 18f;
            text.alignment = TextAlignmentOptions.Center;
            text.text = name;
            text.raycastTarget = false;
        }

        private static void DropPreview()
        {
            _preview?.Destroy();
            _preview = null;
        }

        public static void Close()
        {
            DropPreview();
            if (IsOpen) _view.Close();
            Status = "closed";
            Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: closed (Close)");
        }

        /// <summary>Notices when the game closed it (Escape) - for the log.</summary>
        public static void Tick()
        {
            if (Status == "open" && IsOpen) _preview?.Tick();
            if (Status == "open" && !IsOpen)
            {
                DropPreview();
                Status = "closed";
                _view = null;
                Plugin.Logger.LogInfo("[SFM-ACCEPT] screen: closed by the game");
            }
        }
    }
}
