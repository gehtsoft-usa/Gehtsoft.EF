using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MssqlDb
{
    /// <summary>
    /// The SQL Server generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix, alias
    /// keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal class MssqlSqlGenerator : SqlGenerator
    {
        public MssqlSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        /// <summary>
        /// SQL Server does not allow a WITH inside a derived table: the recursive CTE goes in front of the command
        /// (the prefix of the compiled command, Phase 2 plan, rule 4) and the walk selects from it.
        /// </summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string tree = w.InternalName("hier");
            string step = w.InternalName("hier");
            string table = hierarchy.Table.Name;
            string id = hierarchy.Table.PrimaryKey.Name;
            string parent = hierarchy.ParentColumn.Name;
            string anchor = hierarchy.Root == null
                ? parent + " IS NULL"
                : id + " = " + w.Capture(() => RenderOperand(hierarchy.Root, PrecedenceComparison, w));

            string prefix;
            if (hierarchy.IdOnly)
                prefix = $"WITH {tree} (id) AS (SELECT {step}.{id} AS id FROM {table} AS {step} WHERE {anchor} " +
                         $"UNION ALL SELECT {step}.{id} AS id FROM {table} AS {step} INNER JOIN {tree} {step}tree ON {step}.{parent} = {step}tree.id) ";
            else
                prefix = $"WITH {tree} (id, parent, level) AS (SELECT {step}.{id} AS id, {step}.{parent} AS parent, 1 AS level FROM {table} AS {step} WHERE {anchor} " +
                         $"UNION ALL SELECT {step}.{id} AS id, {step}.{parent} AS parent, {step}tree.level + 1 AS level FROM {table} AS {step} " +
                         $"INNER JOIN {tree} {step}tree ON {step}.{parent} = {step}tree.id) ";
            w.SetPrefix(prefix);
            w.Append(hierarchy.IdOnly ? "SELECT DISTINCT id FROM " : "SELECT id, parent, level FROM ").Append(tree);
        }
    }
}
