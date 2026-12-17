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
        private readonly StringBuilder mText = new StringBuilder();
        private readonly List<Dictionary<object, string>> mScopes = new List<Dictionary<object, string>>();
        // made when first needed: most commands of the facades have few parameters and no diagnostics
        private List<CompiledParameter> mParameters;
        private HashSet<string> mParameterNames;
        private readonly HashSet<string> mCallerParameterNames;
        private List<string> mDiagnostics;
        private readonly bool mStandalone;
        private int mNextAlias, mNextCte, mNextParameter, mNextInternal;

        /// <param name="specifics">The dialect.</param>
        /// <param name="options">The options of the compile.</param>
        /// <param name="callerParameterNames">Names generated parameters must not take.</param>
        /// <param name="standalone">
        /// The text of an expression on its own (<see cref="SqlGenerator.ExpressionText"/>): sources are not declared,
        /// so a source out of scope is not a diagnostic.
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

        // The generator's visitor bound to this writer, made once per compilation.
        internal ISqlExprVisitor Visitor { get; set; }

        public IReadOnlyList<CompiledParameter> Parameters => (IReadOnlyList<CompiledParameter>)mParameters ?? Array.Empty<CompiledParameter>();
        public IReadOnlyList<string> Diagnostics => (IReadOnlyList<string>)mDiagnostics ?? Array.Empty<string>();

        private void Diagnostic(string text) => (mDiagnostics ?? (mDiagnostics = new List<string>())).Add(text);

        // Adds a parameter unless one of the name is there; false when it was there.
        private bool AddParameter(string name, CompiledParameter parameter)
        {
            if (mParameterNames == null)
            {
                mParameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                mParameters = new List<CompiledParameter>();
            }
            if (!mParameterNames.Add(name))
                return false;
            mParameters.Add(parameter);
            return true;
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
        /// Text the command starts with, in front of the statement: the CTE prefix of a subquery taken as text
        /// (Phase 2 plan, rule 4). One prefix per command; a later one replaces an earlier one, as the MSSQL builder
        /// did with its WITH.
        /// </summary>
        public string Prefix { get; private set; }

        public void SetPrefix(string prefix) => Prefix = prefix;

        // ---- scopes and aliases ------------------------------------------------------------------------

        public void PushScope() => mScopes.Add(new Dictionary<object, string>());

        public void PopScope() => mScopes.RemoveAt(mScopes.Count - 1);

        /// <summary>Declares a source in the current scope and returns its alias (or <paramref name="fixedName"/>).</summary>
        public string Declare(SqlSource source, string fixedName = null)
        {
            string name = fixedName ?? (Options.Naming == SqlNamingMode.Own
                ? "t" + (mNextAlias++).ToString(CultureInfo.InvariantCulture)
                : source.TransitionalName);
            mScopes[mScopes.Count - 1][source] = name;
            return name;
        }

        /// <summary>Declares a CTE in the current scope and returns its name.</summary>
        public string Declare(SqlCte cte)
        {
            string name = Options.Naming == SqlNamingMode.Own
                ? "c" + (mNextCte++).ToString(CultureInfo.InvariantCulture)
                : cte.TransitionalName;
            mScopes[mScopes.Count - 1][cte] = name;
            return name;
        }

        /// <summary>A name for something the generator itself introduces (the CTE of a hierarchy, its step alias).</summary>
        public string InternalName(string kind) =>
            Options.Naming == SqlNamingMode.Own
                ? kind.Substring(0, 1) + (mNextInternal++).ToString(CultureInfo.InvariantCulture)
                : QueryNames.Placeholder(kind);

        /// <summary>
        /// The alias of a source, looked up from the innermost scope out. A source that is in no enclosing scope is
        /// recorded as a diagnostic (an error from Phase 2, step 5) and named by its transitional name.
        /// </summary>
        public string AliasOf(SqlSource source)
        {
            if (TryFind(source, out string name))
                return name;
            if (mStandalone)
                return Options.Naming == SqlNamingMode.Own ? Declare(source) : source.TransitionalName;
            Diagnostic($"The source {source} ({source.TransitionalName}) is not in the scope of the statement that refers to it");
            return source.TransitionalName;
        }

        public string NameOf(SqlCte cte)
        {
            if (TryFind(cte, out string name))
                return name;
            Diagnostic($"The CTE {cte.TransitionalName} is not declared by an enclosing statement");
            return cte.TransitionalName;
        }

        private bool TryFind(object key, out string name)
        {
            for (int i = mScopes.Count - 1; i >= 0; i--)
                if (mScopes[i].TryGetValue(key, out name))
                    return true;
            name = null;
            return false;
        }

        // ---- parameters --------------------------------------------------------------------------------

        /// <summary>A bound value: a new parameter, named by the generator.</summary>
        public string ValueParameter(SqlValue value)
        {
            string name;
            if (Options.Naming == SqlNamingMode.Own)
            {
                do
                {
                    name = "qmp" + (mNextParameter++).ToString(CultureInfo.InvariantCulture);
                }
                while (mCallerParameterNames != null && mCallerParameterNames.Contains(name));
            }
            else
                name = QueryNames.Placeholder("qmp");
            AddParameter(name, new CompiledParameter(name, value.ValueType, ParameterDirection.Input, true, value.Value));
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
    }
}
