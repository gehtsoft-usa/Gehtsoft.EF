using System;
using System.Collections.Generic;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// A DDL operation (DESIGN.md §10.1): a statement of the model whose input is the existing metadata. The dialect
    /// turns it into an ordered list of steps (<see cref="SqlDdlStep"/>); packaging turns the steps into commands.
    /// </summary>
    internal abstract class SqlDdlStatement : SqlStatement
    {
        internal override IEnumerable<SqlExpr> OwnExpressions() => Array.Empty<SqlExpr>();
        internal override IEnumerable<SqlStatement> NestedStatements() => Array.Empty<SqlStatement>();
    }

    /// <summary>A DDL operation on one table.</summary>
    internal abstract class SqlTableDdlStatement : SqlDdlStatement
    {
        protected SqlTableDdlStatement(TableDescriptor table)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
        }

        public TableDescriptor Table { get; }
    }

    /// <summary>A table with its columns, foreign keys, single-column, composite and JSON indexes, and geometry columns.</summary>
    internal sealed class SqlCreateTable : SqlTableDdlStatement
    {
        public SqlCreateTable(TableDescriptor table) : base(table)
        {
        }
    }

    /// <summary>Drops a table if it is there, with what the dialect keeps beside it (a sequence, spatial metadata).</summary>
    internal sealed class SqlDropTable : SqlTableDdlStatement
    {
        public SqlDropTable(TableDescriptor table) : base(table)
        {
        }
    }

    /// <summary>Adds a column to an existing table, with its foreign key, its index or its spatial indexes.</summary>
    internal sealed class SqlAddColumn : SqlTableDdlStatement
    {
        public SqlAddColumn(TableDescriptor table, TableDescriptor.ColumnInfo column) : base(table)
        {
            Column = column ?? throw new ArgumentNullException(nameof(column));
        }

        public TableDescriptor.ColumnInfo Column { get; }
    }

    /// <summary>Drops a column, after what depends on it (its index, its foreign key, its spatial indexes).</summary>
    internal sealed class SqlDropColumn : SqlTableDdlStatement
    {
        public SqlDropColumn(TableDescriptor table, TableDescriptor.ColumnInfo column) : base(table)
        {
            Column = column ?? throw new ArgumentNullException(nameof(column));
        }

        public TableDescriptor.ColumnInfo Column { get; }
    }

    /// <summary>Creates one index.</summary>
    internal sealed class SqlCreateIndex : SqlTableDdlStatement
    {
        public SqlCreateIndex(TableDescriptor table, SqlIndex index) : base(table)
        {
            Index = index ?? throw new ArgumentNullException(nameof(index));
        }

        public SqlIndex Index { get; }
    }

    /// <summary>
    /// Drops one index. <see cref="IfExists"/>: in the dialect's guarded form, a no-op when the index is not there
    /// (<c>DropIndexBuilder</c>); otherwise the bare statement (ALTER, spatial indexes).
    /// </summary>
    internal sealed class SqlDropIndex : SqlTableDdlStatement
    {
        public SqlDropIndex(TableDescriptor table, SqlIndex index, bool ifExists) : base(table)
        {
            Index = index ?? throw new ArgumentNullException(nameof(index));
            IfExists = ifExists;
        }

        public SqlIndex Index { get; }
        public bool IfExists { get; }
    }

    /// <summary>
    /// Creates a view. Its body is the text of a select builder, taken when the view is compiled, as subqueries
    /// are until Phase 4 (Phase 3 plan, decision 2).
    /// </summary>
    internal sealed class SqlCreateView : SqlDdlStatement
    {
        public SqlCreateView(string name, string body)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Body = body ?? throw new ArgumentNullException(nameof(body));
        }

        /// <summary>A view whose body is a statement of the model, written when the DDL is (Phase 4).</summary>
        public SqlCreateView(string name, SqlQueryStatement query)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Query = query ?? throw new ArgumentNullException(nameof(query));
        }

        public string Name { get; }

        /// <summary>The body as text; null when it is a statement (<see cref="Query"/>).</summary>
        public string Body { get; }

        /// <summary>The body as a statement; null when it is text.</summary>
        public SqlQueryStatement Query { get; }
    }

    /// <summary>Drops a view if it is there.</summary>
    internal sealed class SqlDropView : SqlDdlStatement
    {
        public SqlDropView(string name)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        public string Name { get; }
    }

    internal enum SqlIndexKind
    {
        /// <summary>A single column (a sorted column, a foreign key).</summary>
        Column,
        /// <summary>A composite index: columns, functions of columns and JSON paths, each with a direction.</summary>
        Composite,
        /// <summary>A spatial index on a geometry column.</summary>
        Spatial,
        /// <summary>Known by its logical name only (a drop).</summary>
        Named,
    }

    /// <summary>One field of an index: an expression over a column of the table and its direction.</summary>
    internal sealed class SqlIndexField
    {
        public SqlIndexField(SqlExpr expression, SortDir direction)
        {
            Expression = expression ?? throw new ArgumentNullException(nameof(expression));
            Direction = direction;
        }

        public SqlExpr Expression { get; }
        public SortDir Direction { get; }
    }

    /// <summary>
    /// The definition of an index (DESIGN.md §10.1): a single column, a composite index or a spatial index. Its
    /// <see cref="Name"/> is the logical name; the dialect makes the database name of it.
    /// </summary>
    internal sealed class SqlIndex
    {
        private SqlIndex(SqlIndexKind kind, string name)
        {
            Kind = kind;
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        public SqlIndexKind Kind { get; }
        public string Name { get; }

        /// <summary>The fields of a column or a composite index.</summary>
        public IReadOnlyList<SqlIndexField> Fields { get; private set; } = Array.Empty<SqlIndexField>();

        /// <summary>The column of a column or a spatial index.</summary>
        public TableDescriptor.ColumnInfo Column { get; private set; }

        /// <summary>The definition of a spatial index.</summary>
        public SpatialIndexDefinition Spatial { get; private set; }

        /// <summary>The composite index this definition was made of: its dialect exclusions and function flag.</summary>
        public CompositeIndex Composite { get; private set; }

        /// <summary>The index a single column needs, named after the column.</summary>
        public static SqlIndex ForColumn(SqlTableSource table, TableDescriptor.ColumnInfo column)
        {
            if (table == null)
                throw new ArgumentNullException(nameof(table));
            if (column == null)
                throw new ArgumentNullException(nameof(column));
            return new SqlIndex(SqlIndexKind.Column, column.Name)
            {
                Column = column,
                Fields = new[] { new SqlIndexField(new SqlColumnRef(table, column), SortDir.Asc) },
            };
        }

        /// <summary>
        /// A composite index. A field names a column by its property id or its column name; a name that is not a
        /// column of the table is used as written, as before (a column that carries the name only).
        /// </summary>
        public static SqlIndex FromComposite(SqlTableSource table, CompositeIndex index)
        {
            if (table == null)
                throw new ArgumentNullException(nameof(table));
            if (index == null)
                throw new ArgumentNullException(nameof(index));
            var fields = new List<SqlIndexField>(index.Fields.Count);
            foreach (CompositeIndex.Field field in index.Fields)
            {
                TableDescriptor.ColumnInfo column = table.Table.FirstOrDefault(c => c.ID == field.Name || c.Name == field.Name)
                    ?? new TableDescriptor.ColumnInfo { Name = field.Name, Table = table.Table };
                SqlExpr expression = new SqlColumnRef(table, column);
                if (field.JsonPath != null)
                    expression = new SqlJsonValue(expression, field.JsonPath, field.JsonType);
                else if (field.Function != null)
                    expression = new SqlCall(field.Function.Value, expression);
                fields.Add(new SqlIndexField(expression, field.Direction));
            }
            return new SqlIndex(SqlIndexKind.Composite, index.Name) { Fields = fields, Composite = index };
        }

        /// <summary>A spatial index on a geometry column.</summary>
        public static SqlIndex ForSpatial(TableDescriptor.ColumnInfo column, SpatialIndexDefinition index)
        {
            if (column == null)
                throw new ArgumentNullException(nameof(column));
            if (index == null)
                throw new ArgumentNullException(nameof(index));
            return new SqlIndex(SqlIndexKind.Spatial, index.Name) { Column = column, Spatial = index };
        }

        /// <summary>An index known by its logical name only.</summary>
        public static SqlIndex ByName(string name) => new SqlIndex(SqlIndexKind.Named, name);
    }

    /// <summary>
    /// One statement of a DDL operation (Phase 3 plan, rule 2), rendered with normal quoting as it would be sent on
    /// its own. <see cref="Direct"/>: a statement of a block itself (the sub-texts of <c>MultiSqlQueryBuilder</c>);
    /// otherwise dynamic (on Oracle run through <c>EXECUTE IMMEDIATE</c>). <see cref="IgnoreErrors"/>: the dialect's
    /// "if exists" is to ignore the statement's error (Oracle).
    /// </summary>
    internal sealed class SqlDdlStep
    {
        public SqlDdlStep(string text, bool ignoreErrors = false, bool direct = false)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            IgnoreErrors = ignoreErrors;
            Direct = direct;
        }

        public string Text { get; }
        public bool IgnoreErrors { get; }
        public bool Direct { get; }

        public override string ToString() => Text;
    }

    /// <summary>How the steps of a script become commands (Phase 3 plan, rule 3).</summary>
    internal enum SqlScriptPackaging
    {
        /// <summary>One command: the dialect's block around the steps, each terminated.</summary>
        OneCommand,
        /// <summary>Each step bare, no block and no terminator, joined into one text (a single statement: create view).</summary>
        BareStatement,
        /// <summary>One command per step, each bare (ALTER).</summary>
        CommandPerStatement,
    }
}
