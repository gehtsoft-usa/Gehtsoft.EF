using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// The Oracle generator of the query model (CLAUDE/QUERY_MODEL). In Phase 1 it renders the standard way, with
    /// the dialect's leaves (parameter prefix, alias keyword, functions) taken from its language specifics; the
    /// dialect's own rewrites and packaging move here in Phase 2.
    /// </summary>
    internal class OracleSqlGenerator : SqlGenerator
    {
        public OracleSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }
    }
}
