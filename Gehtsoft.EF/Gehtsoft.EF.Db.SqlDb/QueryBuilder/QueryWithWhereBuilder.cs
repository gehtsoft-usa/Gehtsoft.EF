using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The table used in the query.
    /// </summary>
    public class QueryBuilderEntity
    {
        internal Type EntityType { get; set; }
        internal SelectEntitiesQueryBase SelectEntitiesQuery { get; set; }

        /// <summary>
        /// The table.
        /// </summary>
        public TableDescriptor Table { get; internal set; }

        // The source of the statement this table is (Phase 2). A table, or a query added by
        // SelectQueryBuilder.AddTable(AQueryBuilder, …) (Phase 8).
        internal SqlSource Source { get; set; }

        // The source as a table; null for a query.
        internal SqlTableSource TableSource => Source as SqlTableSource;

        /// <summary>
        /// A column of this entity: of its table, or a result column of its query (a column of <see cref="Table"/>, or one
        /// of the same name).
        /// </summary>
        internal SqlExpr Reference(TableDescriptor.ColumnInfo column)
        {
            if (Source is SqlTableSource table)
                return new SqlColumnRef(table, column);
            IReadOnlyList<SqlResultColumn> outputs = Source.OutputColumns;
            int index = -1;
            for (int i = 0; i < Table.Count && index < 0; i++)
                if (ReferenceEquals(Table[i], column))
                    index = i;
            for (int i = 0; i < Table.Count && index < 0; i++)
                if (string.Equals(Table[i].Name, column.Name, StringComparison.Ordinal))
                    index = i;
            if (index < 0 || index >= outputs.Count)
                throw new ArgumentException($"The column {column.Name} is not a result column of the query", nameof(column));
            return new SqlOutputRef(Source, outputs[index]);
        }

        /// <summary>
        /// How to table is connected.
        /// </summary>
        public TableJoinType JoinType
        {
            get => mJoinType;
            set
            {
                // the entity is a part of its builder: a change of a frozen builder throws
                On.BeforeChange();
                mJoinType = value;
            }
        }

        private TableJoinType mJoinType;

        /// <summary>
        /// The table to which this table is connected.
        /// </summary>
        public QueryBuilderEntity ConnectedToTable { get; set; }

        /// <summary>
        /// The field to which this table is connected.
        /// </summary>
        public TableDescriptor.ColumnInfo ConnectedToField { get; internal set; }

        /// <summary>
        /// The condition of connecting.
        /// </summary>
        public ConditionBuilder On { get; }

        internal QueryBuilderEntity(IConditionBuilderInfoProvider infoProvider)
        {
            On = new ConditionBuilder(infoProvider);
        }
    }

    /// <summary>
    /// The collection of the entities in the query.
    /// </summary>
    public class QueryBuilderEntityCollection : IEnumerable<QueryBuilderEntity>
    {
        private readonly List<QueryBuilderEntity> mList = new List<QueryBuilderEntity>();

        /// <summary>
        /// The number of entities.
        /// </summary>
        public int Count => mList.Count;

        /// <summary>
        /// Gets entity by the index.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public QueryBuilderEntity this[int index] => mList[index];

        /// <summary>
        /// Gets enumerator.
        /// </summary>
        /// <returns></returns>
        public IEnumerator<QueryBuilderEntity> GetEnumerator()
        {
            return mList.GetEnumerator();
        }

        [ExcludeFromCodeCoverage]
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        internal void Add(QueryBuilderEntity entity)
        {
            mList.Add(entity);
        }
    }

    /// <summary>
    /// The base class for all builders with the condition.
    /// </summary>
    public abstract class QueryWithWhereBuilder : AQueryBuilder, IConditionBuilderInfoProvider
    {
        /// <summary>
        /// The language rules of the connection for which this query is created.
        /// </summary>
        public SqlDbLanguageSpecifics Specifics => mSpecifics;

        protected ConditionBuilder mWhere = null;

        /// <summary>
        /// The query condition.
        /// </summary>
        public ConditionBuilder Where => mWhere ?? (mWhere = new ConditionBuilder(this));

        /// <summary>
        /// Returns the alias of the next table added: entity0, entity1 … in the order the tables are added. The
        /// generator gives a table this alias unless another table of the command has it (a subquery's).
        /// </summary>
        protected string NextAlias => "entity" + mEntities.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        protected QueryWithWhereBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor mainTable) : base(specifics)
        {
            AddTable(mainTable, false);
        }

        // A builder whose first source is not a table (a query as the main source): the derived class adds it.
        private protected QueryWithWhereBuilder(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected QueryBuilderEntityCollection mEntities = new QueryBuilderEntityCollection();

        /// <summary>
        /// All entities in the query.
        /// </summary>
        public QueryBuilderEntityCollection Entities => mEntities;

        protected QueryBuilderEntity AddTable(TableDescriptor table, TableJoinType joinType, QueryBuilderEntity connectedToTable, TableDescriptor.ColumnInfo connectedToColumn)
        {
            if (table != null && table.IsQueryResult)
                throw new ArgumentException("The result of a query is a source through AddTable(AQueryBuilder, ...) or SqlDbConnection.GetSelectQueryBuilder(AQueryBuilder), not through its QueryTableDescriptor", nameof(table));
            string alias = NextAlias;
            QueryBuilderEntity rentity = new QueryBuilderEntity(this)
            {
                Table = table,
                Source = new SqlTableSource(table, alias),
                JoinType = joinType,
                ConnectedToTable = connectedToTable,
                ConnectedToField = connectedToColumn,
            };
            BeforeChange();
            mEntities.Add(rentity);
            return rentity;
        }

        // A source that is not a table (a query, Phase 8): the table describes its result columns.
        internal QueryBuilderEntity AddSource(TableDescriptor table, Func<string, SqlSource> source, TableJoinType joinType)
        {
            string alias = NextAlias;
            QueryBuilderEntity rentity = new QueryBuilderEntity(this)
            {
                Table = table,
                Source = source(alias),
                JoinType = joinType,
            };
            BeforeChange();
            mEntities.Add(rentity);
            return rentity;
        }

        protected QueryBuilderEntity AddTable(TableDescriptor table, TableDescriptor.ColumnInfo connectingColumn, TableJoinType joinType, QueryBuilderEntity connectToTable, TableDescriptor.ColumnInfo connectToColumn)
        {
            QueryBuilderEntity entity = AddTable(table, joinType, connectToTable, connectToColumn);
            if (joinType != TableJoinType.None && connectingColumn != null && connectToTable != null && connectToColumn != null)
                entity.On.And().Property(connectingColumn, entity).Eq().Property(connectToColumn, connectToTable);
            return entity;
        }

        protected QueryBuilderEntity AddTable(TableDescriptor table, bool autoConnect = true)
        {
            TableDescriptor.ColumnInfo connectingColumn = null;
            TableJoinType joinType = TableJoinType.None;
            TableDescriptor.ColumnInfo connectToColumn = null;
            QueryBuilderEntity connectToTable = null;

            if (autoConnect)
            {
                //find a table that refers to the new added table
                //1) try to find other(fk)->(pk)this
                TableDescriptor.ColumnInfo pk = table.PrimaryKey;
                if (pk == null)
                    throw new EfSqlException(EfExceptionCode.NoPrimaryKeyInTable, table.Name);

                foreach (QueryBuilderEntity entity in mEntities)
                {
                    foreach (TableDescriptor.ColumnInfo column in entity.Table)
                    {
                        if (column.ForeignKey && column.ForeignTable == table)
                        {
                            connectingColumn = pk;
                            connectToTable = entity;
                            connectToColumn = column;
                            if (joinType == TableJoinType.None)
                                joinType = column.Nullable ? TableJoinType.Left : TableJoinType.Inner;
                        }
                    }
                }

                //2) try to find other(fk)->(this)pk
                if (connectToTable == null)
                {
                    foreach (QueryBuilderEntity entity in mEntities)
                    {
                        pk = entity.Table.PrimaryKey;
                        foreach (TableDescriptor.ColumnInfo column in table)
                        {
                            if (column.ForeignKey && column.ForeignTable == entity.Table)
                            {
                                connectingColumn = column;
                                connectToTable = entity;
                                connectToColumn = pk;
                                if (joinType == TableJoinType.None)
                                    joinType = column.Nullable ? TableJoinType.Right : TableJoinType.Inner;
                            }
                        }
                    }
                }

                if (connectToTable == null || connectToColumn == null)
                    throw new EfSqlException(EfExceptionCode.NoTableToConnect);
            }
            return AddTable(table, connectingColumn, joinType, connectToTable, connectToColumn);
        }

        // Throws when the table of the column is not in the query, as the alias of the column did (Phase 9 step 2).
        internal virtual void CheckInQuery(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
        }

        /// <summary>
        /// The name the generator writes for the n-th source of the query, for the tests that look for it in a text with
        /// no statement to read it from (Phase 8, decision 2): the name the last command compiled gave the source (the
        /// command of an outer query, for a query embedded in it), else its preferred name, which the generator gives
        /// the sources of the statement it compiles (Phase 9 step 3).
        /// </summary>
        internal string SourceName(int index)
        {
            SqlSource source = mEntities[index].Source;
            return source.WrittenName ?? source.PreferredName;
        }

        /// <summary>
        /// Gets reference to a column of the specified query table.
        ///
        /// The reference is used when a sub-query condition need to have a reference to an entity in the main query.
        /// </summary>
        /// <param name="column"></param>
        /// <returns></returns>
        public IInQueryFieldReference GetReference(TableDescriptor.ColumnInfo column) => GetReference(column, null);

        /// <summary>
        /// Gets reference to a column of the specified query table.
        ///
        /// The reference is used when a sub-query condition need to have a reference to an entity in the main query.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="entity">The table involved into the query to which the column belongs to</param>
        /// <returns></returns>
        public IInQueryFieldReference GetReference(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity) =>
            new InQueryFieldReference(Column(column, entity));

        /// <summary>
        /// Gets the expression of a column of a table of the query.
        ///
        /// Use it in an expression of this query, or of a subquery of it to refer to the row of this query. The
        /// expression names the table occurrence, not its alias.
        /// </summary>
        /// <param name="column">The column.</param>
        /// <param name="entity">The table occurrence the column belongs to; null for the first one of its table.</param>
        public SqlExpr Column(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity = null)
        {
            if (column == null)
                throw new ArgumentNullException(nameof(column));
            CheckInQuery(column, entity);      // a table that is not in the query throws
            return (this as ISqlColumnSource)?.ColumnReference(column, entity)
                ?? throw new ArgumentException("The column is not a column of a table of this query", nameof(column));
        }
    }

    /// <summary>
    /// The base class for queries with the filter where only one table is involved.
    /// </summary>
    public abstract class SingleTableQueryWithWhereBuilder : QueryWithWhereBuilder, ISqlColumnSource
    {
        protected TableDescriptor mDescriptor;
        protected string mQuery;

        /// <summary>
        /// Returns the query.
        ///
        /// Call <see cref="AQueryBuilder.PrepareQuery"/> before reading the query.
        /// </summary>
        public override string Query
        {
            get { return mQuery; }
        }

        protected SingleTableQueryWithWhereBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor tableDescriptor) : base(specifics, tableDescriptor)
        {
            mQuery = null;
            mDescriptor = tableDescriptor;
            // The target of the statement is named by the table: the generator qualifies a reference to it by the
            // table name (SQLite does not allow an alias there), and the text of a condition read alone (ToString)
            // stays "table.column".
            mEntities[0].Source = new SqlTableSource(tableDescriptor, tableDescriptor.Name);
        }

        /// <summary>The source of the target table: a statement that reads the same rows can share it.</summary>
        internal SqlTableSource Target => mEntities[0].TableSource;

        SqlExpr ISqlColumnSource.ColumnReference(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            if (entity != null && entity != mEntities[0])
                return null;
            return column.Table == mDescriptor ? new SqlColumnRef(mEntities[0].TableSource, column) : null;
        }

        /// <summary>
        /// Add where filter to find the main entity by the primary key value.
        ///
        /// The primary key value is expected in the parameter with the name of the primary key column.
        /// </summary>
        public void AddWhereFilterPrimaryKey()
        {
            if (mDescriptor.PrimaryKey == null)
                throw new InvalidOperationException("Table has no primary key");

            Where.Property(mDescriptor.PrimaryKey).Is(CmpOp.Eq).Parameter(mDescriptor.PrimaryKey.Name);
        }

        internal override void CheckInQuery(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            if (entity != null && entity != mEntities[0])
                throw new EfSqlException(EfExceptionCode.NoTableInQuery);
        }
    }
}
