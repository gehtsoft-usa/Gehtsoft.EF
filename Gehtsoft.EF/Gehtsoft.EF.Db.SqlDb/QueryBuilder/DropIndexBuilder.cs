using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `DROP INDEX` command.
    ///
    /// Use <see cref="SqlDbConnection.GetDropIndexBuilder(TableDescriptor, string)"/> to create an instance of this object.
    /// </summary>
    public class DropIndexBuilder : AQueryBuilder
    {
        private readonly string mTable;
        private readonly string mName;
        private string mQuery;

        [DocgenIgnore]
        override public string Query => mQuery;

        protected internal DropIndexBuilder(SqlDbLanguageSpecifics specifics, string table, string name) : base(specifics)
        {
            mTable = table;
            mName = name;
        }

        /// <summary>
        /// Builds the query; dropping an index that does not exist is not an error.
        /// </summary>
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;
            mQuery = DdlFacade.OneCommand(mSpecifics, new SqlDropIndex(new TableDescriptor(mTable), SqlIndex.ByName(mName), true));
        }
    }
}
