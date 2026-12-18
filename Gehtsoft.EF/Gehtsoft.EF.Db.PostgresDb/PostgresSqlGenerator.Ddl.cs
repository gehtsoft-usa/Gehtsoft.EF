using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.PostgresDb
{
    /// <summary>The DDL of PostgreSQL (Phase 3 plan §4).</summary>
    internal partial class PostgresSqlGenerator
    {
        // serial types carry the autoincrement (TypeName)
        protected override string AutoincrementKeyword => "";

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

        protected override void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"CREATE INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name} USING GIST ({column.Name})"));

        protected override void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep("DROP INDEX " + Specifics.IndexName(table.Name, index.Name)));
    }
}
