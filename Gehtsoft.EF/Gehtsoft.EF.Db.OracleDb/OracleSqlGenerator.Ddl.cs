using System;
using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// The DDL of Oracle (Phase 3 plan §4). A one-command script is a PL/SQL block: each DDL statement runs through
    /// <c>EXECUTE IMMEDIATE '…'</c> with its quotes doubled here, once (rule 1); "if exists" is a block that ignores
    /// the statement's error.
    /// </summary>
    internal partial class OracleSqlGenerator
    {
        private const string ExceptionHandler = "EXCEPTION\r\n  WHEN OTHERS THEN NULL;\r\n";

        // the key gets its value from a sequence, created after the table
        protected override string AutoincrementKeyword => "";

        protected override string AddColumnKeyword => "ADD";

        /// <summary>A column with a default is never NOT NULL; a primary key is.</summary>
        protected override bool IsNotNull(TableDescriptor.ColumnInfo column) => !column.Nullable && column.DefaultValue == null;

        public override bool NeedsIndex(TableDescriptor.ColumnInfo column) =>
            (column.Sorted || column.ForeignKey) && !column.Unique && !column.PrimaryKey;

        /// <summary>
        /// A literal as it is written in a statement on its own. Oracle's <c>FormatValue</c> doubles the quotes of a
        /// string for the old builders, which wrote into <c>EXECUTE IMMEDIATE</c>; packaging does it now. The same
        /// restrictions as <c>FormatValue</c>.
        /// </summary>
        protected override string DefaultLiteral(object value)
        {
            if (value is string s)
            {
                if (s.Contains("\r") || s.Contains("\n") || s.Contains("'"))
                    throw new ArgumentException("Illegal string content", nameof(value));
                return "'" + s + "'";
            }
            return Specifics.FormatValue(value);
        }

        private static string SequenceName(TableDescriptor.ColumnInfo column) => column.Table.Name + "_" + column.Name;

        /// <summary>On create, an autoincrement column gets its sequence (not on ALTER, as before).</summary>
        protected override void AfterColumnCreated(TableDescriptor table, TableDescriptor.ColumnInfo column, bool alter, List<SqlDdlStep> steps)
        {
            base.AfterColumnCreated(table, column, alter, steps);
            if (!alter && column.Autoincrement)
                steps.Add(new SqlDdlStep($"CREATE SEQUENCE {SequenceName(column)} START WITH 1 INCREMENT BY 1 MINVALUE 1"));
        }

        protected override void BeforeDropColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
            base.BeforeDropColumn(table, column, steps);
            if (column.Autoincrement)
                steps.Add(new SqlDdlStep($"DROP SEQUENCE {table.Name}_{column.Name}"));
        }

        /// <summary>
        /// The sequence of the key, the spatial metadata of the geometry columns (Oracle keeps it when the table goes,
        /// ORA-13223 on the next create), then the table; each ignoring its error.
        /// </summary>
        protected override void RenderDropTable(SqlDropTable operation, List<SqlDdlStep> steps)
        {
            TableDescriptor table = operation.Table;
            foreach (TableDescriptor.ColumnInfo column in table)
            {
                if (column.Autoincrement)
                {
                    steps.Add(new SqlDdlStep($"DROP SEQUENCE {table.Name}_{column.Name}", ignoreErrors: true));
                    break;
                }
            }
            foreach (TableDescriptor.ColumnInfo column in table)
            {
                if (column.Geometry != null)
                    steps.Add(new SqlDdlStep(DeleteGeometryMetadata(table, column), ignoreErrors: true));
            }
            steps.Add(new SqlDdlStep("DROP TABLE " + table.Name, ignoreErrors: true));
        }

        protected override void RenderDropView(string name, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep("DROP VIEW " + name, ignoreErrors: true));

        protected override void RenderDropIndex(TableDescriptor table, SqlIndex index, bool ifExists, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial)
            {
                DropSpatialIndex(table, index.Column, index.Spatial, steps);
                return;
            }
            steps.Add(new SqlDdlStep("DROP INDEX " + IndexName(table, index), ignoreErrors: ifExists));
        }

        private static string DeleteGeometryMetadata(TableDescriptor table, TableDescriptor.ColumnInfo column) =>
            "DELETE FROM USER_SDO_GEOM_METADATA WHERE TABLE_NAME = '" + table.Name.ToUpperInvariant() +
            "' AND COLUMN_NAME = '" + column.Name.ToUpperInvariant() + "'";

        /// <summary>The spatial metadata row (with the bounds Oracle needs), then the index.</summary>
        protected override void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps)
        {
            if (!index.HasBoundingBox)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            string tolerance = GeometryDdlHelper.Number(index.Tolerance);
            steps.Add(new SqlDdlStep(
                "INSERT INTO USER_SDO_GEOM_METADATA (TABLE_NAME, COLUMN_NAME, DIMINFO, SRID) VALUES ('" +
                table.Name.ToUpperInvariant() + "', '" + column.Name.ToUpperInvariant() + "', SDO_DIM_ARRAY(SDO_DIM_ELEMENT('X', " +
                GeometryDdlHelper.Number(index.MinX) + ", " + GeometryDdlHelper.Number(index.MaxX) + ", " + tolerance +
                "), SDO_DIM_ELEMENT('Y', " +
                GeometryDdlHelper.Number(index.MinY) + ", " + GeometryDdlHelper.Number(index.MaxY) + ", " + tolerance +
                ")), " + column.Geometry.Srid + ")"));
            steps.Add(new SqlDdlStep(
                $"CREATE INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name}({column.Name}) INDEXTYPE IS MDSYS.SPATIAL_INDEX_V2"));
        }

        protected override void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps)
        {
            steps.Add(new SqlDdlStep("DROP INDEX " + Specifics.IndexName(table.Name, index.Name)));
            steps.Add(new SqlDdlStep(DeleteGeometryMetadata(table, column)));
        }

        // ---- packaging ----------------------------------------------------------------------------------

        protected override string QuoteInBlock(string statement) => statement.Replace("'", "''");

        /// <summary>A script of one error-ignoring statement is that statement's block alone.</summary>
        protected internal override string PackageOneCommand(IReadOnlyList<SqlDdlStep> steps)
        {
            if (steps.Count == 1 && steps[0].IgnoreErrors && !steps[0].Direct)
            {
                var text = new StringBuilder();
                IgnoringBlock(text, steps[0]);
                return text.ToString();
            }
            return base.PackageOneCommand(steps);
        }

        protected override void PackageStep(StringBuilder text, SqlDdlStep step)
        {
            if (step.IgnoreErrors && !step.Direct)
            {
                NewLine(text);
                IgnoringBlock(text, step);
                return;
            }
            base.PackageStep(text, step);
        }

        private void IgnoringBlock(StringBuilder text, SqlDdlStep step)
        {
            text.Append(Specifics.PreBlock)
                .Append(Specifics.PreQueryInBlock).Append(QuoteInBlock(step.Text)).Append(Specifics.PostQueryInBlock)
                .Append(ExceptionHandler)
                .Append(Specifics.PostBlock);
        }
    }
}
