using System;
using System.Collections.Generic;

namespace FMF.Logic.Packs
{
    /// <summary>The game's 21 costume series (<c>CosplayType</c> names, 2026-11-27) - what a pack item's "series" may name; the checker
    /// uses this list when no game is running (in game FMF reads the enum).</summary>
    public static class GameSeries
    {
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "GeneralHead", "GeneralUpperBody", "GeneralLeg", "GeneralGenital", "SuccubusCosplay", "TacticalMaid", "Ninja", "Cultist",
            "NekoFril", "Bunny", "LatexPonyGirl", "JumpSuit", "LzJailer", "Cow", "WildBeast", "SuitChic", "SuitLuxe", "Sweater", "Glossy",
            "SchoolHoodie", "SchoolGal",
        };

        public static readonly HashSet<string> Set = new HashSet<string>(Names);
    }
}
