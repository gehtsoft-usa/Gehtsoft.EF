using System.Collections.Generic;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `DROP VIEW` command.
    ///
    /// Use <see cref="SqlDbConnection.GetDropViewBuilder(string)"/> to create an instance of this object.
    /// </summary>
    public class DropViewBuilder : AQueryBuilder
    {
        protected readonly string mName;
        protected string mQuery;

        [DocgenIgnore]
        override public string Query => mQuery;

        internal protected DropViewBuilder(SqlDbLanguageSpecifics specifics, string name) : base(specifics)
        {
            mSpecifics = specifics;
            mName = name;
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;

            mQuery = DdlFacade.OneCommand(mSpecifics, new QueryModel.SqlDropView(mName));
        }
    }
}