using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace FMF.Logic.Core
{
    /// <summary>One part of a saved outfit: a clothing item or a restraint, by its stable id, with a restraint's settings.</summary>
    public sealed class OutfitPart
    {
        public const string Clothing = "clothing", Restraint = "restraint";
        public string Kind = Clothing;
        public string Id = "";
        /// <summary>A restraint's settings by name ("width" -> 26); empty for clothing.</summary>
        public Dictionary<string, double> Settings = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A saved outfit (UI decision 2026-11-27: global files in FMF's folder, shared by all saves; the outfit-card format without the
    /// picture until cards exist): what she wore - clothing ids, restraints with their settings - never locks. JSON:
    /// <c>{"format":"fmf-card","version":1,"kind":"outfit","title":...,"created":...,"parts":[{"kind":"clothing","id":...},
    /// {"kind":"restraint","id":...,"settings":{"width":26}}]}</c>. Pure; the tab reads and writes the files.
    /// </summary>
    public sealed class Outfit
    {
        public const int FormatVersion = 1;
        public string Title = "";
        public DateTime Created = DateTime.UtcNow;
        public List<OutfitPart> Parts = new List<OutfitPart>();

        public IEnumerable<OutfitPart> OfKind(string kind) => Parts.Where(p => p.Kind == kind);

        public string Serialize()
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("format", "fmf-card");
                w.WriteNumber("version", FormatVersion);
                w.WriteString("kind", "outfit");
                w.WriteString("title", Title ?? "");
                w.WriteString("created", Created.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                w.WriteStartArray("parts");
                foreach (var p in Parts)
                {
                    w.WriteStartObject();
                    w.WriteString("kind", p.Kind);
                    w.WriteString("id", p.Id);
                    if (p.Settings.Count > 0)
                    {
                        w.WriteStartObject("settings");
                        foreach (var kv in p.Settings.OrderBy(k => k.Key, StringComparer.Ordinal)) w.WriteNumber(kv.Key, Math.Round(kv.Value, 4));
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>Reads an outfit file; null with <paramref name="problem"/> when it is not one (or a newer format version).</summary>
        public static Outfit Parse(string json, out string problem)
        {
            problem = null;
            try
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { problem = "not a JSON object"; return null; }
                if (!Str(root, "kind").Equals("outfit", StringComparison.OrdinalIgnoreCase)) { problem = "not an outfit (kind '" + Str(root, "kind") + "')"; return null; }
                if (root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.GetInt32() > FormatVersion)
                { problem = "made by a newer FMF (format " + v.GetInt32() + ")"; return null; }
                var o = new Outfit { Title = Str(root, "title") };
                if (DateTime.TryParse(Str(root, "created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created)) o.Created = created;
                if (root.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
                    foreach (var e in parts.EnumerateArray())
                    {
                        if (e.ValueKind != JsonValueKind.Object) continue;
                        string id = Str(e, "id");
                        if (id.Length == 0) continue;
                        var part = new OutfitPart { Kind = Str(e, "kind").ToLowerInvariant() == OutfitPart.Restraint ? OutfitPart.Restraint : OutfitPart.Clothing, Id = id };
                        if (e.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object)
                            foreach (var kv in s.EnumerateObject())
                                if (kv.Value.ValueKind == JsonValueKind.Number) part.Settings[kv.Name] = kv.Value.GetDouble();
                        o.Parts.Add(part);
                    }
                return o;
            }
            catch (Exception e) { problem = "not valid JSON (" + e.Message + ")"; return null; }
        }

        private static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        /// <summary>"3 items + 1 restraint" (the card's note).</summary>
        public string Summary()
        {
            int c = OfKind(OutfitPart.Clothing).Count(), r = OfKind(OutfitPart.Restraint).Count();
            var bits = new List<string>();
            if (c > 0) bits.Add(c + (c == 1 ? " item" : " items"));
            if (r > 0) bits.Add(r + (r == 1 ? " restraint" : " restraints"));
            return bits.Count == 0 ? "empty" : string.Join(" + ", bits);
        }

        /// <summary>The first free "Outfit n" among <paramref name="taken"/> titles.</summary>
        public static string NextTitle(IEnumerable<string> taken)
        {
            var set = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            for (int n = 1; ; n++)
                if (!set.Contains("Outfit " + n)) return "Outfit " + n;
        }

        /// <summary>A file name for a title: letters, digits, space, '-' and '_' kept, the rest '_', at most 60 characters.</summary>
        public static string FileName(string title)
        {
            var sb = new StringBuilder();
            foreach (char ch in (title ?? "").Trim())
                sb.Append(char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '_' ? ch : '_');
            string s = sb.ToString().Trim();
            if (s.Length == 0) s = "outfit";
            return (s.Length > 60 ? s.Substring(0, 60) : s) + ".json";
        }
    }
}
