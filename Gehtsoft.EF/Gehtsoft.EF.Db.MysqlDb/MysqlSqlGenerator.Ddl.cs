using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MysqlDb
{
    /// <summary>The DDL of MySQL 8 and MariaDB (Phase 3 plan §4); they differ in the guarded index drop.</summary>
    internal partial class MysqlSqlGenerator
    {
        protected override string AutoincrementKeyword => " AUTO_INCREMENT";

        /// <summary>A not-null primary key is written NOT NULL too.</summary>
        protected override bool IsNotNull(TableDescriptor.ColumnInfo column) => !column.Nullable;

        /// <summary>Only geometry is checked; a JSON column is stored as its type says.</summary>
        protected override void CheckColumnSupported(TableDescriptor.ColumnInfo column)
        {
            if (column.Geometry != null && !Specifics.SupportsGeometry)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
        }

        private static string ForeignKeyName(TableDescriptor.ColumnInfo column) => $"fk_{column.Table.Name}_{column.Name}";

        protected override void ForeignKeyConstraint(StringBuilder text, TableDescriptor.ColumnInfo column)
        {
            text.Append("CONSTRAINT ").Append(ForeignKeyName(column)).Append(' ');
            base.ForeignKeyConstraint(text, column);
        }

        /// <summary>The foreign key of the column goes first (any foreign key column, as before).</summary>
        protected override void BeforeDropColumn(TableDescriptor table, TableDescriptor.ColumnInfo column, List<SqlDdlStep> steps)
        {
            base.BeforeDropColumn(table, column, steps);
            if (column.ForeignKey)
                steps.Add(new SqlDdlStep($"ALTER TABLE {table.Name} DROP FOREIGN KEY {ForeignKeyName(column)}"));
        }

        /// <summary>
        /// MariaDB has <c>DROP INDEX IF EXISTS</c>; MySQL 8 does not, so the drop is a prepared statement chosen by an
        /// <c>information_schema</c> check.
        /// </summary>
        protected override void RenderDropIndex(TableDescriptor table, SqlIndex index, bool ifExists, List<SqlDdlStep> steps)
        {
            if (index.Kind == SqlIndexKind.Spatial || !ifExists || !(Specifics is MySql8LanguageSpecifics))
            {
                base.RenderDropIndex(table, index, ifExists, steps);
                return;
            }
            string name = IndexName(table, index);
            steps.Add(new SqlDdlStep(
                "SET @ef_drop_idx := IF((SELECT COUNT(1) FROM information_schema.statistics " +
                $"WHERE table_schema = DATABASE() AND table_name = '{table.Name}' AND index_name = '{name}') > 0, " +
                $"'DROP INDEX `{name}` ON `{table.Name}`', 'DO 0')"));
            steps.Add(new SqlDdlStep("PREPARE ef_drop_idx_stmt FROM @ef_drop_idx"));
            steps.Add(new SqlDdlStep("EXECUTE ef_drop_idx_stmt"));
            steps.Add(new SqlDdlStep("DEALLOCATE PREPARE ef_drop_idx_stmt"));
        }

        protected override void CreateSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, bool onItsOwn, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"CREATE SPATIAL INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name}({column.Name})"));

        protected override void DropSpatialIndex(TableDescriptor table, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index, List<SqlDdlStep> steps) =>
            steps.Add(new SqlDdlStep($"DROP INDEX {Specifics.IndexName(table.Name, index.Name)} ON {table.Name}"));
    }
}
