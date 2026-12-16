using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The names that the query builders generate for table aliases and parameters.
    /// <para>
    /// A builder does not put a final alias such as [c]entity3[/c] into its text. It puts a placeholder
    /// such as [c]{__ef_entity1234}[/c], numbered by one counter shared by all builders, so the aliases of a query
    /// and of its subqueries never collide, even when the subqueries are built separately.
    /// </para>
    /// <para>
    /// When a query runs, [clink=Gehtsoft.EF.Db.SqlDb.SqlDbQuery]SqlDbQuery[/clink] replaces every placeholder of
    /// the complete text with a short name numbered by the order of first appearance: [c]entity0[/c],
    /// [c]entity1[/c], [c]leq0[/c] and so on. The same query therefore always sends the same text to the
    /// server, and the server can reuse its execution plan.
    /// </para>
    /// <para>
    /// The text of a builder, for example [c]AQueryBuilder.Query[/c], still contains the placeholders.
    /// Use [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryNames.Resolve.0]Resolve[/clink] to see the text that is
    /// sent to the server, for example to write it to a log. Resolve the complete text only: two fragments resolved
    /// separately can get the same names.
    /// </para>
    /// </summary>
    public static class QueryNames
    {
        private const string PlaceholderStart = "{__ef_";

        private static readonly Regex gPlaceholder = new Regex(@"\{__ef_([a-z]+)\d+\}", RegexOptions.CultureInvariant);

        private static int gCounter;

        /// <summary>
        /// Returns a new placeholder of the kind specified.
        /// <para>
        /// The kind is the name the placeholder resolves to, without the number, for example [c]entity[/c].
        /// It must consist of lowercase Latin letters only.
        /// </para>
        /// </summary>
        /// <param name="kind">The kind of the name.</param>
        /// <returns>The placeholder, for example [c]{__ef_entity1234}[/c].</returns>
        public static string Placeholder(string kind)
        {
            if (string.IsNullOrEmpty(kind))
                throw new ArgumentException("The kind must not be empty", nameof(kind));
            foreach (char c in kind)
                if (c < 'a' || c > 'z')
                    throw new ArgumentException("The kind must consist of lowercase Latin letters only", nameof(kind));

            int id = Interlocked.Increment(ref gCounter) & 0x7fff_ffff;
            return $"{PlaceholderStart}{kind}{id}}}";
        }

        /// <summary>
        /// Checks whether the text contains placeholders.
        /// </summary>
        /// <param name="text">The text to check.</param>
        /// <returns>True if the text contains at least one placeholder.</returns>
        public static bool HasPlaceholders(string text) => text != null && text.IndexOf(PlaceholderStart, StringComparison.Ordinal) >= 0;

        /// <summary>
        /// Replaces the placeholders of a complete query text with the names sent to the server.
        /// </summary>
        /// <param name="text">The complete text of the query.</param>
        /// <returns>The text with the placeholders replaced.</returns>
        public static string Resolve(string text) => new QueryNameResolver().Resolve(text);

        internal static string Replace(string text, MatchEvaluator evaluator) => gPlaceholder.Replace(text, evaluator);
    }

    /// <summary>
    /// Replaces the placeholders of one query with short names, consistently across the text, the parameters and the
    /// resultset columns of that query.
    /// <para>
    /// The first placeholder of each kind becomes [c]kind0[/c], the second one [c]kind1[/c] and so on. The same
    /// placeholder always gets the same name from the same resolver.
    /// </para>
    /// </summary>
    public sealed class QueryNameResolver
    {
        private readonly Dictionary<string, string> mNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> mNextNumber = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// Replaces the placeholders in the text.
        /// </summary>
        /// <param name="text">The text, a query, a parameter name or a column name.</param>
        /// <returns>The text with the placeholders replaced, or the text itself if it has no placeholders.</returns>
        public string Resolve(string text)
        {
            if (!QueryNames.HasPlaceholders(text))
                return text;
            return QueryNames.Replace(text, NameOf);
        }

        private string NameOf(Match match)
        {
            if (mNames.TryGetValue(match.Value, out string name))
                return name;

            string kind = match.Groups[1].Value;
            mNextNumber.TryGetValue(kind, out int number);
            mNextNumber[kind] = number + 1;
            name = kind + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            mNames[match.Value] = name;
            return name;
        }
    }
}
