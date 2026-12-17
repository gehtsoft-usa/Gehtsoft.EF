using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MysqlDb
{
    /// <summary>
    /// The MySQL / MariaDB generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix,
    /// alias keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal class MysqlSqlGenerator : SqlGenerator
    {
        public MysqlSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        /// <summary>The walk of a hierarchy is not supported on MySQL / MariaDB, as before.</summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w) =>
            throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
    }
}
