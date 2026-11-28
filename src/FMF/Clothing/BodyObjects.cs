using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Object3D.Player.Scripts;
using ExposureUnnoticed2.Object3D.Player.Scripts.Costume;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FMF.Clothing
{
    /// <summary>
    /// Every FMF record gets a body object, as the game's own costume parts have: a child of the series' controller
    /// (<c>Manustia/CosplayParent/&lt;series&gt;</c>, <c>CosplayController.parts[id]</c>) that the game switches on and off itself (equip,
    /// take off, take everything off), with FMF's drawing inside - so FMF items follow the game's own visibility like its parts do.
    /// Not needed for the game to run: a worn record without one loaded and played without errors (spike 2 control; the errors seen
    /// first came from missing enhancement entries, <see cref="CostumeRecords.EnsureEntries"/>). Rebuilt for every new avatar.
    /// </summary>
    internal static class BodyObjects
    {
        private static readonly Dictionary<string, GameObject> _objects = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _built = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static IntPtr _player; // the avatar the objects were made for
        public static string Status = "-"; // diagnostics

        public static void Tick()
        {
            var player = PlayerController.Instance;
            if (player != null) Ensure(player.Pca == null ? null : player.Pca.Animator);
            BuildShown();
        }

        /// <summary>What an item draws is built the first time the game shows its body object (she wears it), once per avatar.</summary>
        private static void BuildShown()
        {
            foreach (var kv in _objects)
            {
                var go = kv.Value;
                if (go == null || !go.activeSelf || _built.Contains(kv.Key)) continue;
                _built.Add(kv.Key);
                ClothingItem item = null;
                foreach (var i in CostumeRecords.Items)
                    if (string.Equals(i.Id, kv.Key, StringComparison.OrdinalIgnoreCase)) { item = i; break; }
                if (item?.Build == null) continue;
                try { item.Build(go.transform); }
                catch (Exception e) { Plugin.Logger.LogWarning("[SFM-ACCEPT] drawn: " + item.Id + " failed: " + e); }
            }
        }

        /// <summary>
        /// The objects under her avatar (the animator's object, <c>Manustia</c>). Also called right before the game equips from the
        /// save when a stage starts (<c>SetupCostumeFromGameState</c>), so the game switches the worn ones on itself.
        /// </summary>
        public static void Ensure(Animator avatar)
        {
            if (avatar == null) return;
            if (avatar.Pointer != _player) { _player = avatar.Pointer; _objects.Clear(); _built.Clear(); }
            var parent = avatar.transform.Find("CosplayParent");
            if (parent == null) return;
            foreach (var item in CostumeRecords.Items)
            {
                if (!item.Added) continue;
                if (_objects.TryGetValue(item.Id, out var existing) && existing != null) continue;
                int series = (int)item.Series;
                if (series < 0 || series >= parent.childCount) continue;
                var holder = parent.GetChild(series);
                var controller = holder.GetComponent<CosplayController>();
                if (controller == null) continue;
                var go = new GameObject("FMF " + item.Id);
                go.layer = holder.gameObject.layer;
                go.transform.SetParent(holder, false);
                go.SetActive(false); // what it draws is built when first shown (BuildShown)
                var parts = controller.parts;
                int length = Math.Max(parts == null ? 0 : parts.Length, item.RuntimeId + 1);
                var grown = new Il2CppReferenceArray<GameObject>(length);
                for (int i = 0; parts != null && i < parts.Length; i++) grown[i] = parts[i];
                grown[item.RuntimeId] = go;
                controller.parts = grown;
                _objects[item.Id] = go;
                go.SetActive(CostumeRecords.WornInGame(item));
                Plugin.Logger.LogInfo("[SFM-ACCEPT] body object: " + item.Id + " = " + holder.name + ".parts[" + item.RuntimeId + "] (" + (go.activeSelf ? "on" : "off") + ")");
            }
            Status = _objects.Count + " objects";
        }

        /// <summary>
        /// Live reload: what the item draws is thrown away (its drawing under the body object and the proxy bones it added under her
        /// bones, named "FMF &lt;id&gt; ...") and built again - at once if she wears it, else when she next does.
        /// </summary>
        public static void Rebuild(string itemId)
        {
            _built.Remove(itemId);
            if (!_objects.TryGetValue(itemId, out var go) || go == null) return;
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                var child = go.transform.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            var avatar = go.GetComponentInParent<Animator>();
            if (avatar == null) return;
            string prefix = "FMF " + itemId + " ";
            foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    t.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(t.gameObject);
                }
        }

        public static bool Shown(ClothingItem item) => _objects.TryGetValue(item.Id, out var go) && go != null && go.activeSelf;

        /// <summary>The object exists (the game may switch it); before that the game's calls for this number are skipped.</summary>
        public static bool Exists(ClothingItem item) => _objects.TryGetValue(item.Id, out var go) && go != null;
    }
}
