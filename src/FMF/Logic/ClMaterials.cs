using System;
using System.Collections.Generic;
using System.Text.Json;

namespace FMF.Logic
{
    /// <summary>A Cosplay Loader material spec (<c>BepInEx/plugins/ModMaterials/&lt;folder&gt;/*.json</c>), fields as
    /// docs/knowledge/cosplay-loader.md records them. Texture paths are full paths (relative to the spec's folder in the file).</summary>
    public sealed class ClMaterialSpec
    {
        public string Name, Shader, Folder, File;
        public Dictionary<string, string> Textures = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, float[]> Colors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        public Dictionary<string, float> Floats = new Dictionary<string, float>(StringComparer.Ordinal);
        public Dictionary<string, float[]> Vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        public List<string> Keywords = new List<string>();
        public bool DoubleSided, Transparent;
        public int RenderQueue = -1;
    }

    /// <summary>
    /// Reads Cosplay Loader's material specs and indexes them by name the way the loader does (one table over <c>ModMaterials</c>
    /// and its direct subfolders, keyed by the spec's <c>name</c>, case-insensitive; a descriptor's <c>materialRef</c> may name a
    /// spec in any folder). Texture keys accept the loader's aliases (baseColor -> _MainTex, normal -> _BumpMap, emission ->
    /// _EmissionMap, specular -> _SpecGlossMap). Verified: unit tests (the sample's fields, aliases, duplicates, junk files).
    /// </summary>
    public static class ClMaterials
    {
        public static readonly IReadOnlyDictionary<string, string> TextureAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["baseColor"] = "_MainTex",
            ["normal"] = "_BumpMap",
            ["emission"] = "_EmissionMap",
            ["specular"] = "_SpecGlossMap",
        };

        /// <summary>A spec, or null with the reason when the file is not one (no name, no shader and no textures).</summary>
        public static ClMaterialSpec Parse(string json, string folder, out string error)
        {
            error = null;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (JsonException e) { error = "JSON parse failed: " + e.Message; return null; }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { error = "not an object"; return null; }
                var spec = new ClMaterialSpec { Folder = folder, Name = Text(root, "name"), Shader = Text(root, "shader") };
                if (string.IsNullOrWhiteSpace(spec.Name)) { error = "no 'name'"; return null; }
                if (root.TryGetProperty("textures", out var tex) && tex.ValueKind == JsonValueKind.Object)
                    foreach (var p in tex.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                        {
                            string prop = TextureAliases.TryGetValue(p.Name, out string alias) ? alias : p.Name;
                            spec.Textures[prop] = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, p.Value.GetString()));
                        }
                if (spec.Shader == null && spec.Textures.Count == 0) { error = "no 'shader' and no 'textures'"; return null; }
                ReadNumbers(root, "colors", spec.Colors, 4);
                ReadNumbers(root, "vectors", spec.Vectors, 4);
                if (root.TryGetProperty("floats", out var fl) && fl.ValueKind == JsonValueKind.Object)
                    foreach (var p in fl.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.Number) spec.Floats[p.Name] = p.Value.GetSingle();
                if (root.TryGetProperty("keywords", out var kw) && kw.ValueKind == JsonValueKind.Array)
                    foreach (var k in kw.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.String) spec.Keywords.Add(k.GetString());
                spec.DoubleSided = Bool(root, "doubleSided");
                spec.Transparent = Bool(root, "transparent");
                if (root.TryGetProperty("renderQueue", out var rq) && rq.ValueKind == JsonValueKind.Number && rq.TryGetInt32(out int q)) spec.RenderQueue = q;
                return spec;
            }
        }

        /// <summary>Every spec of the given files, by name (case-insensitive; the first file wins, later ones are noted).</summary>
        public static Dictionary<string, ClMaterialSpec> Index(IEnumerable<string> files, Func<string, string> readText, List<string> notes)
        {
            var table = new Dictionary<string, ClMaterialSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                ClMaterialSpec spec;
                string error;
                try { spec = Parse(readText(file), System.IO.Path.GetDirectoryName(file), out error); }
                catch (Exception e) { spec = null; error = e.Message; }
                if (spec == null) { notes?.Add(System.IO.Path.GetFileName(file) + ": not a material (" + error + ")"); continue; }
                spec.File = file;
                if (table.ContainsKey(spec.Name)) { notes?.Add(System.IO.Path.GetFileName(file) + ": material '" + spec.Name + "' is already defined"); continue; }
                table[spec.Name] = spec;
            }
            return table;
        }

        private static void ReadNumbers(JsonElement root, string name, Dictionary<string, float[]> into, int length)
        {
            if (!root.TryGetProperty(name, out var obj) || obj.ValueKind != JsonValueKind.Object) return;
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Array) continue;
                var v = new float[length];
                if (length == 4) v[3] = 1;
                int i = 0;
                foreach (var n in p.Value.EnumerateArray())
                {
                    if (i >= length) break;
                    if (n.ValueKind == JsonValueKind.Number) v[i] = n.GetSingle();
                    i++;
                }
                into[p.Name] = v;
            }
        }

        private static string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }
}
