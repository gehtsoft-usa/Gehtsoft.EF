using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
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
        protected readonly string mTable;
        protected readonly string mName;
        protected string mQuery;
        [DocgenIgnore]
        override public string Query => mQuery;

        protected internal DropIndexBuilder(SqlDbLanguageSpecifics specifics, string table, string name) : base(specifics)
        {
            mSpecifics = specifics;
            mTable = table;
            mName = name;
        }

        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;

            mQuery = DdlFacade.OneCommand(mSpecifics, new QueryModel.SqlDropIndex(new TableDescriptor(mTable), QueryModel.SqlIndex.ByName(mName), true));
        }
    }
}