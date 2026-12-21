using System;
using System.Globalization;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The names a caller gives that the generator writes into the SQL as they are: the name of a result column and
    /// the name of a parameter (DESIGN.md §12). They are checked when the node is made, whatever the injection
    /// policy, so no text of the caller reaches the SQL through a name (Phase 9 step 5; until then the builders
    /// checked them for quotes and semicolons, under the policy).
    /// </summary>
    internal static class SqlNames
    {
        /// <summary>
        /// A name of a result column: a letter or an underscore, then letters, digits, underscores and dollar signs
        /// (the names OData makes, <c>Product$$$name</c>). Null or empty is no name.
        /// </summary>
        public static void CheckColumnName(string name, string parameterName)
        {
            if (!string.IsNullOrEmpty(name) && !IsName(name, 0))
                throw new ArgumentException($"The name of a result column must be an identifier: {name}", parameterName);
        }

        /// <summary>
        /// A name of a parameter: an identifier, with or without the prefix of a dialect (<c>@</c> or <c>:</c>).
        /// </summary>
        public static void CheckParameterName(string name, string parameterName)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A parameter needs a name", parameterName);
            int start = name[0] == '@' || name[0] == ':' ? 1 : 0;
            if (!IsName(name, start))
                throw new ArgumentException($"A parameter name must be an identifier: {name}", parameterName);
        }

        private static bool IsName(string name, int start)
        {
            if (start >= name.Length)
                return false;
            char first = name[start];
            if (!IsLetter(first) && first != '_')
                return false;
            for (int i = start + 1; i < name.Length; i++)
            {
                char c = name[i];
                if (!IsLetter(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.DecimalDigitNumber && c != '_' && c != '$')
                    return false;
            }
            return true;
        }

        // A letter of a word; not a modifier letter (U+02BC looks like an apostrophe and may become one when a server
        // converts the text to a narrow code page).
        private static bool IsLetter(char c)
        {
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                case UnicodeCategory.OtherLetter:
                    return true;
                default:
                    return false;
            }
        }
    }
}
