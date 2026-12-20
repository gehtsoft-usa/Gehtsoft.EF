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

        /// <summary>
        /// The table alias in the query.
        /// </summary>
        public string Alias { get; internal set; }

        // The source of the statement this table is (Phase 2); its transitional name is the alias. A table, or a query
        // added by SelectQueryBuilder.AddTable(AQueryBuilder, …) (Phase 8).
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
        public TableJoinType JoinType { get; set; }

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

        [Obsolete("Use ConnectedTo properties instead")]
        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public string Expression
        {
            set
            {
                On.Add(LogOp.And, value);
            }
        }

        [Obsolete("Use On property instead")]
        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public void SetJoin(TableJoinType type, string expression)
        {
            JoinType = type;
            On.Add(LogOp.And, expression);
        }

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
        /// Returns a new table alias.
        /// <para>
        /// The alias is a placeholder that is replaced with a short name when the query runs, see
        /// [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryNames]QueryNames[/clink].
        /// </para>
        /// </summary>
        protected static string NextAlias => QueryNames.Placeholder("entity");

        protected QueryWithWhereBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor mainTable) : base(specifics)
        {
            AddTable(mainTable, false);
        }

        protected QueryBuilderEntityCollection mEntities = new QueryBuilderEntityCollection();

        /// <summary>
        /// All entities in the query.
        /// </summary>
        public QueryBuilderEntityCollection Entities => mEntities;

        protected QueryBuilderEntity AddTable(TableDescriptor table, TableJoinType joinType, QueryBuilderEntity connectedToTable, TableDescriptor.ColumnInfo connectedToColumn)
        {
            string alias = NextAlias;
            QueryBuilderEntity rentity = new QueryBuilderEntity(this)
            {
                Table = table,
                Alias = alias,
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
                Alias = alias,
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

        /// <summary>
        /// Gets the alias of the column in the query.
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <param name="queryEntity"></param>
        /// <returns></returns>
        public abstract string GetAlias(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity queryEntity);

        /// <summary>
        /// The name the generator writes for the n-th source of the query, for the tests that look for it in a text with
        /// no statement to read it from (Phase 8, decision 2). It is the name of the source in the model, which the
        /// generator writes as it is today; Phase 9 step 1 keeps the two equal.
        /// </summary>
        internal string SourceName(int index) => mEntities[index].Source.TransitionalName;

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
            new InQueryFieldReference(GetAlias(column, entity), () => (this as ISqlColumnSource)?.ColumnReference(column, entity));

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
            GetAlias(column, entity);      // a table that is not in the query throws, as GetReference does
            return (this as ISqlColumnSource)?.ColumnReference(column, entity)
                ?? throw new ArgumentException("The column is not a column of a table of this query", nameof(column));
        }
    }

    [ExcludeFromCodeCoverage]
    [Obsolete("Upgrade your code to using query Where property")]
    [DocgenIgnore]
    public static class QueryWithWhereBuilderBackwardCompatibilityExtension
    {
        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, string parameterName = null)
            => builder.Where.Add(logOp, builder.Where.PropertyName(null, columnInfo), cmpOp, (parameterName?.Contains(".") ?? false) ? parameterName : builder.Where.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, string[] parameterNames)
            => builder.Where.Add(logOp, builder.Where.PropertyName(null, columnInfo), cmpOp, builder.Where.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(logOp, builder.Where.PropertyName(null, columnInfo), cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Where.Add(logOp, builder.Where.PropertyName(entity, columnInfo), cmpOp, (parameterName?.Contains(".") ?? false) ? parameterName : builder.Where.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Where.Add(logOp, builder.Where.PropertyName(entity, columnInfo), cmpOp, builder.Where.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(logOp, builder.Where.PropertyName(entity, columnInfo), cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, LogOp logOp, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(logOp, null, cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static OpBracket AddWhereGroup(this QueryWithWhereBuilder builder, LogOp logOp) => builder.Where.AddGroup(logOp);

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, string parameterName = null)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(null, columnInfo), cmpOp, (parameterName?.Contains(".") ?? false) ? parameterName : builder.Where.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, string[] parameterNames)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(null, columnInfo), cmpOp, builder.Where.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(null, columnInfo), cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(entity, columnInfo), cmpOp, (parameterName?.Contains(".") ?? false) ? parameterName : builder.Where.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(entity, columnInfo), cmpOp, builder.Where.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(LogOp.And, builder.Where.PropertyName(entity, columnInfo), cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereFilter(this QueryWithWhereBuilder builder, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Where.Add(LogOp.And, null, cmpOp, builder.Where.Query(subquery));

        [Obsolete("Upgrade your code to using query Where property")]
        public static OpBracket AddWhereGroup(this QueryWithWhereBuilder builder) => builder.Where.AddGroup(LogOp.And);

        [Obsolete("Upgrade your code to using query Where property")]
        public static void AddWhereExpression(this QueryWithWhereBuilder builder, LogOp logOp, string rawExpression) => builder.Where.Add(logOp, rawExpression);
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
            // The target of the statement is named by the table, as GetAlias names it: the generator qualifies a
            // reference to it by the table name (SQLite does not allow an alias there), and the text of a condition
            // read alone (ToString, the dialect's text of a comparison) stays "table.column".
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

        /// <summary>
        /// Gets the alias of the column in the query.
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <param name="queryEntity"></param>
        /// <returns></returns>
        public override string GetAlias(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity queryEntity)
        {
            if (queryEntity == null)
                queryEntity = mEntities[0];

            if (queryEntity != mEntities[0])
                throw new EfSqlException(EfExceptionCode.NoTableInQuery);

            return $"{columnInfo.Table.Name}.{columnInfo.Name}";
        }
    }
}
