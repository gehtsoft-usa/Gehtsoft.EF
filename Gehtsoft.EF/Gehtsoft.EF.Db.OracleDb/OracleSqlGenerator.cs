using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// The Oracle generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix, alias
    /// keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal class OracleSqlGenerator : SqlGenerator
    {
        public OracleSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        /// <summary>The walk of a hierarchy as CONNECT BY, as the Oracle builder wrote it.</summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string id = hierarchy.Table.PrimaryKey.Name;
            string parent = hierarchy.ParentColumn.Name;
            w.Append("SELECT ").Append(id).Append(" AS id");
            if (!hierarchy.IdOnly)
                w.Append(", ").Append(parent).Append(" AS parent, LEVEL");
            w.Append(" FROM ").Append(hierarchy.Table.Name).Append(" START WITH ");
            if (hierarchy.Root == null)
                w.Append(parent).Append(" IS NULL");
            else
            {
                w.Append(id).Append(" = ");
                RenderOperand(hierarchy.Root, PrecedenceComparison, w);
            }
            w.Append(" CONNECT BY PRIOR ").Append(id).Append(" = ").Append(parent);
        }
    }
}
