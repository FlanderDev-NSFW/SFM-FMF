using System;
using System.Collections.Generic;
using FMF.Logic;
using FMF.Logic.Core;
using RestraintHub;

namespace FMF.Clothing
{
    /// <summary>
    /// Garments code mods registered through the API (<see cref="Hub.Register(Garment)"/>, 2.6) become FMF clothing items, right
    /// before the records are added (<see cref="CostumeRecords.TryAdd"/>); then the API takes no more. A garment's
    /// <see cref="Garment.Shown"/> is its body object's state, <see cref="Garment.BodyObject"/> is set when FMF first builds it.
    /// </summary>
    internal static class ApiGarments
    {
        public static string Status = "none";
        private static readonly Dictionary<Garment, ClothingItem> _items = new Dictionary<Garment, ClothingItem>();

        public static void Connect() => Backend.GarmentShownFn = g => _items.TryGetValue(g, out var item) && BodyObjects.Shown(item);

        public static void Take()
        {
            Backend.GarmentsClosed = true;
            var taken = new List<string>();
            foreach (var g in Hub.Garments)
            {
                if (g.Taken) continue;
                g.Taken = true;
                try
                {
                    var unknown = new List<string>();
                    int covers = Coverage.Parse(g.Covers, unknown);
                    var slot = Slot.None;
                    if (!string.IsNullOrEmpty(g.Slot) && !Slots.TryParse(g.Slot, out slot)) unknown.Add("slot " + g.Slot);
                    var garment = g;
                    var item = new ClothingItem
                    {
                        Id = g.Id,
                        Series = g.Series,
                        Name = g.Name,
                        Description = g.Description ?? "",
                        Slot = slot,
                        Set = g.Set,
                        Covers = covers,
                        Price = Math.Max(0, g.Price),
                        Rank = Math.Max(0, g.Rank),
                        StrangeBonus = g.StrangeBonus,
                        RpBonus = g.RpBonus,
                        DokidokiBonus = g.DokidokiBonus,
                        HeelSize = Math.Max(0f, g.HeelSize),
                        HeelShape = g.HeelShape > 0f ? g.HeelShape : 1f,
                        Build = bodyObject =>
                        {
                            garment.BodyObject = bodyObject;
                            garment.Build?.Invoke(bodyObject);
                            return null;
                        },
                    };
                    CostumeRecords.Register(item);
                    _items[g] = item;
                    taken.Add(g.Id);
                    if (unknown.Count > 0)
                        Plugin.Logger.LogWarning("[SFM-ACCEPT] garment " + g.Id + ": unknown " + string.Join(", ", unknown) + " (ignored)");
                }
                catch (Exception e) { Plugin.Logger.LogWarning("[SFM-ACCEPT] garment " + g.Id + " not added: " + e.Message); }
            }
            if (taken.Count > 0) Status = taken.Count + " garments: " + string.Join(", ", taken);
        }
    }
}
