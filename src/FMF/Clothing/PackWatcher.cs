using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using FMF.Logic.Packs;
using UnityEngine;

namespace FMF.Clothing
{
    /// <summary>
    /// Live reload (plan D, for pack authors): once a second the pack folders are looked at (file count, newest write -
    /// <see cref="PackChanges"/>); a folder that changed is reloaded (<see cref="PackLoader.Reload"/>) once it has been quiet for a
    /// look (an editor or exporter writing several files is not caught half way), and the result is shown in the game's message
    /// line. Config <c>Packs.LiveReload</c> (on).
    /// </summary>
    internal static class PackWatcher
    {
        private static ConfigEntry<bool> _enabled;
        private static Dictionary<string, FolderStamp> _stamps;
        private static readonly HashSet<string> _pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static float _nextLook;
        public static string Status = "-";

        public static void Init(ConfigFile config)
        {
            _enabled = config.Bind("Packs", "LiveReload", true,
                "Reload an FMF pack while the game runs when its files change (for pack authors): models, textures and materials of its items; new items come with the next game start.");
        }

        public static void Tick()
        {
            if (_enabled == null || !_enabled.Value || Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 1f;
            var now = Look();
            if (_stamps == null) { _stamps = now; Status = "watching " + now.Count + " packs"; return; }
            var changed = PackChanges.Changed(_stamps, now);
            _stamps = now;
            // Reload what changed at the last look and stayed the same since.
            foreach (string dir in new List<string>(_pending))
            {
                if (changed.Contains(dir)) continue;
                _pending.Remove(dir);
                try
                {
                    string line = PackLoader.Reload(dir);
                    Status = line;
                    SfmKit.Game.GameUi.Message("FMF: " + line);
                }
                catch (Exception e) { Plugin.Fail("reloading " + dir, e); }
            }
            foreach (string dir in changed) _pending.Add(dir);
        }

        private static Dictionary<string, FolderStamp> Look()
        {
            var stamps = new Dictionary<string, FolderStamp>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!Directory.Exists(PackLoader.Root)) return stamps;
                foreach (string dir in Directory.GetDirectories(PackLoader.Root))
                {
                    var files = new List<(string, long)>();
                    foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        files.Add((f, File.GetLastWriteTimeUtc(f).Ticks));
                    stamps[Path.GetFullPath(dir)] = PackChanges.Stamp(files);
                }
            }
            catch (Exception e) { Status = "could not look at the packs: " + e.Message; }
            return stamps;
        }
    }
}
