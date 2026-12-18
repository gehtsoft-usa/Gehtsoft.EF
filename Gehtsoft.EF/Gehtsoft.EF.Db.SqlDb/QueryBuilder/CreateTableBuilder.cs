using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Entities;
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
        protected virtual TableDdlBuilder DdlBuilder { get; set; }
        protected readonly List<TableDescriptor> mDescriptors = new List<TableDescriptor>();
        protected string mQuery;

        [DocgenIgnore]
        public override string Query => mQuery;

        internal protected CreateTableBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor tableDescriptor) : base(specifics)
        {
            mSpecifics = specifics;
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
            mQuery = DdlFacade.OneCommand(mSpecifics, mDescriptors.Select(descriptor => (QueryModel.SqlDdlStatement)new QueryModel.SqlCreateTable(descriptor)));
        }

        protected virtual void HandleCompositeIndex(StringBuilder builder, TableDescriptor descriptor, CompositeIndex index)
        {
            if (index.IsExcludedFor(mSpecifics.DbName))
                return;

            if (!mSpecifics.SupportFunctionsInIndexes && index.HasFunction)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

            builder.Append("\r\n");
            builder.Append(mSpecifics.PreQueryInBlock);

            builder
                .Append("CREATE INDEX ")
                .Append(mSpecifics.IndexName(descriptor.Name, index.Name))
                .Append(" ON ")
                .Append(descriptor.Name)
                .Append('(');
            HandleCompositeIndexColumns(builder, descriptor, index);
            builder.Append(")");
            if (mSpecifics.TerminateWithSemicolon)
                builder.Append(';');
            builder.Append(mSpecifics.PostQueryInBlock);
        }

        protected virtual void HandleCompositeIndexColumns(StringBuilder builder, TableDescriptor descriptor, CompositeIndex index)
        {
            for (int i = 0; i < index.Fields.Count; i++)
            {
                var field = index.Fields[i];
                var name = descriptor.FirstOrDefault(c => c.ID == field.Name || c.Name == field.Name)?.Name ?? field.Name;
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