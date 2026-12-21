using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.MssqlDb
{
    /// <summary>
    /// The SQL Server generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix, alias
    /// keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal partial class MssqlSqlGenerator : SqlGenerator
    {
        public MssqlSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override SqlStatement Rewrite(SqlStatement statement, SqlCompileOptions options)
        {
            statement = base.Rewrite(statement, options);
            return statement is SqlSelect select ? OrderForPaging(select) : statement;
        }

        /// <summary>
        /// OFFSET / FETCH needs an ORDER BY. As the MSSQL builder did: a select of aggregates only is not paged; otherwise
        /// it is ordered by its first GROUP BY item, or else by the key of its first table. The builder is not changed
        /// any more (Phase 2 plan, §2.1, item 3): a new statement that shares the original's parts.
        /// </summary>
        private static SqlSelect OrderForPaging(SqlSelect select)
        {
            if ((select.Limit == 0 && select.Skip == 0) || select.OrderBy.Count > 0)
                return select;
            bool allAggregate = true;
            foreach (SqlResultColumn column in select.Columns)
                allAggregate &= column.Expression != null && column.Expression.HasAggregate;

            SqlSelect copy = SqlRewrites.CopySelect(select);
            if (allAggregate)
            {
                copy.Limit = 0;
                copy.Skip = 0;
            }
            else if (select.GroupBy.Count > 0)
                copy.OrderBy.Add(new SqlOrderItem(select.GroupBy[0]));
            else if (select.From[0].Source is SqlTableSource table && table.Table.PrimaryKey != null)
                copy.OrderBy.Add(new SqlOrderItem(new SqlColumnRef(table, table.Table.PrimaryKey)));
            else
                return select;
            return copy;
        }

        /// <summary>
        /// SQL Server takes no ORDER BY in a derived table, a CTE or a subquery unless the query is paged (OFFSET): the
        /// order of an embedded query that is not paged is dropped, as it means nothing to the query that embeds it.
        /// </summary>
        protected internal override SqlQueryStatement Embedded(SqlQueryStatement query, bool inExpression) =>
            SqlRewrites.WithoutOrderUnlessPaged(query);

        protected internal override bool ReturnsGeneratedKeys => true;

        /// <summary>
        /// As the MSSQL insert builders did: an explicit identity between SET IDENTITY_INSERT ON and OFF; the generated
        /// key read back by OUTPUT INSERTED.
        /// </summary>
        protected override void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            string table = insert.Target.Table.Name;
            if (insert.IdentityMode == SqlIdentityMode.Explicit)
            {
                w.Append("SET IDENTITY_INSERT ").Append(table).Append(" ON;").Append(System.Environment.NewLine);
                RenderInsertStatement(insert, w, null);
                w.Append(";").Append(System.Environment.NewLine);
                w.Append("SET IDENTITY_INSERT ").Append(table).Append(" OFF;").Append(System.Environment.NewLine);
                return;
            }
            TableDescriptor.ColumnInfo key = insert.ReturnGeneratedKey ? AutoIncrementColumn(insert.Target.Table) : null;
            RenderInsertStatement(insert, w, key == null ? null : "OUTPUT INSERTED." + key.Name);
        }

        protected override void RenderPaging(SqlSelect select, SqlWriter w)
        {
            if (select.Limit > 0 || select.Skip > 0)
                w.Append(" OFFSET ").Append(select.Skip).Append(" ROW");
            if (select.Limit > 0)
                w.Append(" FETCH NEXT ").Append(select.Limit).Append(" ROWS ONLY");
        }

        /// <summary>
        /// SQL Server does not allow a WITH inside a derived table: the recursive CTE goes in front of the command
        /// (the prefix of the compiled command, Phase 2 plan, rule 4) and the walk selects from it.
        /// </summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string tree = w.InternalName("hier", hierarchy, SqlHierarchySource.TreeSlot);
            string step = w.InternalName("hier", hierarchy, SqlHierarchySource.StepSlot);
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
