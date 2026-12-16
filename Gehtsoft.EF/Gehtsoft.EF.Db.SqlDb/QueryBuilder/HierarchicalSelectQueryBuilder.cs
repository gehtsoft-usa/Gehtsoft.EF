using System.Data;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `SELECT` command that selects hierarchy for self-connected tables.
    ///
    /// Use <see cref="SqlDbConnection.GetHierarchicalSelectQueryBuilder(TableDescriptor, TableDescriptor.ColumnInfo, string)"/> to create an instance of this object.
    /// </summary>
    public abstract class HierarchicalSelectQueryBuilder : AQueryBuilder
    {
        protected TableDescriptor.ColumnInfo mReferenceColumn;
        protected TableDescriptor.ColumnInfo mPrimaryKey;
        protected TableDescriptor mDescriptor;

        protected string mRootParameterName;

        [DocgenIgnore]
        protected static string NextAlias => QueryNames.Placeholder("hier");

        protected string mQuery;

        [DocgenIgnore]
        public override string Query
        {
            get { return mQuery; }
        }

        [DocgenIgnore]

        protected HierarchicalSelectQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameterName) : base(specifics)
        {
            mReferenceColumn = parentReferenceColumn;
            mPrimaryKey = table.PrimaryKey;
            mRootParameterName = rootParameterName;
            mDescriptor = table;
        }

        protected TableDescriptor mQueryTableDescriptor;

        public bool IdOnlyMode { get; set; } = false;

        protected TableDescriptor GetTableDescriptor()
        {
            if (mQueryTableDescriptor == null)
            {
                if (Query == null)
                    PrepareQuery();
                mQueryTableDescriptor = new TableDescriptor($"({Query})")
                {
                    new TableDescriptor.ColumnInfo() { Name = "id", DbType = mPrimaryKey.DbType }
                };
                if (!IdOnlyMode)
                {
                    mQueryTableDescriptor.Add(new TableDescriptor.ColumnInfo() { Name = "parent", DbType = mReferenceColumn.DbType });
                    mQueryTableDescriptor.Add(new TableDescriptor.ColumnInfo() { Name = "level", DbType = DbType.Int32 });
                }
            }
            return mQueryTableDescriptor;
        }

        /// <summary>
        /// Returns the table descriptor that represent the `SELECT` query result.
        /// </summary>
        public TableDescriptor QueryTableDescriptor => GetTableDescriptor();
    }
}
