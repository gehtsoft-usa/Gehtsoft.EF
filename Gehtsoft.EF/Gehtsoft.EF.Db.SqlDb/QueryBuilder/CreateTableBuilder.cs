using System.Collections.Generic;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `CREATE TABLE` command.
    ///
    /// Use <see cref="SqlDbConnection.GetCreateTableBuilder(TableDescriptor)"/> to create an instance of this object.
    /// </summary>
    public class CreateTableBuilder : AQueryBuilder
    {
        private readonly List<TableDescriptor> mDescriptors = new List<TableDescriptor>();
        private string mQuery;

        [DocgenIgnore]
        public override string Query => mQuery;

        internal protected CreateTableBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor tableDescriptor) : base(specifics)
        {
            mDescriptors.Add(tableDescriptor);
        }

        /// <summary>
        /// Adds another table to be created by the same query.
        ///
        /// The tables are created in the order they are added; add a table before the tables
        /// that reference it via a foreign key.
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
            mQuery = DdlFacade.OneCommand(mSpecifics, mDescriptors.Select(descriptor => (SqlDdlStatement)new SqlCreateTable(descriptor)));
        }
    }
}
