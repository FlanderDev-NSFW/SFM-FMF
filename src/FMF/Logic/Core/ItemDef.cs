using System;
using System.Collections.Generic;
using RestraintHub;

namespace FMF.Logic.Core
{
    /// <summary>What an item is, for the tabs and the rules. Restraints and placeables come from restraint mods through the hub's API.</summary>
    public enum ItemKind { Clothing, Restraint, Placeable, Toy, Item, Prop }

    /// <summary>Where an item comes from: the game itself, an item pack (FMF or Cosplay Loader format), or a mod's code.</summary>
    public enum ItemSource { Game, Pack, Mod }

    /// <summary>A value of an item the player (and missions) may change, e.g. a spreader bar's width.</summary>
    public sealed class SettingDef
    {
        public string Name;
        public string Label;
        public string Unit = "";
        public float Min, Max, Step, Default;
    }

    /// <summary>
    /// One item, whatever its kind and source: the registry's entry. Plain data - the behaviour (drawing it, putting it on) stays
    /// with its source (the game, <c>Clothing</c>, the restraint mod). Ids are stable (<see cref="ItemId"/>): game parts
    /// <c>game/&lt;series&gt;/&lt;index&gt;</c>, packs <c>&lt;pack&gt;/&lt;item&gt;</c> (Cosplay Loader packs <c>cl/&lt;folder&gt;/&lt;model&gt;</c>),
    /// restraint mods <c>rh/&lt;hub id&gt;</c>.
    /// </summary>
    public sealed class ItemDef
    {
        public string Id;
        public ItemKind Kind;
        public ItemSource Source;
        /// <summary>The pack, mod or game series it comes from, for the "By set" view and the item's details.</summary>
        public string Set = "";
        public string Name;
        public string Description = "";
        public Slot Slot = Slot.None;
        /// <summary>The game's HiddenBodyPartsByCostumeType flags (<see cref="Coverage"/>); clothing only.</summary>
        public int Covers;
        /// <summary>The game's costume bonus that raises Detection risk by this many percent while worn (clothing only).</summary>
        public int StrangeBonus;
        /// <summary>Body parts a restraint holds (the hub's rule: two that hold the same part block each other).</summary>
        public BodyParts Holds;
        /// <summary>Price in RP, or 0 when it is not sold (owned from the start or found).</summary>
        public int Price;
        /// <summary>Rank needed to buy it, or 0.</summary>
        public int Rank;
        public IReadOnlyList<SettingDef> Settings = Array.Empty<SettingDef>();
        /// <summary>Points links can be hooked to while it is worn (packs' <c>connectors</c>, FMF's data for game items).</summary>
        public IReadOnlyList<ConnectorDef> Connectors = Array.Empty<ConnectorDef>();

        public override string ToString() => Id + " (" + Kind + ", " + Slot + ")";
    }

    /// <summary>A connector of a clothing item (docs/PackFormat.md "connectors"): on one of her bones (<see cref="Packs.HerSkeleton"/>),
    /// at an offset in that bone's local coordinates.</summary>
    public sealed class ConnectorDef
    {
        public string Id = "", Name = "", Bone = "";
        public float X, Y, Z;
        public Links.PullEffect Pull = Links.PullEffect.Body;
        public int Capacity = 1;
    }
}
