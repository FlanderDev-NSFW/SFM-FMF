using System;
using System.Collections.Generic;
using System.Linq;

namespace FMF.Logic.Core
{
    /// <summary>
    /// What changed between two snapshots of the equipped clothing (the missions' <c>FMF_OnEquip</c> / <c>FMF_OnUnequip</c>):
    /// ids now equipped that were not, and ids no longer equipped, each in a stable order; ids compare ignoring case.
    /// </summary>
    public static class WornDiff
    {
        public static (List<string> Equipped, List<string> Unequipped) Changes(IEnumerable<string> before, IEnumerable<string> now)
        {
            var was = new HashSet<string>(before ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var isNow = new HashSet<string>(now ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var on = isNow.Where(id => !was.Contains(id)).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
            var off = was.Where(id => !isNow.Contains(id)).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
            return (on, off);
        }
    }
}
