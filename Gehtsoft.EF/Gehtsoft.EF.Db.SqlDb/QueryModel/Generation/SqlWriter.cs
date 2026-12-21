using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The state of one compilation: the text, the scopes of the sources (source → alias), the parameters and the
    /// result columns (DESIGN.md §9.1).
    /// </summary>
    internal sealed class SqlWriter
    {
        private readonly StringBuilder mText = new StringBuilder(256);

        // The names declared in the open scopes, innermost last, and where each scope starts in that list: a statement
        // has a few sources, so a list searched from the end is cheaper than a dictionary per scope.
        private readonly List<KeyValuePair<object, string>> mNames = new List<KeyValuePair<object, string>>();
        private readonly List<int> mScopeStarts = new List<int>();
        // made when first needed: most commands of the facades have few parameters and no diagnostics
        private List<CompiledParameter> mParameters;
        private HashSet<string> mParameterNames;
        // The name each value node got in this command: a node that is written twice is one parameter.
        // (by reference: two value nodes that are equal are still two values)
        private Dictionary<SqlValue, string> mValueNames;
        private readonly HashSet<string> mCallerParameterNames;
        private readonly bool mStandalone;
        private int mNextAlias, mNextCte, mNextParameter, mNextInternal;

        /// <param name="specifics">The dialect.</param>
        /// <param name="options">The options of the compile.</param>
        /// <param name="callerParameterNames">Names generated parameters must not take.</param>
        /// <param name="standalone">
        /// The text of an expression or of an embedded statement on its own (<see cref="SqlGenerator.ExpressionText"/>,
        /// <see cref="SqlGenerator.EmbeddedText"/>): a source out of scope is named, not an error.
        /// </param>
        public SqlWriter(SqlDbLanguageSpecifics specifics, SqlCompileOptions options, IEnumerable<string> callerParameterNames, bool standalone = false)
        {
            Specifics = specifics;
            Options = options;
            mStandalone = standalone;
            var callerNames = new HashSet<string>(callerParameterNames, StringComparer.OrdinalIgnoreCase);
            mCallerParameterNames = callerNames.Count == 0 ? null : callerNames;
        }

        public SqlDbLanguageSpecifics Specifics { get; }
        public SqlCompileOptions Options { get; }

        /// <summary>A column reference is written as the column name alone (the fields of an index inside DDL).</summary>
        public bool UnqualifiedColumns { get; set; }

        // The generator's visitor bound to this writer, made once per compilation.
        internal ISqlExprVisitor Visitor { get; set; }

        public IReadOnlyList<CompiledParameter> Parameters => (IReadOnlyList<CompiledParameter>)mParameters ?? Array.Empty<CompiledParameter>();
        // Nothing is reported any more: a source or a CTE out of scope throws (Phase 4, step 7).
        public IReadOnlyList<string> Diagnostics => Array.Empty<string>();

        // Adds a parameter unless one of the name is there.
        private void AddParameter(string name, CompiledParameter parameter)
        {
            if (mParameterNames == null)
            {
                mParameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                mParameters = new List<CompiledParameter>();
            }
            if (mParameterNames.Add(name))
                mParameters.Add(parameter);
        }

        // ---- text --------------------------------------------------------------------------------------

        public SqlWriter Append(string text)
        {
            mText.Append(text);
            return this;
        }

        public SqlWriter Append(char c)
        {
            mText.Append(c);
            return this;
        }

        public SqlWriter Append(int value)
        {
            mText.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public int Length => mText.Length;

        /// <summary>Renders into a separate buffer and returns the text (for leaves handed to the dialect as strings).</summary>
        public string Capture(Action render)
        {
            int start = mText.Length;
            render();
            string text = mText.ToString(start, mText.Length - start);
            mText.Length = start;
            return text;
        }

        public override string ToString() => mText.ToString();

        /// <summary>
        /// Text the command starts with, in front of the statement: the CTE a dialect moves to the top of the command
        /// (the MSSQL tree select). One prefix per command; a later one replaces an earlier one, as the MSSQL builder
        /// did with its WITH.
        /// </summary>
        public string Prefix { get; private set; }

        public void SetPrefix(string prefix) => Prefix = prefix;

        // ---- scopes and aliases ------------------------------------------------------------------------

        public void PushScope() => mScopeStarts.Add(mNames.Count);

        public void PopScope()
        {
            int start = mScopeStarts[mScopeStarts.Count - 1];
            mScopeStarts.RemoveAt(mScopeStarts.Count - 1);
            mNames.RemoveRange(start, mNames.Count - start);
        }

        // Declares a name in the innermost scope, replacing an earlier one of the same key in that scope.
        private void DeclareName(object key, string name)
        {
            int start = mScopeStarts[mScopeStarts.Count - 1];
            for (int i = start; i < mNames.Count; i++)
            {
                if (ReferenceEquals(mNames[i].Key, key))
                {
                    mNames[i] = new KeyValuePair<object, string>(key, name);
                    return;
                }
            }
            mNames.Add(new KeyValuePair<object, string>(key, name));
        }

        /// <summary>Declares a source in the current scope and returns its alias (or <paramref name="fixedName"/>).</summary>
        public string Declare(SqlSource source, string fixedName = null)
        {
            string name = fixedName ?? (Options.Naming == SqlNamingMode.Own
                ? "t" + (mNextAlias++).ToString(CultureInfo.InvariantCulture)
                : source.TransitionalName);
            DeclareName(source, name);
            return name;
        }

        /// <summary>Declares a CTE in the current scope and returns its name.</summary>
        public string Declare(SqlCte cte)
        {
            string name = Options.Naming == SqlNamingMode.Own
                ? "c" + (mNextCte++).ToString(CultureInfo.InvariantCulture)
                : cte.TransitionalName;
            DeclareName(cte, name);
            return name;
        }

        /// <summary>
        /// A name for something the generator itself introduces (the CTE of a hierarchy, its step alias): in
        /// transitional mode the name the model gives it.
        /// </summary>
        public string InternalName(string kind, string transitional) =>
            Options.Naming == SqlNamingMode.Own
                ? kind.Substring(0, 1) + (mNextInternal++).ToString(CultureInfo.InvariantCulture)
                : transitional;

        /// <summary>
        /// The alias of a source, looked up from the innermost scope out. A source that is in no enclosing scope is
        /// an error (Phase 4, step 7): the statement refers to a table of another query, or a correlated reference
        /// is used outside the subquery it belongs to.
        /// </summary>
        public string AliasOf(SqlSource source)
        {
            if (TryFind(source, out string name))
                return name;
            if (mStandalone)
                return Options.Naming == SqlNamingMode.Own ? Declare(source) : source.TransitionalName;
            throw new SqlScopeException(
                $"The query refers to the table {source} ({source.TransitionalName}), which is not a table of the query or of a query that encloses it");
        }

        public string NameOf(SqlCte cte)
        {
            if (TryFind(cte, out string name))
                return name;
            throw new SqlScopeException($"The CTE {cte.TransitionalName} is not declared by an enclosing statement");
        }

        private bool TryFind(object key, out string name)
        {
            for (int i = mNames.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(mNames[i].Key, key))
                {
                    name = mNames[i].Value;
                    return true;
                }
            }
            name = null;
            return false;
        }

        // ---- parameters --------------------------------------------------------------------------------

        /// <summary>A bound value: a new parameter, named by the generator.</summary>
        public string ValueParameter(SqlValue value)
        {
            if (mValueNames == null)
                mValueNames = new Dictionary<SqlValue, string>(NodeIdentity.Instance);
            else if (mValueNames.TryGetValue(value, out string known))
                return Reference(known);

            string name;
            if (Options.SharedValueNames != null && Options.SharedValueNames.TryGetValue(value, out string shared))
                name = shared;      // named by an earlier statement of the same command: the same parameter
            else if (Options.Naming == SqlNamingMode.Own)
            {
                do
                {
                    name = "qmp" + (mNextParameter++).ToString(CultureInfo.InvariantCulture);
                }
                while ((mCallerParameterNames != null && mCallerParameterNames.Contains(name)) ||
                       (Options.SharedValueNames != null && Options.SharedValueNames.ContainsValue(name)));
            }
            else
                name = QueryNames.Placeholder("qmp");
            mValueNames.Add(value, name);
            if (Options.SharedValueNames != null)
                Options.SharedValueNames[value] = name;
            object bound = value.Value;
            if (bound != null && value.JsonEncoding != null)
                bound = Specifics.JsonEncodeValue(value.JsonEncoding.Value, bound);
            AddParameter(name, new CompiledParameter(name, value.ValueType, ParameterDirection.Input, true, bound));
            return Reference(name);
        }

        /// <summary>A parameter the caller binds: its name as given.</summary>
        public string NamedParameter(SqlParam param)
        {
            string name = param.Name;
            string prefix = Specifics.ParameterInQueryPrefix;
            if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                name = name.Substring(prefix.Length);
            if (!Options.TextOnly && (mParameterNames == null || !mParameterNames.Contains(name)))
                AddParameter(name, new CompiledParameter(name, param.ParamType, ParameterDirection.Input, false, null));
            return Reference(name);
        }

        private string Reference(string name) => Specifics.ParameterInQueryPrefix + name;

        internal sealed class NodeIdentity : IEqualityComparer<SqlValue>
        {
            public static readonly NodeIdentity Instance = new NodeIdentity();

            public bool Equals(SqlValue x, SqlValue y) => ReferenceEquals(x, y);

            public int GetHashCode(SqlValue obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }

    /// <summary>
    /// A reference to a table (or a CTE) that is neither in the query nor in a query that encloses it (Phase 4, step 7).
    /// </summary>
    internal sealed class SqlScopeException : InvalidOperationException
    {
        public SqlScopeException(string message) : base(message)
        {
        }
    }
}
