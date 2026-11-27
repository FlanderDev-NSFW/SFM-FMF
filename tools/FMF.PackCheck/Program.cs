using System;
using System.IO;
using System.Linq;
using FMF.Logic.Core;
using FMF.Logic.Packs;

namespace FMF.PackCheck
{
    /// <summary>
    /// fmf-pack-check &lt;pack folder&gt;... : reads each FMF item pack as FMF does in game and prints every problem (file, field, what is
    /// wrong) and what would load. A folder without pack.json but with pack folders inside is checked pack by pack. Exit code 1
    /// when any pack has an error.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.WriteLine("usage: fmf-pack-check <pack folder>...   (a folder of packs works too)");
                return 2;
            }
            bool anyError = false;
            foreach (string arg in args)
            {
                string dir = Path.GetFullPath(arg);
                if (!Directory.Exists(dir)) { Console.WriteLine(dir + ": not a folder"); anyError = true; continue; }
                var packs = File.Exists(Path.Combine(dir, "pack.json")) ? new[] { dir } : Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "pack.json"))).ToArray();
                if (packs.Length == 0) { Console.WriteLine(dir + ": no pack.json here or in its folders"); anyError = true; continue; }
                foreach (string p in packs) anyError |= Check(p);
            }
            return anyError ? 1 : 0;
        }

        private static bool Check(string dir)
        {
            var pack = PackFormat.Read(dir, File.Exists, File.ReadAllBytes,
                d => Directory.Exists(d) ? Directory.GetFiles(d, "*.json") : Array.Empty<string>(), GameSeries.Set, HerSkeleton.Set);
            Console.WriteLine();
            Console.WriteLine("== " + (pack.Id ?? Path.GetFileName(dir)) + (pack.Name != null && pack.Name != pack.Id ? " (" + pack.Name + ")" : "") +
                              (pack.Version.Length > 0 ? " " + pack.Version : "") + "  -  " + dir);
            foreach (var item in pack.Items)
                Console.WriteLine("  ok     " + item.Def.Id + "  \"" + item.Def.Name + "\"  " + Slots.Name(item.Def.Slot) + (item.SlotGuessed ? " (guessed)" : "") +
                                  ", series " + item.Series + (item.Def.Price > 0 ? ", " + item.Def.Price + " RP rank " + item.Def.Rank : ""));
            Console.Write(PackFormat.Report(pack).Replace("\n", "\n  ").Insert(0, pack.Problems.Count > 0 ? "  " : ""));
            int errors = pack.Problems.Count(p => p.Severity == Severity.Error), warnings = pack.Problems.Count - errors;
            Console.WriteLine((pack.Problems.Count > 0 ? "" : "  ") + pack.Items.Count + " items load; " + errors + " errors, " + warnings + " warnings");
            return pack.HasErrors;
        }
    }
}
