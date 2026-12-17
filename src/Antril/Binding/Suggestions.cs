namespace Antril.Binding
{
    /// <summary>
    /// "Did you mean…?": the declared name closest to one that was not found, when it is close enough to be a slip of the
    /// keyboard (another case, a letter more, less, changed or two swapped).
    /// </summary>
    internal static class Suggestions
    {
        /// <summary>
        /// The candidate closest to <paramref name="name"/>: the same letters in another case first, else the fewest edits
        /// (a swap of two letters is one), at most 1 for names of up to 4 letters, 2 up to 8 and 3 beyond. Null when none is
        /// that close; names the compiler makes (<c>$…</c>) are never offered.
        /// </summary>
        public static string? Closest(string name, IEnumerable<string> candidates)
        {
            int limit = name.Length <= 4 ? 1 : name.Length <= 8 ? 2 : 3;
            string? best = null;
            int bestDistance = int.MaxValue;
            foreach (string candidate in candidates.Distinct(StringComparer.Ordinal))
            {
                if (candidate.Length == 0 || candidate[0] == '$' || candidate == name || Math.Abs(candidate.Length - name.Length) > limit)
                    continue;
                // Another case only: as close as a name can be.
                int distance = string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase) ? 0 : Distance(name, candidate);
                if (distance <= limit && (distance < bestDistance || distance == bestDistance && string.CompareOrdinal(candidate, best) < 0))
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// The end of a message for a type name of another language that Antril writes otherwise (<c>int</c>: <c>i32</c>),
        /// or null.
        /// </summary>
        public static string? OtherLanguage(string name) => name switch
        {
            "int" or "Int32" => ": Antril writes `i32`",
            "uint" or "UInt32" => ": Antril writes `u32`",
            "long" or "Int64" => ": Antril writes `i64`",
            "ulong" or "UInt64" => ": Antril writes `u64`",
            "short" or "Int16" => ": Antril writes `i16`",
            "ushort" or "UInt16" => ": Antril writes `u16`",
            "byte" or "Byte" => ": Antril writes `u8`",
            "sbyte" or "SByte" => ": Antril writes `i8`",
            "float" or "Single" => ": Antril writes `f32`",
            "double" or "Double" => ": Antril writes `f64`",
            "boolean" or "Boolean" => ": Antril writes `bool`",
            "string" or "String" => ": Antril writes `str`",
            "object" or "Object" => ": Antril writes `any`",
            "usize" or "size_t" => ": Antril writes `uptr`",
            "isize" => ": Antril writes `iptr`",
            _ => null,
        };

        /// <summary>The end of a message that offers <paramref name="name"/>'s closest candidate, or nothing.</summary>
        /// <summary>The first suggestion that says something (empty when none does).</summary>
        public static string First(params string?[] suggestions) => suggestions.FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";

        public static string DidYouMean(string name, IEnumerable<string> candidates) =>
            Closest(name, candidates) is { } close ? $": did you mean `{close}`?" : "";

        /// <summary>Edits from one to the other: a letter added, removed or changed, or two next to each other swapped.</summary>
        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++)
                d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++)
                d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                    if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                        d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
            return d[a.Length, b.Length];
        }
    }
}
