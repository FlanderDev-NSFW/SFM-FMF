using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FMF.Logic.Links
{
    /// <summary>What pulling on a connector does (docs/plans/FMF-Connectors.md).</summary>
    public enum PullEffect
    {
        /// <summary>Her whole body is held back (collar, waist, ankle, wrist to the world): her step is undone at the reach.</summary>
        Body = 0,
        /// <summary>A breast is drawn out first (with BreastPhysics), then her body is held back.</summary>
        BreastLeft = 1,
        BreastRight = 2,
        /// <summary>Nothing: decoration.</summary>
        None = 3,
    }

    /// <summary>The look and weight of a link.</summary>
    public enum LinkKind { Chain = 0, Rope = 1, Leash = 2 }

    /// <summary>
    /// A connector as the rules see it: a stable key, whether it is on her body or in the world, its pull, how many links it
    /// takes, and (world ones) the map it is on. Keys:
    /// <c>worn:&lt;wearable&gt;#&lt;connector&gt;</c> (a hub wearable), <c>cloth:&lt;item id&gt;#&lt;connector&gt;</c> (a worn
    /// clothing item: the game's or a pack's), <c>placed:&lt;placeable&gt;@&lt;stage&gt;@&lt;x,y,z cm&gt;#&lt;connector&gt;</c>,
    /// <c>map:&lt;stage&gt;@&lt;x,y,z cm&gt;</c> (a pole or railing of the map).
    /// </summary>
    public sealed class ConnectorInfo
    {
        public string Key = "";
        public string Name = "";
        public bool OnBody;
        public PullEffect Pull = PullEffect.Body;
        public int Capacity = 1;
        /// <summary>World connectors: the map (<c>StageType</c> name); body ones: "".</summary>
        public string Stage = "";
    }

    /// <summary>One link between two connectors (by key). Length in metres: the chain's length; a body-to-body link is never
    /// drawn shorter than its ends are apart (it never pulls her limbs - decided 2026-12-18).</summary>
    public sealed class LinkData
    {
        public string A = "", B = "";
        public LinkKind Kind = LinkKind.Chain;
        public float Length = 1f;

        public string Id => A + "~" + B;
        public bool Has(string key) => A == key || B == key;
        public string Other(string key) => A == key ? B : A;
    }

    /// <summary>The shape a map collider has, as a link end.</summary>
    public enum PoleShape { None = 0, Upright = 1, Bar = 2, PanelTop = 3 }

    /// <summary>
    /// Where a pole or railing of the map must be to count (a census of every map's colliders found kerb stones, path borders,
    /// ceiling and wall lights shaped like bars [observed 2026-12-19]): an upright stands on the ground (its foot within
    /// <see cref="FootGap"/>); a lying bar has room below it (<see cref="BarClearance"/>) and a panel's top edge (a railing) is
    /// <see cref="MinTop"/> to <see cref="MaxTop"/> above the ground - within her reach, as a handrail is. Heights in metres;
    /// <c>ground</c> null when nothing was found below within the probe's reach.
    /// </summary>
    public static class PoleRules
    {
        public const float FootGap = 0.5f, BarClearance = 0.25f, MinTop = 0.5f, MaxTop = 2.2f, Probe = 4f;

        /// <param name="aimed">the aimed point's height: on an upright, the link is hooked there, so it must be within reach</param>
        public static string Accept(PoleShape shape, float bottom, float top, float? ground, float aimed)
        {
            if (shape == PoleShape.None) return "not a pole or railing";
            if (ground == null) return "not standing on anything";
            float g = ground.Value;
            if (shape == PoleShape.Upright)
                return bottom - g > FootGap ? "it doesn't reach the ground (a lamp or a sign)"
                     : aimed - g > MaxTop ? "aim lower - within her reach (" + (MaxTop * 100f).ToString("0") + " cm)" : null;
            if (top - g > MaxTop) return "out of her reach (over " + (MaxTop * 100f).ToString("0") + " cm up)";
            if (shape == PoleShape.Bar && bottom - g < BarClearance) return "it lies on the ground (a kerb or border)";
            if (top - g < MinTop) return "too low (a kerb or border)";
            return null;
        }
    }

    public static class LinkRules
    {
        public const float MinLength = 0.3f, MaxLength = 5f, Step = 0.1f;
        public const int MaxLinks = 8;

        public static float ClampLength(float metres)
        {
            if (float.IsNaN(metres)) return 1f;
            float l = Math.Max(MinLength, Math.Min(MaxLength, metres));
            return (float)Math.Round(l / Step) * Step;
        }

        /// <summary>Why <paramref name="a"/> and <paramref name="b"/> cannot be linked now, or null.</summary>
        public static string CanLink(ConnectorInfo a, ConnectorInfo b, IReadOnlyList<LinkData> links)
        {
            if (a == null || b == null) return "pick both ends";
            if (a.Key == b.Key) return "pick two different points";
            if (!a.OnBody && !b.OnBody) return "both ends are in the world - one must be on her";
            if (links.Count >= MaxLinks) return "at most " + MaxLinks + " links at once";
            if (links.Any(l => l.Has(a.Key) && l.Has(b.Key))) return "these two are linked already";
            string full = Full(a, links) ?? Full(b, links);
            return full;
        }

        private static string Full(ConnectorInfo c, IReadOnlyList<LinkData> links)
        {
            int n = links.Count(l => l.Has(c.Key));
            return n >= Math.Max(1, c.Capacity) ? c.Name + " takes no more links" : null;
        }

        /// <summary>The length a link is simulated with: its own, but a body-to-body link at least as long as its ends are apart
        /// now (plus 3 %), so it hangs slack whatever her animation does.</summary>
        public static float DrawnLength(LinkData link, bool bodyToBody, float endsApart) =>
            bodyToBody ? Math.Max(link.Length, endsApart * 1.03f) : link.Length;

        /// <summary>The new length after a + / - step, clamped to the range.</summary>
        public static float Stepped(float length, int steps) => ClampLength(length + steps * Step);

        /// <summary>A new link's length: the ends' distance plus <paramref name="slack"/>, rounded up to a step, in the range.</summary>
        public static float ForDistance(float apart, float slack) =>
            ClampLength((float)Math.Ceiling((apart + slack) / Step - 1e-3) * Step);
    }

    /// <summary>Connector keys: building and reading them (positions in whole centimetres, invariant culture).</summary>
    public static class ConnectorKey
    {
        public static string Worn(string wearableId, string connectorId) => "worn:" + wearableId + "#" + connectorId;
        public static string Cloth(string itemId, string connectorId) => "cloth:" + itemId + "#" + connectorId;
        public static string Placed(string placeableId, string stage, float x, float y, float z, string connectorId) =>
            "placed:" + placeableId + "@" + stage + "@" + Cm(x, y, z) + "#" + connectorId;
        public static string Map(string stage, float x, float y, float z) => "map:" + stage + "@" + Cm(x, y, z);

        public static string Cm(float x, float y, float z) =>
            string.Join(",", new[] { x, y, z }.Select(v => ((int)Math.Round(v * 100f)).ToString(CultureInfo.InvariantCulture)));

        /// <summary>The kind ("worn", "cloth", "placed", "map") of a key, or "".</summary>
        public static string KindOf(string key)
        {
            int c = key?.IndexOf(':') ?? -1;
            return c > 0 ? key.Substring(0, c) : "";
        }

        /// <summary>The map of a world key ("placed:", "map:"), else "".</summary>
        public static string StageOf(string key)
        {
            string kind = KindOf(key);
            if (kind == "map") { var rest = key.Substring(4); int at = rest.IndexOf('@'); return at > 0 ? rest.Substring(0, at) : ""; }
            if (kind == "placed") { var parts = key.Substring(7).Split('@'); return parts.Length >= 3 ? parts[1] : ""; }
            return "";
        }

        public static bool IsWorld(string key) { string k = KindOf(key); return k == "map" || k == "placed"; }

        /// <summary>The position of a "map:" or "placed:" key in metres.</summary>
        public static bool TryPosition(string key, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            string kind = KindOf(key);
            string cm;
            if (kind == "map") { int at = key.IndexOf('@'); if (at < 0) return false; cm = key.Substring(at + 1); }
            else if (kind == "placed")
            {
                var parts = key.Substring(7).Split('@');
                if (parts.Length < 3) return false;
                cm = parts[2];
                int hash = cm.IndexOf('#');
                if (hash >= 0) cm = cm.Substring(0, hash);
            }
            else return false;
            var v = cm.Split(',');
            if (v.Length != 3) return false;
            if (!int.TryParse(v[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)
                || !int.TryParse(v[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)
                || !int.TryParse(v[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c)) return false;
            x = a / 100f; y = b / 100f; z = c / 100f;
            return true;
        }
    }

    /// <summary>The links of a save as text (FMF's slot key <c>FMF.Links</c>): one per line, <c>A|B|kind|length cm</c>.</summary>
    public static class LinkSave
    {
        public static string Write(IEnumerable<LinkData> links)
        {
            var sb = new StringBuilder();
            foreach (var l in links)
                sb.Append(l.A.Replace("|", "")).Append('|').Append(l.B.Replace("|", "")).Append('|').Append(l.Kind)
                  .Append('|').Append(((int)Math.Round(l.Length * 100f)).ToString(CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        public static List<LinkData> Read(string text)
        {
            var list = new List<LinkData>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string line in text.Split('\n'))
            {
                var f = line.Trim().Split('|');
                if (f.Length != 4 || f[0] == "" || f[1] == "") continue;
                if (!Enum.TryParse(f[2], out LinkKind kind)) kind = LinkKind.Chain;
                if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cm)) cm = 100;
                list.Add(new LinkData { A = f[0], B = f[1], Kind = kind, Length = LinkRules.ClampLength(cm / 100f) });
            }
            return list;
        }
    }
}
