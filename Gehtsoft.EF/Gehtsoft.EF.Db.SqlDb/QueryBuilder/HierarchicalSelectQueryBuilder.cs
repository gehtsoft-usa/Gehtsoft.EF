using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `SELECT` command that selects hierarchy for self-connected tables.
    ///
    /// Use <see cref="SqlDbConnection.GetHierarchicalSelectQueryBuilder(TableDescriptor, TableDescriptor.ColumnInfo, string)"/> to create an instance of this object.
    /// </summary>
    public class HierarchicalSelectQueryBuilder : AQueryBuilder
    {
        protected TableDescriptor.ColumnInfo mReferenceColumn;
        protected TableDescriptor.ColumnInfo mPrimaryKey;
        protected TableDescriptor mDescriptor;

        protected string mRootParameterName;

        protected string mQuery;

        [DocgenIgnore]
        public override string Query
        {
            get { return mQuery; }
        }

        [DocgenIgnore]

        protected internal HierarchicalSelectQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameterName) : base(specifics)
        {
            mReferenceColumn = parentReferenceColumn;
            mPrimaryKey = table.PrimaryKey;
            mRootParameterName = rootParameterName;
            mDescriptor = table;
        }

        protected TableDescriptor mQueryTableDescriptor;

        /// <summary>
        /// Compiles the walk of the table (Phase 2, step 4): a hierarchy source, which the dialect's generator renders
        /// as a recursive CTE or CONNECT BY.
        /// </summary>
        [DocgenIgnore]
        public override void PrepareQuery() => PrepareQuery(CompileOptions);

        internal override void PrepareQuery(SqlCompileOptions options)
        {
            CompiledCommand command = mSpecifics.Generator.CompileHierarchy(Hierarchy(), options);
            mQuery = command.Text;
            CompiledPrefix = command.Prefix;
            Compiled = command;
        }

        private SqlHierarchySource Hierarchy()
        {
            // the prefix is always added to the root parameter, as before (a parameter node drops one when rendered)
            SqlExpr root = mRootParameterName == null ? null : new SqlParam(mSpecifics.Generator.ParameterInQueryPrefix + mRootParameterName);
            return new SqlHierarchySource(mDescriptor, mReferenceColumn, root, IdOnlyMode);
        }

        internal override SqlQueryStatement EmbeddedStatement() => new SqlHierarchyQuery(Hierarchy());

        public bool IdOnlyMode
        {
            get => mIdOnlyMode;
            set
            {
                BeforeChange();
                mIdOnlyMode = value;
            }
        }

        private bool mIdOnlyMode;

        protected TableDescriptor GetTableDescriptor()
        {
            if (mQueryTableDescriptor == null)
            {
                if (Query == null)
                    PrepareQuery();
                mQueryTableDescriptor = TableDescriptor.QueryResult();
                mQueryTableDescriptor.Add(new TableDescriptor.ColumnInfo() { Name = "id", DbType = mPrimaryKey.DbType });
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
