using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Test.Entity.Query
{
    /// <summary>
    /// The name the generator writes for a source of a query, for the tests that parse a condition alone and so have
    /// no FROM to read the alias from (Phase 8, P1b, decision 2).
    /// </summary>
    internal static class QueryAliases
    {
        /// <summary>
        /// The name of the source at the index, in the order the query added its sources.
        /// </summary>
        internal static string AliasOf(EntityQuery query, int index) => ((QueryWithWhereBuilder)query.Builder).SourceName(index);
    }
}
