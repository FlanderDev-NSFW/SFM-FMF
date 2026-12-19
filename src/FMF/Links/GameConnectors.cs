using System;
using System.Collections.Generic;
using FMF.Logic.Core;
using FMF.Logic.Links;

namespace FMF.Links
{
    /// <summary>
    /// Connectors FMF adds to the game's own clothes (the user, 2026-12-19): collars and chokers get a ring at their front. The
    /// points were measured on the parts' meshes (baked in her pose; docs/knowledge/api-notes/links.md) and are kept in the Neck
    /// bone's local coordinates, so they follow her neck and its size per save.
    /// </summary>
    internal static class GameConnectors
    {
        private static readonly Dictionary<string, ConnectorDef[]> Table = new Dictionary<string, ConnectorDef[]>(StringComparer.OrdinalIgnoreCase);

        // Measured 2026-12-19 (LinkDebug.Front: the part's front-most vertex at its middle height, 8 mm out, in the Neck bone's
        // coordinates - its scale 1.29 is why they look small; x set to 0, her middle).
        static GameConnectors()
        {
            Neck("game/GeneralUpperBody/0", "Collar ring", 0.032f, 0.047f);           // kubiwa (mesh not readable: its bounds)
            Neck("game/GeneralUpperBody/2", "Collar tag", 0.011f, 0.065f);            // the name tag at the front
            Neck("game/Cow/1", "Bell collar", 0.013f, 0.030f);                         // above the bell
            Neck("game/LatexPonyGirl/3", "Pony collar", -0.050f, 0.104f);              // the tall posture collar's front
            Neck("game/SuitLuxe/0", "Choker", 0.010f, 0.032f);
            Neck("game/TacticalMaid/0", "Choker", 0.004f, 0.034f);
            Nipples("game/GeneralUpperBody/19", "nipple piercing");
            Nipples("game/GeneralUpperBody/18", "cross piercing");
        }

        public static IReadOnlyList<ConnectorDef> For(ItemDef item) =>
            item != null && item.Source == ItemSource.Game && Table.TryGetValue(item.Id, out var defs) ? defs : Array.Empty<ConnectorDef>();

        private static void Neck(string id, string name, float y, float z) =>
            Table[id] = new[] { new ConnectorDef { Id = "ring", Name = name, Bone = "Neck", X = 0f, Y = y, Z = z, Pull = PullEffect.Body, Capacity = 2 } };

        /// <summary>The game's nipple piercings: a point at each (the game's piercing point), pulling that breast.</summary>
        private static void Nipples(string id, string name) => Table[id] = new[]
        {
            new ConnectorDef { Id = "left", Name = "Left " + name, Bone = "Nipple_L", Pull = PullEffect.BreastLeft, Capacity = 1 },
            new ConnectorDef { Id = "right", Name = "Right " + name, Bone = "Nipple_R", Pull = PullEffect.BreastRight, Capacity = 1 },
        };
    }
}
