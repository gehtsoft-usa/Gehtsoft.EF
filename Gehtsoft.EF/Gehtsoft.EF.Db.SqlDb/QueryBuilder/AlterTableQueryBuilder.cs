using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for the `ALTER TABLE` command.
    ///
    /// Use <see cref="SqlDbConnection.GetAlterTableQueryBuilder"/> to create an instance of this object.
    ///
    /// Please note that this builder is the only builder which is not derived from <see cref="AQueryBuilder"/>. Because
    /// of the specified nature of `ALTER TABLE` command, it returns a sequence of the commands instead of
    /// single query.
    /// </summary>
    public class AlterTableQueryBuilder
    {
        private readonly SqlDbLanguageSpecifics mSpecifics;
        private TableDescriptor mDescriptor;
        private TableDescriptor.ColumnInfo[] mAddColumns, mDropColumns;
        private string[] mQueries;

        [DocgenIgnore]
        internal protected AlterTableQueryBuilder(SqlDbLanguageSpecifics specifics)
        {
            mSpecifics = specifics;
        }

        /// <summary>
        /// Sets the table to alter.
        /// </summary>
        /// <param name="descriptor">The table descriptor</param>
        /// <param name="addColumns">The list of columns to add to the table</param>
        /// <param name="dropColumns">The list of columns to drop</param>
        public virtual void SetTable(TableDescriptor descriptor, TableDescriptor.ColumnInfo[] addColumns, TableDescriptor.ColumnInfo[] dropColumns)
        {
            mDescriptor = descriptor;
            mAddColumns = addColumns;
            mDropColumns = dropColumns;
            mQueries = null;
        }

        /// <summary>
        /// Returns whether the framework emits a standalone single-column index for the specified
        /// column when the table is created (e.g. a `Sorted` column, or a foreign key under the
        /// conditions where its index is not created automatically), as table creation does on this dialect.
        /// </summary>
        /// <param name="column">The column to test.</param>
        public bool NeedIndex(TableDescriptor.ColumnInfo column) => mSpecifics.Generator.NeedsIndex(column);

        /// <summary>
        /// Returns the statement(s) that create one spatial index on an existing geometry column,
        /// without adding or dropping any column. Used by the schema catalogue to reconcile a spatial
        /// index that appeared on an otherwise-unchanged geometry column. The column must carry its
        /// geometry metadata (SRID etc.); the index carries its own name and bounding box.
        /// </summary>
        public string[] GetCreateSpatialIndexQueries(TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index)
        {
            if (column.Table == null)
                column.Table = descriptor;
            return DdlFacade.CommandPerStatement(mSpecifics, new[] { new SqlCreateIndex(descriptor, SqlIndex.ForSpatial(column, index)) });
        }

        /// <summary>
        /// Returns the statement(s) that drop one spatial index from an existing geometry column,
        /// without adding or dropping any column. The counterpart of
        /// <see cref="GetCreateSpatialIndexQueries"/>.
        /// </summary>
        public string[] GetDropSpatialIndexQueries(TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index)
        {
            if (column.Table == null)
                column.Table = descriptor;
            return DdlFacade.CommandPerStatement(mSpecifics, new[] { new SqlDropIndex(descriptor, SqlIndex.ForSpatial(column, index), false) });
        }

        /// <summary>
        /// Get queries to perform requested operations.
        ///
        /// The queries should be executed in the same order as they returned: the columns to drop first, then the
        /// columns to add.
        /// </summary>
        /// <returns></returns>
        public string[] GetQueries()
        {
            if (mDescriptor == null || (mAddColumns == null && mDropColumns == null))
                return new string[] { };

            if (mQueries == null)
                mQueries = DdlFacade.CommandPerStatement(mSpecifics, Operations());

            return (string[])mQueries.Clone();
        }

        private List<SqlDdlStatement> Operations()
        {
            var operations = new List<SqlDdlStatement>();
            if (mDropColumns != null)
            {
                foreach (TableDescriptor.ColumnInfo column in mDropColumns)
                {
                    if (column.Table == null)
                        column.Table = mDescriptor;
                    operations.Add(new SqlDropColumn(mDescriptor, column));
                }
            }

            if (mAddColumns != null)
            {
                foreach (TableDescriptor.ColumnInfo column in mAddColumns)
                {
                    if (column.Table == null)
                        column.Table = mDescriptor;
                    operations.Add(new SqlAddColumn(mDescriptor, column));
                }
            }
            return operations;
        }
    }
}
