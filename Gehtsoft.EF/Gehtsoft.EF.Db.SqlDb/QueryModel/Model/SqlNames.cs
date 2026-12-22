using System;
using System.Globalization;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The names a caller gives that the generator writes into the SQL as they are: the name of a result column, of a
    /// parameter and of a function (DESIGN.md §12). They are checked when the node is made, whatever the injection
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
            if (!string.IsNullOrEmpty(name) && !IsName(name))
                throw new ArgumentException($"The name of a result column must be an identifier: {name}", parameterName);
        }

        /// <summary>
        /// The name of a parameter without the prefix of a dialect (<c>@</c> or <c>:</c>), which the caller may write or
        /// not; the rest must be an identifier. The prefix is dropped whatever the dialect is, so that a parameter has one
        /// name in the model and the generator adds the prefix of its own dialect.
        /// </summary>
        public static string ParameterName(string name, string parameterName)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A parameter needs a name", parameterName);
            string bare = name[0] == '@' || name[0] == ':' ? name.Substring(1) : name;
            if (!IsName(bare))
                throw new ArgumentException($"A parameter name must be an identifier: {name}", parameterName);
            return bare;
        }

        /// <summary>
        /// A name of a function: an identifier, alone or after the name of a schema and a dot.
        /// </summary>
        public static void CheckFunctionName(string name, string parameterName)
        {
            string[] parts = (name ?? "").Split('.');
            if (parts.Length > 2 || !Array.TrueForAll(parts, IsName))
                throw new ArgumentException($"A function name must be an identifier: {name}", parameterName);
        }

        private static bool IsName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            char first = name[0];
            if (!IsLetter(first) && first != '_')
                return false;
            for (int i = 1; i < name.Length; i++)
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
