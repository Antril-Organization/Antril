namespace Antril.Binding
{
    /// <summary>How messages say counts: real plurals ("1 argument", "2 arguments", "1 or 2 arguments"), never "(s)".</summary>
    internal static class Wording
    {
        /// <summary><paramref name="count"/> and the word, plural unless the count is one.</summary>
        public static string Count(int count, string word) => $"{count} {(count == 1 ? word : word + "s")}";

        /// <summary>Several counts joined by "or", the word plural unless the last count is one ("1 or 2 arguments").</summary>
        public static string Counts(IEnumerable<int> counts, string word)
        {
            var all = counts.Distinct().Order().ToList();
            return $"{string.Join(" or ", all)} {(all.Count > 0 && all[^1] == 1 ? word : word + "s")}";
        }
    }
}
