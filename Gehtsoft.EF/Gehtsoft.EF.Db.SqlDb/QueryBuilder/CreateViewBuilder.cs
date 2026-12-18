using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `CREATE VIEW` command.
    ///
    /// Use <see cref="SqlDbConnection.GetCreateViewBuilder(string, SelectQueryBuilder)"/> to create an instance of this object.
    /// </summary>
    public class CreateViewBuilder : AQueryBuilder
    {
        private readonly string mName;
        private readonly SelectQueryBuilder mSelectQuery;
        private string mQuery;

        [DocgenIgnore]
        override public string Query => mQuery;

        [DocgenIgnore]
        internal protected CreateViewBuilder(SqlDbLanguageSpecifics specifics, string name, SelectQueryBuilder selectQuery) : base(specifics)
        {
            mName = name;
            mSelectQuery = selectQuery;
        }

        /// <summary>
        /// Builds the query: the statement on its own, on every dialect.
        /// </summary>
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;

            // the body is the select's statement, written with the DDL (Phase 4, step 4)
            mQuery = mSpecifics.Generator.CompileDdl(new SqlCreateView(mName, mSelectQuery.BuildStatement(true)), SqlScriptPackaging.BareStatement).Commands[0].Text;
        }
    }
}
