using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `CREATE INDEX` command.
    ///
    /// Use <see cref="SqlDbConnection.GetCreateIndexBuilder(TableDescriptor, CompositeIndex)"/> to create an instance of this object.
    /// </summary>
    public class CreateIndexBuilder : AQueryBuilder
    {
        private string mQuery;
        private readonly TableDescriptor mDescriptor;
        private readonly CompositeIndex mIndex;

        [DocgenIgnore]
        internal protected CreateIndexBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, CompositeIndex index)
            : base(specifics)
        {
            mDescriptor = table;
            mIndex = index;
        }

        [DocgenIgnore]
        public override string Query => mQuery;

        /// <summary>
        /// Builds the query; an index excluded for this dialect gives an empty query.
        /// </summary>
        [DocgenIgnore]
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;

            if (mIndex.IsExcludedFor(mSpecifics.DbName))
            {
                mQuery = "";
                return;
            }

            mQuery = DdlFacade.OneCommand(mSpecifics, new SqlCreateIndex(mDescriptor, SqlIndex.FromComposite(new SqlTableSource(mDescriptor), mIndex)));
        }
    }
}
