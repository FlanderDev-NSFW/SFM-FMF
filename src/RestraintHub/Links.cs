using System;
using System.Collections.Generic;
using UnityEngine;

namespace RestraintHub
{
    /// <summary>(2.7) What pulling on a <see cref="Connector"/> does.</summary>
    public enum ConnectorPull
    {
        /// <summary>Her whole body is held back: a link from it to the world keeps her within its length (she is never pulled).
        /// Collars, waist belts, cuffs, ankle shackles.</summary>
        Body = 0,
        /// <summary>Her left breast is drawn out first (with BreastPhysics installed), then her body is held back. Nipple rings.</summary>
        BreastLeft = 1,
        /// <summary>The right breast, as <see cref="BreastLeft"/>.</summary>
        BreastRight = 2,
        /// <summary>Decoration: links from it never hold anything.</summary>
        None = 3,
    }

    /// <summary>(2.7) The look of a link.</summary>
    public enum LinkKind { Chain = 0, Rope = 1, Leash = 2 }

    /// <summary>
    /// (2.7) A point a link (chain, rope, leash) can be hooked to - a ring on a collar, a cuff's D-ring, an eye in a placed post.
    /// Put them in <see cref="HubItem.Connectors"/> (or <see cref="Garment.Connectors"/>) before registering. FMF shows them while
    /// the item is worn (a wearable, a garment) or shown (each placed object of a placeable), highlights them in its link mode,
    /// simulates and draws the links, holds her back and saves them. The player hooks and unhooks links in FMF's Links tab.
    /// <code>
    /// Connectors = new[] { new Connector { Id = "ring", Label = () => "Collar ring", Bone = () => collarRingTransform } }
    /// </code>
    /// </summary>
    public sealed class Connector
    {
        /// <summary>Required. Unique within its item, e.g. <c>"ring"</c>, <c>"left"</c>. Saves keep it: never change it once released.</summary>
        public string Id;

        /// <summary>Recommended. The name FMF shows ("Collar ring"). Null: the item's name and <see cref="Id"/>.</summary>
        public Func<string> Label;

        /// <summary>Where it is on a wearable or garment: a transform that moves with it (a bone, your model's ring); null on a
        /// garment = its <see cref="Garment.BodyObject"/>. Return null while it cannot be used (the model is not built yet). Not
        /// used on a placeable: there <see cref="Offset"/> is in each placed object's <see cref="Placed.Root"/> coordinates.</summary>
        public Func<Transform> Bone;

        /// <summary>The point in <see cref="Bone"/>'s (a placeable: the placed root's) local coordinates (its scale applies).</summary>
        public Vector3 Offset = Vector3.zero;

        /// <summary>What a pull on it does (default <see cref="ConnectorPull.Body"/>). Ignored on placeables (the world end).</summary>
        public ConnectorPull Pull = ConnectorPull.Body;

        /// <summary>How many links it takes (default 1; a floor ring may take several).</summary>
        public int Capacity = 1;

        internal string Name(HubItem owner)
        {
            try { return Label?.Invoke() ?? ((owner?.Name ?? "") + " " + Id).Trim(); }
            catch (Exception) { return Id; }
        }
    }

    /// <summary>(2.7) One hooked link, as <see cref="Hub.Links"/> reports it. Ends are connector keys (<see cref="Hub.WornKey"/> ...).</summary>
    public sealed class LinkInfo
    {
        public string A, B;
        public string NameA, NameB;
        public LinkKind Kind;
        /// <summary>Metres.</summary>
        public float Length;
        /// <summary>One end is in the world (it holds her at a place).</summary>
        public bool ToWorld;
        /// <summary>How much it is held taut right now (metres the chain would need to be longer; 0 when slack).</summary>
        public float Stretch;
    }

    public static partial class Hub
    {
        /// <summary>(2.7) The key of a wearable's connector, for <see cref="Link"/>: <c>worn:&lt;wearable&gt;#&lt;connector&gt;</c>.</summary>
        public static string WornKey(Wearable w, string connectorId) => "worn:" + w?.Id + "#" + connectorId;

        /// <summary>(2.7) The key of a garment's connector (<see cref="Garment.Connectors"/>), or of a connector FMF knows on a game or
        /// pack item: <c>cloth:&lt;item id&gt;#&lt;connector&gt;</c>.</summary>
        public static string ClothKey(string itemId, string connectorId) => "cloth:" + itemId + "#" + connectorId;

        /// <summary>(2.7) The links hooked now (empty without FMF).</summary>
        public static IReadOnlyList<LinkInfo> Links => Backend.LinksFn?.Invoke() ?? (IReadOnlyList<LinkInfo>)Array.Empty<LinkInfo>();

        /// <summary>(2.7) Hook a link between two connectors (keys) - both must be there now (worn, shown), one on her body. Returns
        /// null when hooked, else why not. <paramref name="length"/> in metres (0.3 - 5, 10 cm steps).</summary>
        public static string Link(string a, string b, LinkKind kind = LinkKind.Chain, float length = 1f) =>
            Backend.LinkFn == null ? "FMF is not running" : Backend.LinkFn(a, b, kind, length, "mod");

        /// <summary>(2.7) Unhook the link between <paramref name="a"/> and <paramref name="b"/>; true if there was one.</summary>
        public static bool Unlink(string a, string b) => Backend.UnlinkFn != null && Backend.UnlinkFn(a, b, "mod");

        /// <summary>(2.7) Unhook every link at <paramref name="key"/>; how many.</summary>
        public static int UnlinkAll(string key) => Backend.UnlinkAllFn == null ? 0 : Backend.UnlinkAllFn(key, "mod");

        /// <summary>(2.7) Change a link's length (metres; clamped); false if there is no such link.</summary>
        public static bool SetLinkLength(string a, string b, float length) => Backend.SetLinkLengthFn != null && Backend.SetLinkLengthFn(a, b, length);

        /// <summary>(2.7) A link was hooked (true) or unhooked (false), with who did it: <c>player</c>, <c>mission</c>, <c>mod</c>,
        /// <c>gone</c> (an end disappeared: taken off, picked up, map changed), <c>moved</c> (the game moved her), <c>escapeKey</c>,
        /// <c>load</c>. Called on the main thread; must not throw.</summary>
        public static event Action<LinkInfo, bool, string> LinkChanged;

        internal static void RaiseLinkChanged(LinkInfo link, bool hooked, string by)
        {
            var handlers = LinkChanged;
            if (handlers == null) return;
            foreach (Action<LinkInfo, bool, string> h in handlers.GetInvocationList())
            {
                try { h(link, hooked, by); }
                catch (Exception e) { Backend.Fail("LinkChanged handler", e); }
            }
        }
    }
}
