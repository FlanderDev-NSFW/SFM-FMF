namespace FMF.Logic.Core
{
    /// <summary>
    /// The game's coat rule for putting clothes on, as its costume menu applies it (observed 2026-11-27, second copy, Suit A on the
    /// first save): an item that covers something (<c>HiddenPartsType</c> != 0) goes on only when no coat of hers lies dropped in
    /// her area (<c>DroppedItemManager.GetDropClothesInSameArea()</c> null - she wears it), or she stands within <see cref="Reach"/>
    /// of it (0.98 m equipped, 1.0 m refused; the coat's interact trigger is smaller, ~0.55 m, and does not count). Items that
    /// cover nothing, and taking anything off, are always allowed.
    /// </summary>
    public static class CoatRule
    {
        public const float Reach = 1f;

        public static bool MayPutOn(int covers, bool coatDroppedHere, float distanceToCoat) =>
            covers == 0 || !coatDroppedHere || distanceToCoat < Reach;
    }
}
