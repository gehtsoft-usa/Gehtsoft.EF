using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.PostgresDb
{
    /// <summary>
    /// The PostgreSQL generator of the query model (CLAUDE/QUERY_MODEL): what the dialect writes in its own way.
    /// Its leaves (functions, JSON, geometry) are in the Leaves part, its DDL in the Ddl part.
    /// </summary>
    internal partial class PostgresSqlGenerator : SqlGenerator
    {
        public PostgresSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override bool ReturnsGeneratedKeys => true;

        /// <summary>
        /// As the PostgreSQL insert builders did: the generated key read back as the last value of the column's sequence;
        /// after explicit keys, the sequence is moved to the largest key.
        /// </summary>
        protected override void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            TableDescriptor table = insert.Target.Table;
            RenderInsertStatement(insert, w, null);
            TableDescriptor.ColumnInfo key = insert.ReturnGeneratedKey ? AutoIncrementColumn(table) : null;
            if (key != null)
                w.Append("; SELECT last_value from ").Append(table.Name).Append('_').Append(key.Name).Append("_seq;");
            else if (insert.IdentityMode == SqlIdentityMode.Explicit)
            {
                string primaryKey = table.PrimaryKey.Name.ToLowerInvariant();
                w.Append("; SELECT pg_catalog.setval(pg_get_serial_sequence('").Append(table.Name).Append("', '").Append(primaryKey)
                 .Append("'), (SELECT MAX(").Append(primaryKey).Append(") FROM ").Append(table.Name).Append("));");
            }
        }
    }
}
