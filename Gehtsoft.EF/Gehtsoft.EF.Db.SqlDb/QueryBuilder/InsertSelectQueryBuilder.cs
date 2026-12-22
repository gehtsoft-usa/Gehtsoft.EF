using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `INSERT ... SELECT` command.
    ///
    /// Use <see cref="SqlDbConnection.GetInsertSelectQueryBuilder(TableDescriptor, SelectQueryBuilder, bool)"/> to create an instance of this object.
    /// </summary>
    public class InsertSelectQueryBuilder : AQueryBuilder
    {
        protected TableDescriptor mTable;
        protected SelectQueryBuilder mSelect;
        protected bool mIgnoreAutoIncrement;
        protected HashSet<string> mInclude;

        protected internal InsertSelectQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, SelectQueryBuilder selectQuery, bool ignoreAutoIncrement = false) : base(specifics)
        {
            mTable = table;
            mIgnoreAutoIncrement = ignoreAutoIncrement;
            mSelect = selectQuery;
            mInclude = null;
        }

        /// <summary>
        /// Sets the columns to be inserted by the statement.
        ///
        /// If this method isn't called, all columns will be added.
        /// </summary>
        /// <param name="columns"></param>
        public void IncludeOnly(params string[] columns)
        {
            BeforeChange();
            if (mInclude == null)
                mInclude = new HashSet<string>();
            foreach (string s in columns)
                if (!mInclude.Contains(s))
                    mInclude.Add(s);
        }

        /// <summary>
        /// Builds the INSERT of the rows of the select and compiles it (Phase 2, step 5). The select is built as it is
        /// now; it is not changed (on Oracle the sequence column is added to a copy).
        /// </summary>
        [DocgenIgnore]
        public override void PrepareQuery() => PrepareQuery(CompileOptions);

        internal override void PrepareQuery(SqlCompileOptions options)
        {
            SqlGenerator generator = mSpecifics.Generator;
            var insert = new SqlInsert(new SqlTableSource(mTable));
            TableDescriptor.ColumnInfo autoIncrement = null;
            foreach (TableDescriptor.ColumnInfo info in mTable)
            {
                if ((!info.Autoincrement || mIgnoreAutoIncrement) && (mInclude == null || mInclude.Contains(info.Name)))
                    insert.SourceColumns.Add(info);
                if (info.Autoincrement && !mIgnoreAutoIncrement)
                    autoIncrement = info;
            }
            insert.Source = mSelect.StatementToEmbed();
            insert.ReturnGeneratedKey = autoIncrement != null && generator.ReturnsGeneratedKeys;
            insert.IdentityMode = mIgnoreAutoIncrement && InsertQueryBuilder.HasAutoIncrementKey(mTable) ? SqlIdentityMode.Explicit : SqlIdentityMode.Generated;
            Compiled = generator.Compile(insert, options);
            mQuery = Compiled.Text;
        }

        [DocgenIgnore]
        protected string mQuery;

        [DocgenIgnore]
        public override string Query => mQuery;
    }
}

