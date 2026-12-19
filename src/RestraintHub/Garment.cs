using System;
using System.Collections.Generic;
using ExposureUnnoticed2.Master.Cosplay;
using UnityEngine;

namespace RestraintHub
{
    /// <summary>
    /// (2.6) A piece of clothing a code mod adds to FMF's Wardrobe: the game sees it as a costume part of <see cref="Series"/> (its
    /// costume menu, the equip motion, the Online Shop when it has a <see cref="Price"/>, coverage and bonuses), FMF saves what she
    /// wears by <see cref="Id"/>. Hand it to <see cref="Hub.Register(Garment)"/> once from the plugin's <c>Load</c> and keep it: what
    /// is drawn is the mod's, under <see cref="BodyObject"/>, which the game switches on while she wears it.
    /// <code>
    /// var top = new Garment { Id = "dairycow/top", Name = "Milk-cap top", Series = CosplayType.Cow, Slot = "Top", Covers = new[] { "chest" } };
    /// Hub.Register(top);
    /// // every frame: if (top.Shown) draw it, else hide it
    /// </code>
    /// </summary>
    public sealed class Garment
    {
        /// <summary>Required. Stable id <c>"&lt;pack&gt;/&lt;item&gt;"</c> (compared without case; never change it once released: saves
        /// keep it).</summary>
        public string Id;

        /// <summary>Required. The name in the costume menu and the Wardrobe.</summary>
        public string Name;

        /// <summary>Optional. The text under the name in the costume menu.</summary>
        public string Description = "";

        /// <summary>Optional. The set it belongs to ("By set" in the Wardrobe); null = the pack part of <see cref="Id"/>.</summary>
        public string Set;

        /// <summary>The game's costume series it is added to (its tab in the game's costume menu).</summary>
        public CosplayType Series = CosplayType.GeneralUpperBody;

        /// <summary>Optional. Where it sits (the Wardrobe's category): Head, Face, Neck, Top, Bottom, Underwear, Arms &amp; hands, Legs,
        /// Feet, Piercings &amp; body, Accessories. Null or unknown: Other.</summary>
        public string Slot;

        /// <summary>Optional. What it covers for the game (others see less of her): chest, hip, crotch, back, hipcrouch, everything.
        /// The game refuses an item that covers something away from her dropped coat, as its own clothes.</summary>
        public string[] Covers;

        /// <summary>Optional. Price in RP (0 = free, always owned; else bought in the PC Online Shop) and the rank needed to buy it.</summary>
        public int Price, Rank;

        /// <summary>Optional. The bonuses the game adds while it is worn, as on its own parts.</summary>
        public int StrangeBonus, RpBonus, DokidokiBonus;

        /// <summary>Optional. Shoes: the heel's height in metres, as the game's own shoes (Stiletto Heels 0.09, Heels 0.04): while
        /// she wears it the game lifts her by it and stretches her feet (and her stockings' feet) into the heel. Above 0 the item is
        /// filed as shoes (the game's costume category; only shoes lift her). 0 = flat.</summary>
        public float HeelSize;

        /// <summary>Optional. Shoes: how far her feet are shaped into the heel, the game's <c>HeelToeShapeScale</c> (the weight of her
        /// foot's heel blend shape, x 100): 1 = the game's own heels; above 1 steeper (3: a high stiletto without a platform, her
        /// toes then want laying flat). Only with <see cref="HeelSize"/> above 0.</summary>
        public float HeelShape = 1f;

        /// <summary>Optional. Called the first time the game shows <see cref="BodyObject"/> for an avatar (she put it on, or loaded
        /// wearing it), with that object: build what is drawn under it, and it shows and hides with the item. Must not throw.</summary>
        public Action<Transform> Build;

        /// <summary>(2.7) Optional. Points links can be hooked to while she wears it (<see cref="Connector"/>; <c>Bone</c> null = the
        /// <see cref="BodyObject"/>). Keys: <see cref="Hub.ClothKey"/> with <see cref="Id"/>.</summary>
        public IReadOnlyList<Connector> Connectors;

        /// <summary>The item's object under her avatar (<c>CosplayParent/&lt;series&gt;/FMF &lt;id&gt;</c>), from the first time it was
        /// shown; null before. A new avatar (a new stage) gets a new one.</summary>
        public Transform BodyObject { get; internal set; }

        /// <summary>She wears it now: the game shows its body object. Cheap; false without FMF.</summary>
        public bool Shown => Backend.GarmentShown(this);

        internal bool Taken; // FMF made its record
    }

    public static partial class Hub
    {
        internal static readonly List<Garment> Garments = new List<Garment>();

        /// <summary>(2.6) Register a garment for FMF's Wardrobe (once, from the plugin's <c>Load</c>: FMF adds the records when the
        /// title screen is up). Logs <c>[SFM-ACCEPT] register: &lt;Id&gt;</c>; problems FMF finds then (an unknown slot or coverage
        /// name) are logged with the id.</summary>
        /// <exception cref="ArgumentException">no <see cref="Garment.Id"/> or <see cref="Garment.Name"/>, the id is not
        /// <c>"pack/item"</c>, or already registered.</exception>
        /// <exception cref="InvalidOperationException">too late: FMF has already added its records.</exception>
        public static void Register(Garment g)
        {
            if (g == null || string.IsNullOrWhiteSpace(g.Id) || g.Id.IndexOf('/') <= 0 || g.Id.EndsWith("/", StringComparison.Ordinal))
                throw new ArgumentException("a garment needs an Id \"pack/item\"");
            if (string.IsNullOrWhiteSpace(g.Name)) throw new ArgumentException("garment " + g.Id + " needs a Name");
            foreach (var other in Garments)
                if (string.Equals(other.Id, g.Id, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("garment id " + g.Id + " is already registered");
            if (Backend.GarmentsClosed) throw new InvalidOperationException("garment " + g.Id + " registered too late: register it from Load");
            Garments.Add(g);
            Plugin.Logger.LogInfo("[SFM-ACCEPT] register: " + g.Id + " (garment, " + g.Series + (g.Slot == null ? "" : ", " + g.Slot) + ")");
        }

        /// <summary>(2.6) The registered garments, in registration order.</summary>
        public static IReadOnlyList<Garment> RegisteredGarments => Garments;
    }
}
