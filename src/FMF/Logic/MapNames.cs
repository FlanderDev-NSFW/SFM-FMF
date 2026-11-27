using System.Collections.Generic;
using System.Text;

namespace FMF.Logic
{
    /// <summary>
    /// Readable names for the game's maps (<c>StageType</c> names, docs/knowledge/api-notes/maps-and-travel.md): her apartment is
    /// "Apart", the hub outside "Residence". Unknown names are split at capitals ("TokyoStreet" -> "Tokyo Street").
    /// </summary>
    public static class MapNames
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["Apart"] = "Apartment",
            ["Residence"] = "Residential Area",
            ["Convenience"] = "Convenience Store",
            ["StationFront"] = "Station Front",
            ["ShoppingMall"] = "Shopping Mall",
            ["FashionShop"] = "Fashion Shop",
        };

        /// <summary>The maps players can visit, in the game's order of reaching them (for "Other maps").</summary>
        public static readonly IReadOnlyList<string> Order = new[] { "Apart", "Residence", "Park", "Convenience", "StationFront", "Mansion", "ShoppingMall", "FashionShop" };

        public static string Display(string stage)
        {
            if (string.IsNullOrEmpty(stage)) return "-";
            if (Names.TryGetValue(stage, out string n)) return n;
            var sb = new StringBuilder();
            for (int i = 0; i < stage.Length; i++)
            {
                if (i > 0 && char.IsUpper(stage[i]) && !char.IsUpper(stage[i - 1])) sb.Append(' ');
                sb.Append(stage[i]);
            }
            return sb.ToString();
        }
    }
}
