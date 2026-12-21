using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The DDL part of the generator (DESIGN.md §10.2, Phase 3 plan §4): a DDL operation becomes an ordered list of
    /// steps, rendered with normal quoting; packaging makes commands of the steps. The standard rendering is what the
    /// base DDL builders wrote; a dialect overrides what differs.
    /// </summary>
    internal partial class SqlGenerator
    {
        private static readonly SqlCompileOptions gDdlFieldOptions = new SqlCompileOptions { NormalizeBooleans = false, TextOnly = true };

        // ---- compile -----------------------------------------------------------------------------------

        /// <summary>The operations, in order, packaged as asked.</summary>
        public CompiledScript CompileDdl(IEnumerable<SqlDdlStatement> operations, SqlScriptPackaging packaging)
        {
            if (operations == null)
                throw new ArgumentNullException(nameof(operations));
            var steps = new List<SqlDdlStep>();
            foreach (SqlDdlStatement operation in operations)
                RenderDdl(operation, steps);
            return Package(steps, packaging);
        }

        /// <summary>One operation, packaged as asked.</summary>
        public CompiledScript CompileDdl(SqlDdlStatement operation, SqlScriptPackaging packaging) =>
            CompileDdl(new[] { operation ?? throw new ArgumentNullException(nameof(operation)) }, packaging);

        /// <summary>The steps of one operation, in order.</summary>
        public IReadOnlyList<SqlDdlStep> DdlSteps(SqlDdlStatement operation)
        {
            var steps = new List<SqlDdlStep>();
            RenderDdl(operation ?? throw new ArgumentNullException(nameof(operation)), steps);
            return steps;
        }

        // ---- packaging (Phase 3 plan, rule 3) -------------------------------------------------------------

        /// <summary>Makes commands of the steps.</summary>
        public CompiledScript Package(IReadOnlyList<SqlDdlStep> steps, SqlScriptPackaging packaging)
        {
            if (steps == null)
                throw new ArgumentNullException(nameof(steps));
            switch (packaging)
            {
                case SqlScriptPackaging.OneCommand:
                    return Script(PackageOneCommand(steps));
                case SqlScriptPackaging.BareStatement:
                    {
                        var text = new StringBuilder();
                        foreach (SqlDdlStep step in steps)
                        {
                            if (text.Length > 0)
                                text.Append("\r\n");
                            text.Append(step.Text);
                        }
                        return Script(text.ToString());
                    }
                case SqlScriptPackaging.CommandPerStatement:
                    {
                        var commands = new List<CompiledCommand>(steps.Count);
                        foreach (SqlDdlStep step in steps)
                            commands.Add(DdlCommand(step.Text));
                        return new CompiledScript(commands);
                    }
                default:
                    throw new ArgumentOutOfRangeException(nameof(packaging));
            }
        }

        private static CompiledScript Script(string text) => new CompiledScript(new[] { DdlCommand(text) });

        private static CompiledCommand DdlCommand(string text) =>
            new CompiledCommand(text, SqlCommandKind.Ddl, Array.Empty<CompiledParameter>(), Array.Empty<CompiledResultColumn>(),
                                SqlGeneratedKeyStyle.None, null, Array.Empty<string>());

        /// <summary>
        /// The steps as one command: the dialect's block around them; a dynamic step inside the dialect's
        /// statement-in-block markers, terminated where the dialect terminates statements; a direct step followed by
        /// the statement terminator and a line break; steps on lines of their own.
        /// </summary>
        protected internal virtual string PackageOneCommand(IReadOnlyList<SqlDdlStep> steps)
        {
            var text = new StringBuilder();
            text.Append(PreBlock);
            foreach (SqlDdlStep step in steps)
                PackageStep(text, step);
            text.Append(PostBlock);
            return text.ToString();
        }

        /// <summary>
        /// The select of a view. A view is stored without values, so no database takes a parameter in it: a select that
        /// has one is rejected here rather than by the server, which knows nothing of the parameter.
        /// </summary>
        private string ViewBody(SqlCreateView view)
        {
            CompiledCommand select = Compile(view.Query, SqlCompileOptions.Facade);
            if (select.Parameters.Count > 0)
                throw new InvalidOperationException(
                    $"The select of the view {view.Name} cannot have parameters, and it has {string.Join(", ", select.Parameters.Select(p => p.Name))}: " +
                    "use numbers written into the query (SqlExpr.Number), and apply the other values to the query that reads the view");
            return select.Text;
        }

        /// <summary>
        /// What ends a direct step in a one-command script, and a statement of a batch (<see cref="RenderBatch"/>):
        /// the statement terminator and a line break.
        /// </summary>
        protected string DirectStepEnd => StatementTerminator + "\r\n";

        protected virtual void PackageStep(StringBuilder text, SqlDdlStep step)
        {
            if (step.Direct)
            {
                text.Append(step.Text).Append(DirectStepEnd);
                return;
            }
            NewLine(text);
            text.Append(PreQueryInBlock).Append(QuoteInBlock(step.Text));
            if (TerminateWithSemicolon)
                text.Append(';');
            text.Append(PostQueryInBlock);
        }

        /// <summary>Starts a new line unless the text is empty or already at the start of a line.</summary>
        protected static void NewLine(StringBuilder text)
        {
            if (text.Length > 0 && text[text.Length - 1] != '\n')
                text.Append("\r\n");
        }

        /// <summary>
        /// A dynamic statement as it goes inside the dialect's statement-in-block markers. The standard has no such
        /// markers; Oracle doubles the quotes for <c>EXECUTE IMMEDIATE '…'</c> (Phase 3 plan, rule 1).
        /// </summary>
        protected virtual string QuoteInBlock(string statement) => statement;

        // ---- operations ---------------------------------------------------------------------------------

        protected virtual void RenderDdl(SqlDdlStatement operation, List<SqlDdlStep> steps)
        {
            switch (operation)
            {
                case SqlCreateTable create:
                    RenderCreateTable(create, steps);
                    break;
                case SqlDropTable drop:
                    RenderDropTable(drop, steps);
                    break;
                case SqlAddColumn add:
                    RenderAddColumn(add, steps);
                    break;
                case SqlDropColumn drop:
                    RenderDropColumn(drop, steps);
                    break;
                case SqlCreateIndex create:
                    RenderCreateIndex(create.Table, create.Index, steps);
                    break;
                case SqlDropIndex drop:
                    RenderDropIndex(drop.Table, drop.Index, drop.IfExists, steps);
                    break;
                case SqlCreateView view:
                    steps.Add(new SqlDdlStep($"CREATE VIEW {view.Name} AS {view.Body ?? ViewBody(view)}"));
                    break;
                case SqlDropView view:
                    RenderDropView(view.Name, steps);
                    break;
                default:
                    throw new ArgumentException($"Unknown DDL operation {operation.GetType().Name}", nameof(operation));
            }
        }

        /// <summary>
        /// The table, then for each column what comes after the table (its index, its geometry registration and
        /// spatial indexes, a sequence), then the composite indexes in their declared order, then the JSON indexes.
        /// </summary>
        protected virtual void RenderCreateTable(SqlCreateTable operation, List<SqlDdlStep> steps)
        {
            TableDescriptor table = operation.Table;
            var text = new StringBuilder();
            text.Append("CREATE TABLE ").Append(table.Name).Append(" (");
            bool first = true;
            foreach (TableDescriptor.ColumnInfo column in table)
            {
                if (DeclaredAfterTable(column))
                    continue;
                if (!first)
                    text.Append(',');
                first = false;
                ColumnDefinition(text, column, false);
            }
            foreach (TableDescriptor.ColumnInfo column in table)
                ForeignKeyClause(text, column, false);
            text.Append(')');
            steps.Add(new SqlDdlStep(text.ToString()));

            foreach (TableDescriptor.ColumnInfo column in table)
                AfterColumnCreated(table, column, false, steps);

            if (table.Metadata is ICompositeIndexMetadata composite)
            {
                foreach (CompositeIndex index in composite.Indexes)
                    RenderCompositeIndex(table, index, steps);
            }

            foreach (TableDescriptor.ColumnInfo column in table)
            {
                if (column.Json == null)
                    continue;
                foreach (JsonIndexDefinition definition in column.Json.Indexes)
                    RenderCompositeIndex(table, CompositeIndex.ForJson(definition.Name, column.Name, definition.Path, definition.DbType), steps);
            }
        }

        /// <summary>A composite index of a table: nothing when the index is excluded for the dialect.</summary>
        private void RenderCompositeIndex(TableDescriptor table, CompositeIndex index, List<SqlDdlStep> steps)
        {
            if (index.IsExcludedFor(Specifics.DbName))
                return;
            RenderCreateIndex(table, SqlIndex.FromComposite(new SqlTableSource(table), index), steps);
        }

        /// <summary>
        /// What a column needs once it exists, on create and on ALTER: for a geometry column its registration and
        /// spatial indexes, for another column its single-column index when it needs one.
        /// </summary>
        protected virtual void AfterColumnCreated(TableDescriptor table, TableDescriptor.ColumnInfo column, bool alter, List<SqlDdlStep> steps)
        {
            if (column.Geometry != null)
            {
                RegisterGeometryColumn(table, column, steps);
                IReadOnlyList<SpatialIndexDefinition> indexes = column.Geometry.Indexes;
                for (int i = 0; i < indexes.Count; i++)
                    CreateSpatialIndex(table, column, indexes[i], alter, steps);
                return;
            }

            if (NeedsIndex(column))
                RenderCreateIndex(table, SqlIndex.ForColumn(new SqlTableSource(table), column), steps);
        }

        protected virtual void RenderDropTable(SqlDropTable operation, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep("DROP TABLE IF EXISTS " + operation.Table.Name));

        protected virtual void RenderDropView(string name, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep("DROP VIEW IF EXISTS " + name));

        // ---- ALTER -----------------------------------------------------------------------------------------

        /// <summary>The keyword of ALTER TABLE that adds a column.</summary>
        protected virtual string AddColumnKeyword => "ADD COLUMN";

        /// <summary>
        /// The column (a geometry column the dialect declares after the table is only registered), its foreign key
        /// when the dialect adds it apart, then its index or spatial indexes.
        /// </summary>
        protected virtual void RenderAddColumn(SqlAddColumn operation, List<SqlDdlStep> steps)
        {
            TableDescriptor table = operation.Table;
            TableDescriptor.ColumnInfo column = operation.Column;

            if (!DeclaredAfterTable(column))
            {
                var text = new StringBuilder();
                text.Append("ALTER TABLE ").Append(table.Name).Append(' ').Append(AddColumnKeyword).Append(' ');
                ColumnDefinition(text, column, true);
                steps.Add(new SqlDdlStep(text.ToString()));
            }

            if (column.Geometry == null)
            {
                var text = new StringBuilder();
                text.Append("ALTER TABLE ").Append(table.Name).Append(" ADD ");
                int length = text.Length;
                ForeignKeyClause(text, column, true);
                if (text.Length > length)
                    steps.Add(new SqlDdlStep(text.ToString()));
            }

            AfterColumnCreated(table, column, true, steps);
        }

        /// <summary>What depends on the column first (spatial indexes, geometry registration), then the column.</summary>
        protected virtual void RenderDropColumn(SqlDropColumn operation, List<SqlDdlStep> steps)
        {
            BeforeDropColumn(operation.Table, operation.Column, steps);
            steps.Add(new SqlDdlStep($"ALTER TABLE {operation.Table.Name} DROP COLUMN {operation.Column.Name}"));
        }

        /// <summary>What must go before a column is dropped: for a geometry column its spatial indexes and registration.</summary>
        protected virtual void BeforeDropColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
            if (column.Geometry == null)
                return;
            IReadOnlyList<SpatialIndexDefinition> indexes = column.Geometry.Indexes;
            for (int i = 0; i < indexes.Count; i++)
                DropSpatialIndex(table, column, indexes[i], steps);
            UnregisterGeometryColumn(table, column, steps);
        }

        // ---- columns ---------------------------------------------------------------------------------------

        /// <summary>
        /// Whether a column is left out of CREATE TABLE and of ALTER ADD because it is declared another way after the
        /// table exists (a SpatiaLite geometry column).
        /// </summary>
        protected virtual bool DeclaredAfterTable(TableDescriptor.ColumnInfo column) => false;

        /// <summary>Throws when the dialect cannot store the column.</summary>
        protected virtual void CheckColumnSupported(TableDescriptor.ColumnInfo column)
        {
            if (column.Json != null && !Specifics.SupportsJson)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            if (column.Geometry != null && !Specifics.SupportsGeometry)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
        }

        /// <summary>A column of CREATE TABLE or ALTER ADD: name, type, PRIMARY KEY, autoincrement, NOT NULL, UNIQUE, DEFAULT.</summary>
        protected virtual void ColumnDefinition(StringBuilder text, TableDescriptor.ColumnInfo column, bool alter)
        {
            CheckColumnSupported(column);
            if (column.Geometry != null)
            {
                // the dialect writes the whole geometry column tail (type, SRID, NOT NULL)
                text.Append(column.Name).Append(' ').Append(GeometryColumnDDL(column));
                return;
            }

            text.Append(column.Name).Append(' ').Append(Specifics.TypeName(column.DbType, column.Size, column.Precision, column.Autoincrement));
            if (column.PrimaryKey)
                text.Append(" PRIMARY KEY");
            if (column.Autoincrement)
                text.Append(AutoincrementKeyword);
            if (IsNotNull(column))
                text.Append(" NOT NULL");
            if (column.Unique)
                text.Append(" UNIQUE");
            if (column.DefaultValue != null)
                text.Append(" DEFAULT ").Append(DefaultLiteral(column.DefaultValue));
            ColumnDefinitionTail(text, column, alter);
        }

        /// <summary>The keyword of an autoincrement column, with its leading space; empty where the type carries it.</summary>
        protected virtual string AutoincrementKeyword => " AUTOINCREMENT";

        /// <summary>Whether NOT NULL is written for the column.</summary>
        protected virtual bool IsNotNull(TableDescriptor.ColumnInfo column) => !column.Nullable && !column.PrimaryKey;

        /// <summary>
        /// A default value as a literal. The one place DDL writes a string literal (DESIGN.md §12): the dialect's
        /// <see cref="FormatValue"/>, with its restrictions.
        /// </summary>
        protected virtual string DefaultLiteral(object value) => FormatValue(value);

        /// <summary>Anything a dialect writes after the column (SQLite: the inline reference of a column added by ALTER).</summary>
        protected virtual void ColumnDefinitionTail(StringBuilder text, TableDescriptor.ColumnInfo column, bool alter)
        {
        }

        /// <summary>
        /// The foreign key of a column to another table: on create appended to the table as <c>, FOREIGN KEY …</c>;
        /// on ALTER the clause alone (the caller writes <c>ALTER TABLE t ADD</c>). A reference to the table itself is
        /// not a constraint (it gets an index).
        /// </summary>
        protected virtual void ForeignKeyClause(StringBuilder text, TableDescriptor.ColumnInfo column, bool alter)
        {
            if (!IsForeignKeyConstraint(column))
                return;
            if (!alter)
                text.Append(", ");
            ForeignKeyConstraint(text, column);
        }

        protected static bool IsForeignKeyConstraint(TableDescriptor.ColumnInfo column) =>
            column.ForeignKey && column.ForeignTable != column.Table;

        /// <summary>The constraint itself: <c>FOREIGN KEY (c) REFERENCES t(pk)</c>; a dialect may name it.</summary>
        protected virtual void ForeignKeyConstraint(StringBuilder text, TableDescriptor.ColumnInfo column)
        {
            text.Append("FOREIGN KEY (").Append(column.Name).Append(") REFERENCES ")
                .Append(column.ForeignTable.Name).Append('(').Append(column.ForeignTable.PrimaryKey.Name).Append(')');
        }

        /// <summary>
        /// Whether the column gets a single-column index: sorted, a reference to its own table, or a foreign key
        /// where the database does not index foreign keys by itself.
        /// </summary>
        public virtual bool NeedsIndex(TableDescriptor.ColumnInfo column) =>
            column.Sorted || (column.ForeignKey && column.ForeignTable == column.Table) ||
            (column.ForeignKey && !Specifics.IndexForFKCreatedAutomatically);

        // ---- indexes ---------------------------------------------------------------------------------------

        /// <summary>The database name of an index of a table.</summary>
        protected string IndexName(TableDescriptor table, SqlIndex index) => Specifics.IndexName(table.Name, index.Name);

        /// <summary>Creates an index: a spatial one through the dialect's spatial statements, any other as CREATE INDEX.</summary>
        protected virtual void RenderCreateIndex(TableDescriptor table, SqlIndex index, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial)
            {
                CreateSpatialIndex(table, index.Column, index.Spatial, true, steps);
                return;
            }
            if (index.Kind == SqlIndexKind.Named)
                throw new ArgumentException("An index known by name only cannot be created", nameof(index));
            if (index.Composite != null && !Specifics.SupportFunctionsInIndexes && index.Composite.HasFunction)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

            var text = new StringBuilder();
            text.Append("CREATE INDEX ").Append(IndexName(table, index)).Append(" ON ").Append(table.Name).Append('(');
            IndexFields(text, index);
            text.Append(')');
            steps.Add(new SqlDdlStep(text.ToString()));
        }

        /// <summary>The fields of an index: each expression with the column names alone, <c>DESC</c> where descending.</summary>
        protected void IndexFields(StringBuilder text, SqlIndex index)
        {
            var writer = new SqlWriter(Specifics, gDdlFieldOptions, Array.Empty<string>(), true) { UnqualifiedColumns = true };
            writer.PushScope();
            for (int i = 0; i < index.Fields.Count; i++)
            {
                if (i > 0)
                    writer.Append(", ");
                RenderValue(index.Fields[i].Expression, writer);
                if (index.Fields[i].Direction == SortDir.Desc)
                    writer.Append(" DESC");
            }
            text.Append(writer.ToString());
        }

        /// <summary>
        /// Drops an index: in the dialect's guarded form (a no-op when the index is not there), or bare. A spatial
        /// index through the dialect's spatial statements.
        /// </summary>
        protected virtual void RenderDropIndex(TableDescriptor table, SqlIndex index, bool ifExists, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial)
            {
                DropSpatialIndex(table, index.Column, index.Spatial, steps);
                return;
            }
            steps.Add(new SqlDdlStep(ifExists
                ? $"DROP INDEX IF EXISTS {IndexName(table, index)} ON {table.Name}"
                : $"DROP INDEX {IndexName(table, index)} ON {table.Name}"));
        }

        // ---- geometry --------------------------------------------------------------------------------------

        /// <summary>Registers a geometry column with the spatial catalogue once it exists (SpatiaLite). Nothing by default.</summary>
        protected virtual void RegisterGeometryColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
        }

        /// <summary>Unregisters a geometry column before it is dropped (SpatiaLite). Nothing by default.</summary>
        protected virtual void UnregisterGeometryColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
        }

        /// <summary>
        /// Creates a spatial index. The standard dialect has none: created with the table it is left out, as the base
        /// builder did; asked for on its own (ALTER, the catalogue) it is not supported.
        /// </summary>
        protected virtual void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps)
        {
            if (onItsOwn)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
        }

        /// <summary>Drops a spatial index; not supported by the standard dialect.</summary>
        protected virtual void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps) =>
            throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
    }
}
