using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.SqliteDb
{
    /// <summary>
    /// The SQLite generator of the query model (CLAUDE/QUERY_MODEL): what the dialect writes in its own way.
    /// Its leaves (functions, JSON, geometry) are in the Leaves part, its DDL in the Ddl part.
    /// </summary>
    internal partial class SqliteSqlGenerator : SqlGenerator
    {
        public SqliteSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override bool ReturnsGeneratedKeys => true;

        /// <summary>As the SQLite insert builders did: the generated key read back by last_insert_rowid().</summary>
        protected override void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            RenderInsertStatement(insert, w, null);
            if (insert.ReturnGeneratedKey)
                w.Append("; select last_insert_rowid();");
        }
    }
}
