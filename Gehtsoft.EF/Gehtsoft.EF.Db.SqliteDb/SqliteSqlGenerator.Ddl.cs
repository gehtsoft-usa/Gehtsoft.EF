using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.SqliteDb
{
    /// <summary>
    /// The DDL of SQLite with SpatiaLite (Phase 3 plan §4): a geometry column is registered, not declared; a column
    /// added by ALTER carries its reference inline; a column cannot be dropped.
    /// </summary>
    internal partial class SqliteSqlGenerator
    {
        protected override bool DeclaredAfterTable(TableDescriptor.ColumnInfo column) => column.Geometry != null;

        /// <summary>Every foreign key gets an index.</summary>
        public override bool NeedsIndex(TableDescriptor.ColumnInfo column) => base.NeedsIndex(column) || column.ForeignKey;

        /// <summary>ALTER cannot add a constraint: the reference goes with the column.</summary>
        protected override void ForeignKeyClause(StringBuilder text, TableDescriptor.ColumnInfo column, bool alter)
        {
            if (column.ForeignKey && alter)
                return;
            base.ForeignKeyClause(text, column, alter);
        }

        protected override void ColumnDefinitionTail(StringBuilder text, TableDescriptor.ColumnInfo column, bool alter)
        {
            if (alter && IsForeignKeyConstraint(column))
                text.Append(" REFERENCES ").Append(column.ForeignTable.Name).Append('(').Append(column.ForeignTable.PrimaryKey.Name).Append(')');
        }

        protected override void RenderDropColumn(SqlDropColumn operation, List<SqlDdlStep> steps) =>
            throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>An index belongs to the schema, not to the table: no <c>ON table</c>.</summary>
        protected override void RenderDropIndex(TableDescriptor table, SqlIndex index, bool ifExists, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial)
            {
                DropSpatialIndex(table, index.Column, index.Spatial, steps);
                return;
            }
            steps.Add(new SqlDdlStep((ifExists ? "DROP INDEX IF EXISTS " : "DROP INDEX ") + IndexName(table, index)));
        }

        protected override void RegisterGeometryColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
            GeometryColumnMetadata geo = column.Geometry;
            string subtype = GeometryDdlHelper.SubtypeName(geo.Subtype).ToUpperInvariant();
            string dimension = GeometryDdlHelper.DimensionToken(geo.HasZ, geo.HasM);
            string notNull = geo.Nullable ? "0" : "1";
            steps.Add(new SqlDdlStep($"SELECT AddGeometryColumn('{table.Name}', '{column.Name}', {geo.Srid}, '{subtype}', '{dimension}', {notNull})"));
        }

        protected override void UnregisterGeometryColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"SELECT DiscardGeometryColumn('{table.Name}', '{column.Name}')"));

        protected override void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"SELECT CreateSpatialIndex('{table.Name}', '{column.Name}')"));

        protected override void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps)
        {
            steps.Add(new SqlDdlStep($"SELECT DisableSpatialIndex('{table.Name}', '{column.Name}')"));
            steps.Add(new SqlDdlStep($"DROP TABLE IF EXISTS idx_{table.Name}_{column.Name}"));
        }
    }
}
