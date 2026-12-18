using System.Linq;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `CREATE INDEX` command.
    ///
    /// Use <see cref="SqlDbConnection.GetCreateIndexBuilder(TableDescriptor, CompositeIndex)"/> to create an instance of this object.
    /// </summary>
    public class CreateIndexBuilder : AQueryBuilder
    {
        protected string mQuery;
        protected TableDescriptor mDescriptor;
        protected CompositeIndex mIndex;

        [DocgenIgnore]
        internal protected CreateIndexBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, CompositeIndex index)
            : base(specifics)
        {
            mDescriptor = table;
            mIndex = index;
        }

        [DocgenIgnore]
        public override string Query => mQuery;

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            if (mQuery != null)
                return;

            if (mIndex.IsExcludedFor(mSpecifics.DbName))
            {
                mQuery = "";
                return;
            }

            var table = new QueryModel.SqlTableSource(mDescriptor);
            mQuery = DdlFacade.OneCommand(mSpecifics, new QueryModel.SqlCreateIndex(mDescriptor, QueryModel.SqlIndex.FromComposite(table, mIndex)));
        }

        protected virtual void HandleCompositeIndexColumns(StringBuilder builder, CompositeIndex index)
        {
            for (int i = 0; i < index.Fields.Count; i++)
            {
                var field = index.Fields[i];

                var name = mDescriptor.FirstOrDefault(c => c.ID == field.Name || c.Name == field.Name)?.Name ?? field.Name;

                if (i > 0)
                    builder.Append(", ");
                if (field.JsonPath != null)
                    builder.Append(mSpecifics.JsonExtract(name, field.JsonPath, field.JsonType, true));
                else if (field.Function != null)
                    builder.Append(mSpecifics.GetSqlFunction(field.Function.Value, new string[] { name }));
                else
                    builder.Append(name);
                if (field.Direction == SortDir.Desc)
                    builder.Append(" DESC");
            }
        }
    }
}