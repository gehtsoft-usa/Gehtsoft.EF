using System;
using System.Collections.Generic;
using System.Data;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>How the generator names sources and generated parameters (Phase 1 plan, step 3).</summary>
    internal enum SqlNamingMode
    {
        /// <summary>
        /// Phases 2–8: a source is named by its transitional name and a bound value by a new name placeholder, both
        /// resolved by <see cref="SqlDbQuery"/> like every other placeholder.
        /// </summary>
        Transitional,

        /// <summary>From Phase 9: t0, t1, … for sources and qmp0, qmp1, … for bound values, per command.</summary>
        Own,
    }

    internal sealed class SqlCompileOptions
    {
        public static readonly SqlCompileOptions Default = new SqlCompileOptions();

        /// <summary>
        /// How the facades of Phase 2 compile: transitional names, booleans not normalised (nothing would bind the
        /// values), no freezing. Shared: never change it.
        /// </summary>
        public static readonly SqlCompileOptions Facade = new SqlCompileOptions { NormalizeBooleans = false, BuilderLayout = true, TextOnly = true };

        /// <summary>
        /// How the facades compile when an entity query executes the command (Phase 4): as <see cref="Facade"/>, with
        /// the result columns described. Shared: never change it.
        /// </summary>
        public static readonly SqlCompileOptions Entity = new SqlCompileOptions { NormalizeBooleans = false, BuilderLayout = true };

        public SqlNamingMode Naming { get; set; } = SqlNamingMode.Transitional;

        /// <summary>
        /// Freeze the statement when it is compiled, so that a later change throws. Off until Phase 4
        /// (PLAN.md §1.3): today the builders render again after a change.
        /// </summary>
        public bool Freeze { get; set; }

        /// <summary>
        /// Apply the boolean normalisation (DESIGN.md §9.2). The facades of Phase 2 turn it off: it binds values, and
        /// a command compiled to text has no way to carry them (Phase 2 plan, §2).
        /// </summary>
        public bool NormalizeBooleans { get; set; } = true;

        /// <summary>
        /// TRANSITIONAL: lay out UPDATE and INSERT the way the builders did (<c>SET column=value</c>,
        /// <c>INSERT INTO t ( a, b) VALUES (x, y ) </c>); existing tests compare that text (Phase 2, steps 3 and 5).
        /// Off: <c>column = value</c>, <c>(a, b) VALUES (x, y)</c>.
        /// </summary>
        public bool BuilderLayout { get; set; }

        /// <summary>The caller reads only the text (the facades of Phase 2): the result columns are not described.</summary>
        public bool TextOnly { get; set; }

        /// <summary>
        /// The names given to the value nodes by the compiles that share it: the statements of one command compiled
        /// one by one (<c>MultiSqlQueryBuilder</c>), so a value written in two of them is one parameter. Null: each
        /// compile names its values alone.
        /// </summary>
        public Dictionary<SqlValue, string> SharedValueNames { get; set; }

        /// <summary>These options, with the value names shared with other compiles.</summary>
        public SqlCompileOptions SharingValueNames(Dictionary<SqlValue, string> names) => new SqlCompileOptions
        {
            Naming = Naming,
            Freeze = Freeze,
            NormalizeBooleans = NormalizeBooleans,
            BuilderLayout = BuilderLayout,
            TextOnly = TextOnly,
            SharedValueNames = names,
        };
    }

    internal enum SqlCommandKind
    {
        Select,
        Insert,
        Update,
        Delete,
        Batch,
        Ddl,
    }

    internal enum SqlGeneratedKeyStyle
    {
        None,
        FirstResultset,
        OutputParameter,
    }

    internal sealed class CompiledParameter
    {
        public CompiledParameter(string name, DbType? dbType, ParameterDirection direction, bool hasValue, object value)
        {
            Name = name;
            DbType = dbType;
            Direction = direction;
            HasValue = hasValue;
            Value = value;
        }

        /// <summary>The name as it is bound, without the prefix; it may be a name placeholder.</summary>
        public string Name { get; }

        public DbType? DbType { get; }
        public ParameterDirection Direction { get; }

        /// <summary>True for a parameter that came from a <see cref="SqlValue"/>: bound by whoever runs the command.</summary>
        public bool HasValue { get; }

        public object Value { get; }
    }

    internal sealed class CompiledResultColumn
    {
        public CompiledResultColumn(int ordinal, string name, DbType dbType, ISqlResultDecoder decoder, SqlResultColumn root)
        {
            Ordinal = ordinal;
            Name = name;
            DbType = dbType;
            Decoder = decoder;
            Root = root;
        }

        public int Ordinal { get; }

        /// <summary>The name the column has in the result (explicit, the column's own, or generated).</summary>
        public string Name { get; }

        public DbType DbType { get; }
        public ISqlResultDecoder Decoder { get; }

        /// <summary>The column of the first statement; null for a column a pass added.</summary>
        public SqlResultColumn Root { get; }
    }

    /// <summary>The result of compiling one statement (DESIGN.md §6).</summary>
    internal sealed class CompiledCommand
    {
        public CompiledCommand(string text, SqlCommandKind kind, IReadOnlyList<CompiledParameter> parameters,
                               IReadOnlyList<CompiledResultColumn> resultColumns, SqlGeneratedKeyStyle generatedKey,
                               string generatedKeyParameter, IReadOnlyList<string> diagnostics, string prefix = null)
        {
            Body = text ?? throw new ArgumentNullException(nameof(text));
            Prefix = prefix;
            Text = prefix == null ? text : prefix + text;
            Kind = kind;
            Parameters = parameters;
            ResultColumns = resultColumns;
            GeneratedKey = generatedKey;
            GeneratedKeyParameter = generatedKeyParameter;
            Diagnostics = diagnostics;
        }

        /// <summary>The whole command: <see cref="Prefix"/> followed by <see cref="Body"/>.</summary>
        public string Text { get; }

        /// <summary>
        /// Text in front of the statement (a CTE the dialect moves to the top of the command), or null. An outer
        /// statement that takes this command as a text subquery takes the prefix as its own (Phase 2 plan, rule 4).
        /// </summary>
        public string Prefix { get; }

        /// <summary>The statement without <see cref="Prefix"/>.</summary>
        public string Body { get; }

        public SqlCommandKind Kind { get; }
        public IReadOnlyList<CompiledParameter> Parameters { get; }
        public IReadOnlyList<CompiledResultColumn> ResultColumns { get; }
        public SqlGeneratedKeyStyle GeneratedKey { get; }
        public string GeneratedKeyParameter { get; }

        /// <summary>
        /// Problems found while compiling that do not stop it; none since Phase 4, step 7 (a reference to a source
        /// out of scope throws). To go with the transitional text in Phase 9.
        /// </summary>
        public IReadOnlyList<string> Diagnostics { get; }

        /// <summary>The ordinal of a column of the result, by the object a reader holds (its root); -1 if absent.</summary>
        public int OrdinalOf(SqlResultColumn column)
        {
            for (int i = 0; i < ResultColumns.Count; i++)
                if (ReferenceEquals(ResultColumns[i].Root, column))
                    return ResultColumns[i].Ordinal;
            return -1;
        }

        /// <summary>The column a reader holds at an ordinal of the result; null for a column a pass added or past the end.</summary>
        public SqlResultColumn ColumnAt(int ordinal)
        {
            // the ordinals are the positions of the list; the scan is only a guard
            if (ordinal >= 0 && ordinal < ResultColumns.Count && ResultColumns[ordinal].Ordinal == ordinal)
                return ResultColumns[ordinal].Root;
            for (int i = 0; i < ResultColumns.Count; i++)
                if (ResultColumns[i].Ordinal == ordinal)
                    return ResultColumns[i].Root;
            return null;
        }

        public override string ToString() => Text;
    }

    internal sealed class CompiledScript
    {
        public CompiledScript(IReadOnlyList<CompiledCommand> commands)
        {
            Commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        public IReadOnlyList<CompiledCommand> Commands { get; }
    }
}
