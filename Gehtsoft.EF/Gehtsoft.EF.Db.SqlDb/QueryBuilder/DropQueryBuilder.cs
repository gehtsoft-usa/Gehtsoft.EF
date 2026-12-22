using System.Collections.Generic;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `DROP TABLE` command.
    ///
    /// Use <see cref="SqlDbConnection.GetDropTableBuilder(TableDescriptor)"/> to create an instance of this object.
    /// </summary>
    public class DropTableBuilder : AQueryBuilder
    {
        private string mQuery;
        private readonly List<TableDescriptor> mDescriptors = new List<TableDescriptor>();

        [DocgenIgnore]
        public override string Query => mQuery;

        [DocgenIgnore]
        internal protected DropTableBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor tableDescriptor) : base(specifics)
        {
            mDescriptors.Add(tableDescriptor);
        }

        /// <summary>
        /// Adds another table to be dropped by the same query.
        ///
        /// The tables are dropped in the order they are added; add a table before the tables it
        /// depends on via a foreign key.
        /// </summary>
        /// <param name="tableDescriptor"></param>
        public void AddTable(TableDescriptor tableDescriptor)
        {
            mDescriptors.Add(tableDescriptor);
            mQuery = null;
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;
            mQuery = DdlFacade.OneCommand(mSpecifics, mDescriptors.Select(descriptor => (SqlDdlStatement)new SqlDropTable(descriptor)));
        }
    }
}
