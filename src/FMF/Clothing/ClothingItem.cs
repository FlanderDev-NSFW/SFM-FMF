using System;
using ExposureUnnoticed2.Master.Cosplay;
using UnityEngine;

namespace FMF.Clothing
{
    /// <summary>
    /// A piece of clothing or an accessory that FMF adds to one of the game's costume series. The definition (id, series, what it
    /// covers, bonuses, how it looks) is FMF's; the record the game sees is made at runtime (<see cref="CostumeRecords"/>) and
    /// never saved.
    /// </summary>
    internal sealed class ClothingItem
    {
        public string Id;
        public CosplayType Series;
        public string Name;
        public string Description = "";
        /// <summary>Where it sits; None = guessed (from the model's skin weights for pack outfits).</summary>
        public Logic.Core.Slot Slot = Logic.Core.Slot.None;
        /// <summary>The pack or set it belongs to (shown in "By set"); null = its id's pack part.</summary>
        public string Set;
        /// <summary>Price in RP (0 = not sold) and the rank needed to buy it.</summary>
        public int Price, Rank;
        /// <summary>The game's HiddenBodyPartsByCostumeType flags (<see cref="Logic.Coverage"/>).</summary>
        public int Covers;
        public int StrangeBonus;
        public int RpBonus;
        public int DokidokiBonus;
        /// <summary>Shoes: the heel's height (m), the game's RCosplayParts.HeelSize; 0 = flat.</summary>
        public float HeelSize;
        /// <summary>Shoes: the game's RCosplayParts.HeelToeShapeScale (her foot's heel blend shape / 100); 1 = the game's heels.</summary>
        public float HeelShape = 1f;
        /// <summary>Points links can be hooked to while it is worn (a pack's <c>connectors</c>).</summary>
        public System.Collections.Generic.IReadOnlyList<Logic.Core.ConnectorDef> Connectors = Array.Empty<Logic.Core.ConnectorDef>();
        /// <summary>Builds what is drawn, under the item's body object (which the game switches on while worn); returns its root.</summary>
        public Func<Transform, GameObject> Build;

        // set by CostumeRecords
        internal RCosplayParts Record;
        internal int RuntimeId = -1;
        internal int Uid = int.MinValue;
        internal string NameKey => "fmf_name_" + Id;
        internal string DescriptionKey => "fmf_desc_" + Id;
        internal bool Added => RuntimeId >= 0;
    }
}
