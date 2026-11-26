using System;

namespace FMF.Logic
{
    /// <summary>
    /// Stable item ids: "&lt;pack&gt;/&lt;item&gt;" (more '/'-separated parts allowed, e.g. "cl/PetCollar/PetCollar" for a Cosplay
    /// Loader outfit). They are what FMF saves and what cards refer to, so they never depend on install order or game numbers.
    /// Compared case-insensitively; stored as written. Verified: L1.
    /// </summary>
    public static class ItemId
    {
        public static bool IsValid(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Trim() != id) return false;
            string[] parts = id.Split('/');
            if (parts.Length < 2) return false;
            foreach (string part in parts)
            {
                if (part.Length == 0 || part.Trim() != part) return false;
                foreach (char c in part)
                    if (char.IsControl(c) || c == '|' || c == '\\') return false;
            }
            return true;
        }

        public static string Require(string id)
        {
            if (!IsValid(id)) throw new ArgumentException("Not a valid FMF item id (\"<pack>/<item>\"): \"" + id + "\"", nameof(id));
            return id;
        }

        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>The pack part ("pack" of "pack/item").</summary>
        public static string Pack(string id) => id.Substring(0, id.IndexOf('/'));
    }
}
