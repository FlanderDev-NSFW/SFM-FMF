using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using FMF.Logic.Core;
using FMF.Logic.Gltf;

namespace FMF.Logic.Packs
{
    public enum Severity { Warning, Error }

    /// <summary>One problem found in a pack: which file, which field, what is wrong.</summary>
    public sealed class Problem
    {
        public Severity Severity;
        public string File, Field, Message;
        public override string ToString() => (Severity == Severity.Error ? "error" : "warning") + ": " + File + (string.IsNullOrEmpty(Field) ? "" : " [" + Field + "]") + ": " + Message;
    }

    /// <summary>An item of a pack, read and checked.</summary>
    public sealed class PackItem
    {
        public ItemDef Def;
        /// <summary>The game series its costume record goes into (CosplayType name).</summary>
        public string Series;
        public int StrangeBonus, RpBonus, DokidokiBonus;
        public string ModelPath, IconPath, File;
        /// <summary>The material (same fields as Cosplay Loader's spec), texture paths full.</summary>
        public ClMaterialSpec Material;
        /// <summary>True when the slot came from the model, not the item's data.</summary>
        public bool SlotGuessed;
    }

    public sealed class Pack
    {
        public string Id, Name, Author = "", Version = "", License = "", Description = "", Root;
        public List<PackItem> Items = new List<PackItem>();
        public List<Problem> Problems = new List<Problem>();
        public bool HasErrors => Problems.Exists(p => p.Severity == Severity.Error);
    }

    /// <summary>
    /// FMF's pack format, version 1 (mods/FMF/docs/PackFormat.md): a folder with <c>pack.json</c> and items in its <c>items</c>
    /// list and / or one json per item in <c>items/</c>; models GLB (glTF 2.0 binary), textures PNG / JPEG, all paths relative to
    /// the pack folder. <see cref="Read"/> reads and checks a pack: every problem names its file and field; an item with an error
    /// is left out, the rest load. Files come through callbacks so the checker runs in tests, the tool and the game.
    /// Verified: unit tests (a good pack, each kind of mistake).
    /// </summary>
    public static class PackFormat
    {
        /// <summary>An item's <c>connectors</c>: a list of <c>{ "id", "name", "bone", "offset": [x, y, z], "pull", "capacity" }</c>.</summary>
        private static List<ConnectorDef> ReadConnectors(JsonElement list, Action<string, string> err, Action<string, string> warn)
        {
            var result = new List<ConnectorDef>();
            if (list.ValueKind != JsonValueKind.Array) { err("connectors", "must be a list"); return result; }
            int i = 0;
            foreach (var c in list.EnumerateArray())
            {
                string f = "connectors[" + i++ + "]";
                if (c.ValueKind != JsonValueKind.Object) { err(f, "must be an object"); continue; }
                foreach (var p in c.EnumerateObject())
                    if (p.Name != "id" && p.Name != "name" && p.Name != "bone" && p.Name != "offset" && p.Name != "pull" && p.Name != "capacity")
                        warn(f + "." + p.Name, "a field FMF does not know: ignored (a typo?)");
                var d = new ConnectorDef();
                d.Id = c.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() ?? "" : "";
                if (d.Id.Length == 0 || d.Id.IndexOfAny(new[] { '#', '|', '@', ':' }) >= 0) { err(f + ".id", "missing, or contains # | @ :"); continue; }
                if (result.Exists(o => o.Id == d.Id)) { err(f + ".id", "'" + d.Id + "' is used twice"); continue; }
                d.Name = c.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "";
                d.Bone = c.TryGetProperty("bone", out var bone) && bone.ValueKind == JsonValueKind.String ? bone.GetString() ?? "" : "";
                if (!HerSkeleton.Set.Contains(d.Bone) && !HerSkeleton.Points.Contains(d.Bone)) { err(f + ".bone", "'" + d.Bone + "' is not one of her bones (e.g. Neck, Chest, Hips, Hand_L, Foot_R, Nipple_L)"); continue; }
                if (c.TryGetProperty("offset", out var off))
                {
                    if (off.ValueKind != JsonValueKind.Array || off.GetArrayLength() != 3) { err(f + ".offset", "must be [x, y, z] (the bone's local units)"); continue; }
                    var v = new float[3];
                    int k = 0;
                    bool ok = true;
                    foreach (var n in off.EnumerateArray()) { if (n.ValueKind == JsonValueKind.Number) v[k] = (float)n.GetDouble(); else ok = false; k++; }
                    if (!ok) { err(f + ".offset", "must be three numbers"); continue; }
                    d.X = v[0]; d.Y = v[1]; d.Z = v[2];
                }
                if (c.TryGetProperty("pull", out var pull))
                {
                    string s = pull.ValueKind == JsonValueKind.String ? pull.GetString() ?? "" : "";
                    if (s == "body") d.Pull = Links.PullEffect.Body;
                    else if (s == "breast-left") d.Pull = Links.PullEffect.BreastLeft;
                    else if (s == "breast-right") d.Pull = Links.PullEffect.BreastRight;
                    else if (s == "none") d.Pull = Links.PullEffect.None;
                    else { err(f + ".pull", "one of body, breast-left, breast-right, none"); continue; }
                }
                if (c.TryGetProperty("capacity", out var cap))
                {
                    if (cap.ValueKind != JsonValueKind.Number || !cap.TryGetInt32(out int n) || n < 1 || n > 8) { err(f + ".capacity", "a whole number 1 - 8"); continue; }
                    d.Capacity = n;
                }
                result.Add(d);
            }
            return result;
        }

        public const int Version = 1;

        private static readonly HashSet<string> PackFields = new HashSet<string> { "format", "id", "name", "author", "version", "license", "description", "items", "requires" };
        private static readonly HashSet<string> ItemFields = new HashSet<string> { "id", "kind", "name", "description", "slot", "series", "covers", "bonuses", "price", "rank", "model", "material", "icon", "connectors" };
        private static readonly HashSet<string> MaterialFields = new HashSet<string> { "shader", "textures", "colors", "floats", "vectors", "keywords", "doubleSided", "transparent", "renderQueue" };

        /// <summary>The game series an item's record goes into when the item does not say.</summary>
        public static string DefaultSeries(Slot slot)
        {
            switch (slot)
            {
                case Slot.Head: case Slot.Face: return "GeneralHead";
                case Slot.Legs: case Slot.Feet: return "GeneralLeg";
                default: return "GeneralUpperBody";
            }
        }

        /// <param name="root">the pack folder</param>
        /// <param name="exists">does a file exist (full path)</param>
        /// <param name="read">a file's bytes (full path)</param>
        /// <param name="list">the json files in a folder (full paths), empty when there is none</param>
        /// <param name="series">the game's series names (CosplayType)</param>
        /// <param name="herBones">her bone names (<see cref="HerSkeleton.Set"/>)</param>
        public static Pack Read(string root, Func<string, bool> exists, Func<string, byte[]> read, Func<string, IEnumerable<string>> list,
            ICollection<string> series, ICollection<string> herBones, string language = "en")
        {
            root = Path.GetFullPath(root);
            var pack = new Pack { Root = root };
            string manifest = Path.Combine(root, "pack.json");
            void Add(Severity s, string file, string field, string message) =>
                pack.Problems.Add(new Problem { Severity = s, File = Rel(root, file), Field = field, Message = message });

            if (!exists(manifest)) { Add(Severity.Error, manifest, null, "no pack.json in the pack folder"); return pack; }
            JsonDocument doc;
            try { doc = JsonDocument.Parse(read(manifest), Options); }
            catch (JsonException e) { Add(Severity.Error, manifest, null, "not valid JSON: " + e.Message); return pack; }
            var itemElements = new List<(JsonElement Element, string File, JsonDocument Owner)>();
            using (doc)
            {
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) { Add(Severity.Error, manifest, null, "must be a JSON object"); return pack; }
                Unknown(r, PackFields, manifest, "", Add);
                int format = r.TryGetProperty("format", out var f) && f.TryGetInt32(out int fv) ? fv : -1;
                if (format != Version) Add(format < 0 ? Severity.Warning : Severity.Error, manifest, "format", format < 0 ? "missing: version " + Version + " assumed" : "format " + format + " is not supported (this FMF reads " + Version + ")");
                pack.Id = Text(r, "id");
                if (!PackIdValid(pack.Id)) { Add(Severity.Error, manifest, "id", "missing or not a pack id (lower-case letters, digits, '.', '_' and '-'; e.g. \"author.collars\")"); return pack; }
                pack.Name = Localized(r, "name", language) ?? pack.Id;
                if (Text(r, "name") == null && !r.TryGetProperty("name", out _)) Add(Severity.Warning, manifest, "name", "missing: the id is shown");
                pack.Author = Text(r, "author") ?? "";
                pack.Version = Text(r, "version") ?? "";
                pack.License = Text(r, "license") ?? "";
                pack.Description = Localized(r, "description", language) ?? "";
                if (pack.Version.Length == 0) Add(Severity.Warning, manifest, "version", "missing");
                if (pack.License.Length == 0) Add(Severity.Warning, manifest, "license", "missing: say how others may use the pack's files");
                if (r.TryGetProperty("items", out var items))
                {
                    if (items.ValueKind != JsonValueKind.Array) Add(Severity.Error, manifest, "items", "must be a list");
                    else foreach (var e in items.EnumerateArray()) itemElements.Add((e.Clone(), manifest, null));
                }
            }
            foreach (string file in list(Path.Combine(root, "items")).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try { var d = JsonDocument.Parse(read(file), Options); itemElements.Add((d.RootElement, file, d)); }
                catch (JsonException e) { Add(Severity.Error, file, null, "not valid JSON: " + e.Message); }
            }
            if (itemElements.Count == 0) Add(Severity.Warning, manifest, "items", "the pack has no items");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (element, file, owner) in itemElements)
            {
                var item = ReadItem(pack, element, file, root, exists, read, series, herBones, language, Add);
                owner?.Dispose();
                if (item == null) continue;
                if (!seen.Add(item.Def.Id)) { Add(Severity.Error, file, "id", "'" + item.Def.Id + "' is used twice in this pack"); continue; }
                pack.Items.Add(item);
            }
            return pack;
        }

        private static PackItem ReadItem(Pack pack, JsonElement e, string file, string root, Func<string, bool> exists, Func<string, byte[]> read,
            ICollection<string> series, ICollection<string> herBones, string language, Action<Severity, string, string, string> add)
        {
            int errors = 0;
            void Err(string field, string message) { errors++; add(Severity.Error, file, field, message); }
            void Warn(string field, string message) => add(Severity.Warning, file, field, message);
            if (e.ValueKind != JsonValueKind.Object) { Err(null, "an item must be a JSON object"); return null; }
            string localId = Text(e, "id");
            string where = localId != null ? "item '" + localId + "' " : "";
            Unknown(e, ItemFields, file, where, add);
            if (!ItemPartValid(localId)) { Err("id", "missing or not an item id (letters, digits, '.', '_', '-')"); return null; }
            var item = new PackItem { File = file, Def = new ItemDef { Id = pack.Id + "/" + localId, Source = ItemSource.Pack, Set = pack.Name } };
            string kind = (Text(e, "kind") ?? "clothing").ToLowerInvariant();
            if (kind != "clothing") Err("kind", "'" + kind + "': only \"clothing\" is supported in format " + Version);
            item.Def.Kind = ItemKind.Clothing;
            item.Def.Name = Localized(e, "name", language);
            if (string.IsNullOrWhiteSpace(item.Def.Name)) { Warn("name", "missing: the id is shown"); item.Def.Name = localId; }
            item.Def.Description = Localized(e, "description", language) ?? "";

            string slotText = Text(e, "slot");
            if (slotText != null && !Slots.TryParse(slotText, out item.Def.Slot)) Err("slot", "'" + slotText + "' is not a slot (" + string.Join(", ", Slots.Order.Select(Slots.Name)) + ")");

            item.Series = Text(e, "series");
            if (item.Series != null && series != null && !series.Contains(item.Series)) Err("series", "'" + item.Series + "' is not one of the game's series (" + string.Join(", ", series) + ")");

            if (e.TryGetProperty("covers", out var covers))
            {
                var names = new List<string>();
                if (covers.ValueKind == JsonValueKind.String) names.Add(covers.GetString());
                else if (covers.ValueKind == JsonValueKind.Array) foreach (var c in covers.EnumerateArray()) names.Add(c.ValueKind == JsonValueKind.String ? c.GetString() : c.ToString());
                else Err("covers", "must be a name or a list of names");
                var unknown = new List<string>();
                item.Def.Covers = Coverage.Parse(names, unknown);
                if (unknown.Count > 0) Err("covers", "unknown: " + string.Join(", ", unknown) + " (chest, hip, crotch, back, hipcrouch, everything)");
            }
            if (e.TryGetProperty("bonuses", out var bonuses))
            {
                if (bonuses.ValueKind != JsonValueKind.Object) Err("bonuses", "must be an object");
                else
                {
                    foreach (var p in bonuses.EnumerateObject())
                        if (p.Name != "strange" && p.Name != "rp" && p.Name != "dokidoki") Warn("bonuses." + p.Name, "not a bonus FMF knows (strange, rp, dokidoki): ignored");
                    item.StrangeBonus = Int(bonuses, "strange", 0, file, "bonuses.strange", Err);
                    item.RpBonus = Int(bonuses, "rp", 0, file, "bonuses.rp", Err);
                    item.DokidokiBonus = Int(bonuses, "dokidoki", 0, file, "bonuses.dokidoki", Err);
                }
            }
            if (e.TryGetProperty("connectors", out var connectors)) item.Def.Connectors = ReadConnectors(connectors, Err, Warn);

            item.Def.Price = Int(e, "price", 0, file, "price", Err);
            item.Def.Rank = Int(e, "rank", 0, file, "rank", Err);
            if (item.Def.Price < 0) Err("price", "must not be negative");
            if (item.Def.Rank < 0) Err("rank", "must not be negative");

            // Model: read and checked like FMF will draw it.
            string model = Text(e, "model");
            if (model == null) Err("model", "missing: the .glb file to draw");
            else
            {
                item.ModelPath = Resolve(root, model, out string bad);
                if (bad != null) Err("model", bad);
                else if (!exists(item.ModelPath)) Err("model", "'" + model + "' not found in the pack");
                else
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(item.ModelPath);
                        var data = GltfData.FromGlb(read(item.ModelPath), rel => exists(Path.Combine(dir, rel)) ? read(Path.Combine(dir, rel)) : null);
                        var part = SkinnedPart.FirstSkinned(data);
                        int mapped = part.JointNames.Count(n => herBones == null || herBones.Contains(n));
                        if (mapped == 0) Err("model", "none of the model's " + part.JointNames.Length + " joints has the name of one of her bones (e.g. Hips, Spine, Chest, Neck, Head, UpperArm_L, UpperLeg_R, Foot_L)");
                        else if (slotText == null)
                        {
                            item.Def.Slot = SlotGuess.FromWeights(part.JointNames, part.Joints, part.Weights, herBones);
                            item.SlotGuessed = true;
                            Warn("slot", "missing: guessed '" + Slots.Name(item.Def.Slot) + "' from the model");
                        }
                        if (part.Uv0 == null && item.Def.Slot != Slot.None) Warn("model", "the mesh has no UVs (TEXCOORD_0): textures cannot show");
                    }
                    catch (GltfException g) { Err("model", "'" + model + "': " + g.Message); }
                }
            }
            if (slotText == null && !item.SlotGuessed && item.Def.Slot == Slot.None) item.Def.Slot = Slot.Accessories;
            if (item.Series == null) item.Series = DefaultSeries(item.Def.Slot);

            // Material: Cosplay Loader's spec fields, inline.
            if (e.TryGetProperty("material", out var mat))
            {
                if (mat.ValueKind != JsonValueKind.Object) Err("material", "must be an object (shader, textures, colors, floats ...)");
                else
                {
                    Unknown(mat, MaterialFields, file, where + "material ", add, "material.");
                    string json = "{\"name\":\"" + item.Def.Id.Replace("\"", "") + "\"," + (mat.TryGetProperty("shader", out _) ? "" : "\"shader\":\"Standard\",") +
                                  mat.GetRawText().Trim().TrimStart('{');
                    item.Material = ClMaterials.Parse(json, root, out string merr);
                    if (item.Material == null) Err("material", merr);
                    else
                        foreach (var kv in item.Material.Textures)
                        {
                            if (!kv.Value.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            {
                                Err("material.textures." + kv.Key, "points outside the pack");
                                continue;
                            }
                            string rel = kv.Value.Substring(root.Length).TrimStart('\\', '/');
                            if (!exists(kv.Value)) { Err("material.textures." + kv.Key, "'" + rel + "' not found in the pack"); continue; }
                            if (!IsImage(read(kv.Value))) Err("material.textures." + kv.Key, "'" + rel + "' is not a PNG or JPEG");
                        }
                }
            }
            else Warn("material", "missing: drawn plain white (Standard)");

            string icon = Text(e, "icon");
            if (icon != null)
            {
                item.IconPath = Resolve(root, icon, out string bad);
                if (bad != null) Err("icon", bad);
                else if (!exists(item.IconPath)) Err("icon", "'" + icon + "' not found in the pack");
                else if (!IsImage(read(item.IconPath))) Err("icon", "'" + icon + "' is not a PNG or JPEG");
            }
            return errors == 0 ? item : null;
        }

        // --- helpers ---------------------------------------------------------------------------------------------------------

        private static readonly JsonDocumentOptions Options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        public static bool PackIdValid(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char c in id) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-')) return false;
            return char.IsLetterOrDigit(id[0]);
        }

        private static bool ItemPartValid(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 100) return false;
            foreach (char c in id) if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')) return false;
            return true;
        }

        private static string Resolve(string root, string relative, out string problem)
        {
            problem = null;
            if (Path.IsPathRooted(relative) || relative.Replace('\\', '/').Split('/').Contains("..")) { problem = "'" + relative + "' must be a path inside the pack"; return null; }
            return Path.GetFullPath(Path.Combine(root, relative));
        }

        private static bool IsImage(byte[] b) =>
            b != null && b.Length > 8 && ((b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) || (b[0] == 0xFF && b[1] == 0xD8));

        private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        /// <summary>A text or a {"en": ..., "ja": ...} object: the language asked for, else English, else the first.</summary>
        private static string Localized(JsonElement e, string name, string language)
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            if (v.ValueKind == JsonValueKind.String) return v.GetString();
            if (v.ValueKind != JsonValueKind.Object) return null;
            string first = null;
            foreach (var p in v.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String) continue;
                if (string.Equals(p.Name, language, StringComparison.OrdinalIgnoreCase)) return p.Value.GetString();
                first ??= p.Value.GetString();
            }
            return v.TryGetProperty("en", out var en) && en.ValueKind == JsonValueKind.String ? en.GetString() : first;
        }

        private static int Int(JsonElement e, string name, int fallback, string file, string field, Action<string, string> err)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
            err(field, "must be a whole number");
            return fallback;
        }

        private static void Unknown(JsonElement e, HashSet<string> known, string file, string where, Action<Severity, string, string, string> add, string prefix = "")
        {
            foreach (var p in e.EnumerateObject())
                if (!known.Contains(p.Name)) add(Severity.Warning, file, prefix + p.Name, where + "has a field FMF does not know: ignored (a typo?)");
        }

        private static string Rel(string root, string file)
        {
            if (file == null) return "";
            string full = file;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length).TrimStart('\\', '/') : full;
        }

        /// <summary>All problems as lines (errors first).</summary>
        public static string Report(Pack pack)
        {
            var sb = new StringBuilder();
            foreach (var p in pack.Problems.OrderByDescending(p => p.Severity)) sb.AppendLine(p.ToString());
            return sb.ToString();
        }
    }
}
