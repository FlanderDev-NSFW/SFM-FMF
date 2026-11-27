using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FMF.Logic
{
    /// <summary>One pack folder of Cosplay Loader's <c>ModCosplays</c>, with its json files in the order the file system lists them.</summary>
    public sealed class ClFolder
    {
        public string Name;
        public string Path;
        /// <summary><c>*.cosplay.json</c> in the folder (used when there are any).</summary>
        public IReadOnlyList<string> CosplayJsonFiles = Array.Empty<string>();
        /// <summary><c>*.json</c> in the folder (used otherwise).</summary>
        public IReadOnlyList<string> JsonFiles = Array.Empty<string>();
    }

    /// <summary>An outfit Cosplay Loader would add to the game (it passed every check the loader makes).</summary>
    public sealed class ClOutfit
    {
        public string Folder, File, ModelName, DisplayName, Glb;
        /// <summary>The material spec's name (ModMaterials), or null when only <c>textures.baseColor</c> is given.</summary>
        public string MaterialRef;
        /// <summary><c>textures.baseColor</c> of the descriptor (relative to its folder), or null.</summary>
        public string BaseColor;
        /// <summary>The pack folder's full path (set by <see cref="ClPacks.Scan"/>).</summary>
        public string FolderPath;
        public int Category;
        public int Covers, StrangeBonus, RpBonus, DokidokiBonus;

        /// <summary>FMF's stable id: "cl/&lt;folder&gt;/&lt;modelName&gt;".</summary>
        public string ItemId => "cl/" + Folder + "/" + ModelName;
    }

    /// <summary>
    /// Reads Cosplay Loader outfit packs (<c>BepInEx/plugins/ModCosplays/&lt;folder&gt;/*.json</c>) the way Cosplay Loader 2.2.1 does
    /// (its decompiled <c>GltfBank</c> / <c>CosplayModel</c> / <c>MinimalGltf</c>; docs/knowledge/cosplay-loader.md), and in the same
    /// order: every folder as the file system lists it, in each folder the <c>*.cosplay.json</c> files if there are any, else every
    /// <c>*.json</c>. An outfit counts only if the loader would have added it - the descriptor has modelName (or name),
    /// displayName, categoryType, glb and materialRef (or textures.baseColor), and its GLB is a glTF 2 binary whose first node with
    /// a mesh and a skin has a first primitive with POSITION, JOINTS_0 and WEIGHTS_0 - because only those took a number in the
    /// game's costume series. An unknown categoryType becomes the first series (GeneralHead), as in the loader. Verified: L1.
    /// </summary>
    public static class ClPacks
    {
        public static List<ClOutfit> Scan(IReadOnlyList<ClFolder> folders, Func<string, string> readText, Func<string, Stream> openGlb,
            IReadOnlyDictionary<string, int> categories, List<string> notes)
        {
            var outfits = new List<ClOutfit>();
            foreach (var folder in folders)
            {
                var files = folder.CosplayJsonFiles.Count > 0 ? folder.CosplayJsonFiles : folder.JsonFiles;
                foreach (string file in files)
                {
                    string name = System.IO.Path.GetFileName(file);
                    ClOutfit outfit;
                    string error;
                    try { outfit = ParseDescriptor(readText(file), categories, out error); }
                    catch (Exception e) { outfit = null; error = e.Message; }
                    if (outfit == null) { notes?.Add(folder.Name + "/" + name + ": not an outfit (" + error + ")"); continue; }
                    string glbPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder.Path, outfit.Glb));
                    string glbError;
                    try { using (var stream = openGlb(glbPath)) glbError = CheckGlb(stream); }
                    catch (Exception e) { glbError = "cannot read " + outfit.Glb + ": " + e.Message; }
                    if (glbError != null) { notes?.Add(folder.Name + "/" + name + ": model not usable (" + glbError + ")"); continue; }
                    outfit.Folder = folder.Name;
                    outfit.FolderPath = folder.Path;
                    outfit.File = name;
                    outfits.Add(outfit);
                }
            }
            return outfits;
        }

        /// <summary>The descriptor's fields, or null with the reason Cosplay Loader would refuse it.</summary>
        public static ClOutfit ParseDescriptor(string json, IReadOnlyDictionary<string, int> categories, out string error)
        {
            error = null;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (JsonException e) { error = "JSON parse failed: " + e.Message; return null; }
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) { error = "JSON parse failed"; return null; }
                var root = doc.RootElement;
                string model = Text(root, "modelName") ?? Text(root, "name");
                string display = Text(root, "displayName"), category = Text(root, "categoryType"), glb = Text(root, "glb");
                if (string.IsNullOrWhiteSpace(model)) { error = "Missing 'modelName'"; return null; }
                if (string.IsNullOrWhiteSpace(display)) { error = "Missing 'displayName'"; return null; }
                if (string.IsNullOrWhiteSpace(category)) { error = "Missing 'categoryType'"; return null; }
                if (string.IsNullOrWhiteSpace(glb)) { error = "Missing 'glb'"; return null; }
                bool material = root.TryGetProperty("materialRef", out var m) && m.ValueKind == JsonValueKind.String;
                string baseColor = root.TryGetProperty("textures", out var t) && t.ValueKind == JsonValueKind.Object ? Text(t, "baseColor") : null;
                if (!material && string.IsNullOrWhiteSpace(baseColor)) { error = "'materialRef' Required"; return null; }
                return new ClOutfit
                {
                    ModelName = model,
                    DisplayName = display,
                    Glb = glb,
                    MaterialRef = material ? m.GetString() : null,
                    BaseColor = baseColor,
                    Category = ParseCategory(category, categories),
                    Covers = Int(root, "hiddenPartsType"),
                    StrangeBonus = Int(root, "strangeBonus"),
                    RpBonus = Int(root, "rpBonus"),
                    DokidokiBonus = Int(root, "dokidokiBonus"),
                };
            }
        }

        /// <summary>Like the loader: the exact name, then ignoring case, then a number; anything else is the first series (0).</summary>
        public static int ParseCategory(string text, IReadOnlyDictionary<string, int> categories)
        {
            if (text == null) return 0;
            foreach (var kv in categories)
                if (kv.Key == text) return kv.Value;
            foreach (var kv in categories)
                if (string.Equals(kv.Key, text, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            if (int.TryParse(text, out int n))
                foreach (var kv in categories)
                    if (kv.Value == n) return n;
            return 0;
        }

        /// <summary>Null when the GLB holds a mesh the loader can use, else why not. Reads the header and the JSON chunk only.</summary>
        public static string CheckGlb(Stream stream)
        {
            var head = new byte[20];
            if (Read(stream, head) < 20) return "Not a GLB";
            if (Encoding.ASCII.GetString(head, 0, 4) != "glTF") return "Not a GLB";
            if (BitConverter.ToUInt32(head, 4) != 2) return "Unsupported GLB version";
            int jsonLength = BitConverter.ToInt32(head, 12);
            if (Encoding.ASCII.GetString(head, 16, 4) != "JSON" || jsonLength <= 0 || jsonLength > 64 * 1024 * 1024) return "First GLB chunk is not JSON";
            var json = new byte[jsonLength];
            if (Read(stream, json) < jsonLength) return "GLB is cut short";
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array) return "no node with a mesh and a skin";
                foreach (var node in nodes.EnumerateArray())
                {
                    if (!node.TryGetProperty("mesh", out var mesh) || !node.TryGetProperty("skin", out _)) continue;
                    if (!root.TryGetProperty("meshes", out var meshes) || mesh.GetInt32() >= meshes.GetArrayLength()) return "mesh index out of range";
                    var primitives = meshes[mesh.GetInt32()].TryGetProperty("primitives", out var p) ? p : default;
                    if (primitives.ValueKind != JsonValueKind.Array || primitives.GetArrayLength() == 0) return "the skinned mesh has no primitive";
                    var attributes = primitives[0].TryGetProperty("attributes", out var a) ? a : default;
                    foreach (string need in new[] { "POSITION", "JOINTS_0", "WEIGHTS_0" })
                        if (attributes.ValueKind != JsonValueKind.Object || !attributes.TryGetProperty(need, out _)) return "the skinned mesh has no " + need;
                    return null;
                }
                return "no node with a mesh and a skin";
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException)
            {
                return "GLTF JSON parse failed";
            }
        }

        private static int Read(Stream s, byte[] buffer)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int n = s.Read(buffer, total, buffer.Length - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
    }
}
