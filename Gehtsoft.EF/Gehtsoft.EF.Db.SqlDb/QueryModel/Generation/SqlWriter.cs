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
        private int mNextParameter;
        // The name each source, CTE or internal name of the command got (by the node: a node written twice, a
        // select joined twice, has one name), and every name given, so that two nodes never get the same one.
        private readonly Dictionary<object, string> mGiven = new Dictionary<object, string>();
        private readonly HashSet<string> mUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // The text on its own (standalone): the preferred names written for sources in no scope, which any other such
        // source of the same name shares (a text with no FROM, as the caller reads it; no command runs it).
        private HashSet<string> mLooseNames;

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

        // ---- the names the generator gives (Phase 9 step 3, decision 2) ----------------------------------
        //
        // A source is named by its preferred name, the one its builder gave it (entity0, entity1 … in the order the
        // builder added them), unless another node of the command has it already; otherwise, and for a source
        // without one, by its kind and the smallest number not taken: entityN, hierN, cteN. The names of the sources
        // of the statement compiled (its FROM) are reserved before anything is written, so they are the preferred
        // ones whatever is written first (a CTE, a subquery): the names a caller reads before the compile.

        /// <summary>
        /// Gives the sources of the statement's own FROM their preferred names before anything is written: the
        /// names of the outer statement do not depend on what its subqueries and CTEs are named.
        /// </summary>
        public void Reserve(SqlStatement statement)
        {
            SqlSelect select = statement as SqlSelect ?? (statement as SqlUnion)?.Parts[0].Query as SqlSelect;
            if (select == null)
                return;
            foreach (SqlFromItem item in select.From)
            {
                string preferred = item.Source.PreferredName;
                if (preferred != null && !mGiven.ContainsKey(item.Source) && mUsed.Add(preferred))
                    mGiven.Add(item.Source, preferred);
            }
        }

        // The name of a node: the one it got already, else its preferred one if free, else the kind numbered.
        private string NameFor(object node, string preferred, string kind)
        {
            if (mGiven.TryGetValue(node, out string name))
                return name;
            if (preferred == null || !mUsed.Add(preferred))
            {
                int number = 0;
                do
                {
                    name = kind + (number++).ToString(CultureInfo.InvariantCulture);
                }
                while (!mUsed.Add(name));
                preferred = name;
            }
            mGiven.Add(node, preferred);
            return preferred;
        }

        /// <summary>
        /// Remembers the names this command gave its sources, for <see cref="SqlSource.WrittenName"/>: a source of a query embedded
        /// in another is named by the command of the outer one, which its own builder does not see.
        /// </summary>
        public void RememberNames()
        {
            foreach (KeyValuePair<object, string> given in mGiven)
                if (given.Key is SqlSource source)
                    source.WrittenName = given.Value;
        }

        // The name of a source in no scope in a text on its own: its preferred name, shared with any other source in no
        // scope of that name, unless a source of the text has it; else a name of its kind.
        private string LooseName(SqlSource source)
        {
            if (mGiven.TryGetValue(source, out string name))
                return name;
            string preferred = source.PreferredName;
            if (preferred != null && (mLooseNames?.Contains(preferred) == true || mUsed.Add(preferred)))
            {
                (mLooseNames ?? (mLooseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase))).Add(preferred);
                return preferred;
            }
            return NameFor(source, null, KindOf(source));
        }

        // The kind of name a source gets when it has no name of its own: a hierarchy is "hier", every other "entity".
        private static string KindOf(SqlSource source) => source is SqlHierarchySource ? "hier" : "entity";

        /// <summary>Declares a source in the current scope and returns its alias (or <paramref name="fixedName"/>).</summary>
        public string Declare(SqlSource source, string fixedName = null)
        {
            string name = fixedName ?? NameFor(source, source.PreferredName, KindOf(source));
            DeclareName(source, name);
            return name;
        }

        /// <summary>Declares a CTE in the current scope and returns its name.</summary>
        public string Declare(SqlCte cte)
        {
            string name = NameFor(cte, null, "cte");
            DeclareName(cte, name);
            return name;
        }

        /// <summary>
        /// A name for something the generator itself introduces for a node (the CTE of a hierarchy, its step alias):
        /// the kind numbered, the same for the same node and slot each time the node is written.
        /// </summary>
        public string InternalName(string kind, object owner, int slot) => NameFor(Tuple.Create(owner, slot), null, kind);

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
                return LooseName(source);
            throw new SqlScopeException(
                $"The query refers to the table {source} ({source.PreferredName ?? "unnamed"}), which is not a table of the query or of a query that encloses it");
        }

        public string NameOf(SqlCte cte)
        {
            if (TryFind(cte, out string name))
                return name;
            throw new SqlScopeException("A CTE is not declared by an enclosing statement");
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
            else
            {
                do
                {
                    name = "qmp" + (mNextParameter++).ToString(CultureInfo.InvariantCulture);
                }
                while ((mCallerParameterNames != null && mCallerParameterNames.Contains(name)) ||
                       (Options.SharedValueNames != null && Options.SharedValueNames.ContainsValue(name)));
            }
            mValueNames.Add(value, name);
            if (Options.SharedValueNames != null)
                Options.SharedValueNames[value] = name;
            object bound = value.Value;
            if (bound != null && value.JsonEncoding != null)
                bound = Specifics.JsonEncodeValue(value.JsonEncoding.Value, bound);
            AddParameter(name, new CompiledParameter(name, value.ValueType, ParameterDirection.Input, true, bound));
            return Reference(name);
        }

        /// <summary>
        /// A parameter the caller binds: its name as given. The name is recorded in every compile, a text-only one
        /// too, so that a statement of a plan is given the caller's parameters it uses (Phase 9 step 5).
        /// </summary>
        public string NamedParameter(SqlParam param)
        {
            string name = param.Name;
            string prefix = Specifics.Generator.ParameterInQueryPrefix;
            if (!string.IsNullOrEmpty(prefix) && name.StartsWith(prefix, StringComparison.Ordinal))
                name = name.Substring(prefix.Length);
            if (mParameterNames == null || !mParameterNames.Contains(name))
                AddParameter(name, new CompiledParameter(name, param.ParamType, ParameterDirection.Input, false, null));
            return Reference(name);
        }

        private string Reference(string name) => Specifics.Generator.ParameterInQueryPrefix + name;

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
