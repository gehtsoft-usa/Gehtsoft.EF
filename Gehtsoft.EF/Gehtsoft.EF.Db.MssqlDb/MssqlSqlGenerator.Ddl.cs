using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MssqlDb
{
    /// <summary>The DDL of SQL Server (Phase 3 plan §4).</summary>
    internal partial class MssqlSqlGenerator
    {
        // the identity is part of the type (TypeName)
        protected override string AutoincrementKeyword => "";

        protected override string AddColumnKeyword => "ADD";

        private static string ForeignKeyName(TableDescriptor.ColumnInfo column) => $"{column.Table.Name}_{column.Name}_fk";

        protected override void ForeignKeyConstraint(StringBuilder text, TableDescriptor.ColumnInfo column)
        {
            text.Append("CONSTRAINT ").Append(ForeignKeyName(column)).Append(' ');
            base.ForeignKeyConstraint(text, column);
        }

        /// <summary>The column's index and its foreign key constraint go before the column.</summary>
        protected override void BeforeDropColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
            base.BeforeDropColumn(table, column, steps);
            if (NeedsIndex(column))
                RenderDropIndex(table, SqlIndex.ByName(column.Name), false, steps);
            if (IsForeignKeyConstraint(column))
                steps.Add(new SqlDdlStep($"ALTER TABLE {table.Name} DROP CONSTRAINT {ForeignKeyName(column)}"));
        }

        protected override void RenderDropTable(SqlDropTable operation, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"IF OBJECT_ID('{operation.Table.Name}', 'U') IS NOT NULL DROP TABLE {operation.Table.Name}"));

        protected override void RenderDropView(string name, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"IF OBJECT_ID('{name}', 'V') IS NOT NULL DROP VIEW {name}"));

        protected override void RenderDropIndex(TableDescriptor table, SqlIndex index, bool ifExists, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial || !ifExists)
            {
                base.RenderDropIndex(table, index, ifExists, steps);
                return;
            }
            string name = IndexName(table, index);
            steps.Add(new SqlDdlStep($"IF IndexProperty(Object_Id('{table.Name}'), '{name}', 'IndexID') IS NOT NULL DROP INDEX {name} ON {table.Name}"));
        }

        /// <summary>A grid index; SQL Server needs its bounding box.</summary>
        protected override void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps)
        {
            if (!index.HasBoundingBox)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            steps.Add(new SqlDdlStep(
                $"CREATE SPATIAL INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name}({column.Name}) " +
                "USING GEOMETRY_GRID WITH (BOUNDING_BOX = (" +
                $"{GeometryDdlHelper.Number(index.MinX)}, {GeometryDdlHelper.Number(index.MinY)}, " +
                $"{GeometryDdlHelper.Number(index.MaxX)}, {GeometryDdlHelper.Number(index.MaxY)}))"));
        }

        protected override void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"DROP INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name}"));
    }
}
