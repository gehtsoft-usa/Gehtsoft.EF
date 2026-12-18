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

        /// <summary>
        /// MySQL 8 (not MariaDB) rejects a subquery that reads the table being updated (error 1093: "You can't specify
        /// target table ... for update in FROM clause"). When a SET subquery scans the update target, its
        /// <c>FROM &lt;target&gt; AS &lt;alias&gt;</c> is wrapped in a derived table
        /// (<c>FROM (SELECT * FROM &lt;target&gt;) AS &lt;alias&gt;</c>): the materialized copy is no longer the target
        /// table, so the restriction does not apply, while a correlated reference to the outer <c>&lt;target&gt;.column</c>
        /// (which has no trailing <c>AS</c>) is left untouched. As the MySQL 8 update builder did.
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
