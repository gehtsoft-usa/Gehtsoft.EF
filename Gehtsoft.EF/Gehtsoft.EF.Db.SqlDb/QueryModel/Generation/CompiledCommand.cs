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

        public SqlNamingMode Naming { get; set; } = SqlNamingMode.Transitional;

        /// <summary>
        /// Freeze the statement when it is compiled, so that a later change throws. Off until Phase 4
        /// (PLAN.md §1.3): today the builders render again after a change.
        /// </summary>
        public bool Freeze { get; set; }
    }

    internal enum SqlCommandKind
    {
        Select,
        Insert,
        Update,
        Delete,
        Batch,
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
                               string generatedKeyParameter, IReadOnlyList<string> diagnostics)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            Kind = kind;
            Parameters = parameters;
            ResultColumns = resultColumns;
            GeneratedKey = generatedKey;
            GeneratedKeyParameter = generatedKeyParameter;
            Diagnostics = diagnostics;
        }

        public string Text { get; }
        public SqlCommandKind Kind { get; }
        public IReadOnlyList<CompiledParameter> Parameters { get; }
        public IReadOnlyList<CompiledResultColumn> ResultColumns { get; }
        public SqlGeneratedKeyStyle GeneratedKey { get; }
        public string GeneratedKeyParameter { get; }

        /// <summary>
        /// Problems found while compiling that do not stop it yet, such as a reference to a source out of scope
        /// (an error from Phase 2, step 5).
        /// </summary>
        public IReadOnlyList<string> Diagnostics { get; }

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
