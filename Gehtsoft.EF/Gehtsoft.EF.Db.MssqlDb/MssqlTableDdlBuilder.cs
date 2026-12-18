using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.MssqlDb
{
    /// <summary>
    /// The spatial indexes of a SQL Server geometry column as the create path writes them.
    ///
    /// Kept for compatibility only: the DDL is rendered by the SQL Server generator. To be removed.
    /// </summary>
    public class MssqlTableDdlBuilder
    {
        private readonly SqlDbLanguageSpecifics mSpecifics;

        public MssqlTableDdlBuilder(SqlDbLanguageSpecifics specifics)
        {
            mSpecifics = specifics;
        }

        /// <summary>
        /// Appends the statements that create the spatial indexes of the column (the column must belong to a table).
        /// SQL Server needs a bounding box for each; an index without one is not supported.
        /// </summary>
        public void HandleGeometryAfterQuery(StringBuilder builder, TableDescriptor.ColumnInfo column)
        {
            foreach (var index in column.Geometry.Indexes)
            {
                foreach (SqlDdlStep step in mSpecifics.Generator.DdlSteps(new SqlCreateIndex(column.Table, SqlIndex.ForSpatial(column, index))))
                {
                    builder.Append("\r\n").Append(step.Text);
                    if (mSpecifics.TerminateWithSemicolon)
                        builder.Append(';');
                }
            }
        }
    }
}
