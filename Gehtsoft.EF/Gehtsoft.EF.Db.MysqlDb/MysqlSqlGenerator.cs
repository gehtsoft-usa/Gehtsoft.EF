using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MysqlDb
{
    /// <summary>
    /// The MySQL / MariaDB generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix,
    /// alias keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal partial class MysqlSqlGenerator : SqlGenerator
    {
        public MysqlSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override bool ReturnsGeneratedKeys => true;

        // MySQL does not support DEFAULT VALUES; it uses empty column and value lists
        protected override string EmptyInsertClause => "() VALUES ()";

        /// <summary>
        /// As the MySQL insert builders did: the key read back by LAST_INSERT_ID() (an insert of values) or MAX of the key
        /// (an insert of a query); after an insert of a query with explicit keys, AUTO_INCREMENT is moved past them.
        /// </summary>
        protected override void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            TableDescriptor table = insert.Target.Table;
            RenderInsertStatement(insert, w, null);
            if (insert.ReturnGeneratedKey)
            {
                if (insert.Source == null)
                    w.Append("; SELECT LAST_INSERT_ID();");
                else
                    w.Append("; SELECT MAX(").Append(table.PrimaryKey.Name).Append(") FROM ").Append(table.Name).Append(';');
            }
            else if (insert.Source != null && insert.IdentityMode == SqlIdentityMode.Explicit)
            {
                w.Append("; SET @max = (SELECT MAX(").Append(table.PrimaryKey.Name).Append(")+1 FROM ").Append(table.Name).Append(')')
                 .Append("; SET @query = CONCAT('ALTER TABLE ").Append(table.Name).Append(" AUTO_INCREMENT = ', @max)")
                 .Append("; PREPARE stmt FROM @query")
                 .Append("; EXECUTE stmt")
                 .Append("; DEALLOCATE PREPARE stmt;");
            }
        }

        protected internal override SqlStatement Rewrite(SqlStatement statement, SqlCompileOptions options)
        {
            statement = base.Rewrite(statement, options);
            if (statement is SqlUpdate update && Specifics is MySql8LanguageSpecifics)
                statement = SqlRewrites.MapExpressions(update, (expr, condition) => condition ? expr : ReadTargetThroughDerivedTable(expr, update.Target.Table));
            return statement;
        }

        /// <summary>
        /// MySQL 8 (not MariaDB) rejects a subquery that reads the table being updated (error 1093: "You can't specify
        /// target table ... for update in FROM clause"). When a SET subquery scans the update target, that source is
        /// read through a derived table (<c>FROM (SELECT * FROM &lt;target&gt;) AS &lt;alias&gt;</c>): the materialized
        /// copy is no longer the target table, so the restriction does not apply, while a correlated reference to the
        /// outer target is left untouched. As the MySQL 8 update builder did, now on the statement (Phase 4, step 4).
        /// </summary>
        private static SqlExpr ReadTargetThroughDerivedTable(SqlExpr expr, TableDescriptor target)
        {
            if (expr is SqlSubquery subquery)
            {
                SqlQueryStatement query = ReadTargetThroughDerivedTable(subquery.Query, target);
                return ReferenceEquals(query, subquery.Query) ? expr : new SqlSubquery(query);
            }
            return expr.MapChildren(child => ReadTargetThroughDerivedTable(child, target));
        }

        private static SqlQueryStatement ReadTargetThroughDerivedTable(SqlQueryStatement query, TableDescriptor target)
        {
            if (!(query is SqlSelect select))
                return query;
            var mapped = (SqlSelect)SqlRewrites.MapExpressions(select, (expr, condition) => ReadTargetThroughDerivedTable(expr, target));
            bool reads = false;
            foreach (SqlFromItem item in mapped.From)
                reads |= !item.Derived && item.Source is SqlTableSource table && table.Table == target;
            if (!reads)
                return mapped;
            SqlSelect result = ReferenceEquals(mapped, select) ? SqlRewrites.CopySelect(select) : mapped;
            for (int i = 0; i < result.From.Count; i++)
                if (result.From[i].Source is SqlTableSource table && table.Table == target)
                    result.From[i] = result.From[i].AsDerived();
            return result;
        }

        /// <summary>
        /// The same for a SET subquery that is still text (a builder that produces text only): its
        /// <c>FROM &lt;target&gt; AS &lt;alias&gt;</c> becomes <c>FROM (SELECT * FROM &lt;target&gt;) AS &lt;alias&gt;</c>.
        /// </summary>
        protected internal override string TransitionalSetSubquery(TableDescriptor target, string subquery)
        {
            if (!(Specifics is MySql8LanguageSpecifics))
                return subquery;
            string from = $"FROM {target.Name} AS ";
            if (subquery.IndexOf(from, System.StringComparison.Ordinal) < 0)
                return subquery;
            return subquery.Replace(from, $"FROM (SELECT * FROM {target.Name}) AS ");
        }

        /// <summary>The walk of a hierarchy is not supported on MySQL / MariaDB, as before.</summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w) =>
            throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
    }
}
