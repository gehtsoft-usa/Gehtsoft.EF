using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// One item of the `SELECT` query resultset.
    /// </summary>
    public class SelectQueryBuilderResultsetItem
    {
        private string mExpression;
        private readonly Func<SqlExpr, string> mRender;

        /// <summary>
        /// The raw SQL expression
        /// </summary>
        public string Expression => mExpression ?? (mExpression = SelectQueryBuilder.ColumnText(Node) ?? mRender?.Invoke(Node));

        /// <summary>
        /// Alias
        /// </summary>
        public string Alias => Column.Name;

        /// <summary>
        /// The flag indicating whether the expression is an aggregate expression
        /// </summary>
        public bool IsAggregate { get; }

        /// <summary>
        /// Column type.
        /// </summary>
        public DbType DbType { get; }

        internal SelectQueryBuilderResultsetItem(string expression, string alias, bool aggregate, DbType type)
            : this(ConditionBuilder.Text(expression, false, aggregate), expression, alias, aggregate, type)
        {
        }

        // expression: the text; null for a node, whose text is made when it is read (by render for an expression)
        internal SelectQueryBuilderResultsetItem(SqlExpr node, string expression, string alias, bool aggregate, DbType type, Func<SqlExpr, string> render = null)
            : this(node, expression, new SqlResultColumn(node, alias, type), aggregate, type, render)
        {
        }

        // the column given: one named after its source (an entity read, Phase 9 step 1)
        internal SelectQueryBuilderResultsetItem(SqlExpr node, string expression, SqlResultColumn column, bool aggregate, DbType type, Func<SqlExpr, string> render = null)
        {
            Node = node;
            mRender = render;
            mExpression = expression;
            IsAggregate = aggregate;
            DbType = type;
            Column = column;
        }

        // The expression as a node of the model (Phase 2); Expression is its text in transitional names.
        internal SqlExpr Node { get; }

        // The column of the result this item is (Phase 4, step 5): one object for the life of the builder, in every
        // statement built from it, so that a reader holds it and the compiled command gives its ordinal.
        internal SqlResultColumn Column { get; }
    }

    /// <summary>
    /// The results of the `SELECT` query.
    /// </summary>
    public class SelectQueryBuilderResultset : IEnumerable<SelectQueryBuilderResultsetItem>
    {
        private readonly List<SelectQueryBuilderResultsetItem> mList = new List<SelectQueryBuilderResultsetItem>();

        /// <summary>
        /// The number of columns in a resultset.
        /// </summary>
        public int Count => mList.Count;

        /// <summary>
        /// Gets column by its index.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public SelectQueryBuilderResultsetItem this[int index] => mList[index];

        [DocgenIgnore]
        public int AggregateCount { get; private set; } = 0;

        [DocgenIgnore]
        public IEnumerator<SelectQueryBuilderResultsetItem> GetEnumerator()
        {
            return mList.GetEnumerator();
        }

        [DocgenIgnore]
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        // the builder whose resultset this is: a change of a frozen builder throws (Phase 4, step 8)
        internal AQueryBuilder Owner { get; set; }

        internal void Add(SelectQueryBuilderResultsetItem item)
        {
            Owner?.BeforeChange();
            if (item.IsAggregate)
                AggregateCount++;
            mList.Add(item);
        }
    }

    /// <summary>
    /// One element in `GROUP BY` or `ORDER BY` clause.
    /// </summary>
    public class SelectQueryBuilderByItem
    {
        private string mExpression;

        /// <summary>
        /// The raw SQL expression.
        /// </summary>
        public string Expression => mExpression ?? (mExpression = SelectQueryBuilder.ColumnText(Node));

        /// <summary>
        /// The sorting direction.
        ///
        /// The sorting direction is ignored for `GROUP BY` clause.
        /// </summary>
        public SortDir Direction { get; internal set; }

        [DocgenIgnore]
        public SelectQueryBuilderByItem(string expression, SortDir direction = SortDir.Asc)
            : this(ConditionBuilder.Text(expression), expression, direction)
        {
        }

        // expression: the text; null for a column reference, whose text is made when it is read
        internal SelectQueryBuilderByItem(SqlExpr node, string expression, SortDir direction = SortDir.Asc)
        {
            Node = node;
            mExpression = expression;
            Direction = direction;
        }

        // The expression as a node of the model (Phase 2); Expression is its text in transitional names.
        internal SqlExpr Node { get; }
    }

    /// <summary>
    /// The list of the expressions for `GROUP BY` or `ORDER BY` clauses.
    /// </summary>
    public class SelectQueryBuilderByItemCollection : IEnumerable<SelectQueryBuilderByItem>
    {
        private readonly List<SelectQueryBuilderByItem> mList = new List<SelectQueryBuilderByItem>();

        /// <summary>
        /// Returns the number of the elements.
        /// </summary>
        public int Count => mList.Count;

        /// <summary>
        /// Returns element by its index.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public SelectQueryBuilderByItem this[int index] => mList[index];

        // the builder whose clause this is: a change of a frozen builder throws (Phase 4, step 8)
        internal AQueryBuilder Owner { get; set; }

        internal void Add(SelectQueryBuilderByItem item)
        {
            Owner?.BeforeChange();
            mList.Add(item);
        }

        [DocgenIgnore]
        public IEnumerator<SelectQueryBuilderByItem> GetEnumerator()
        {
            return mList.GetEnumerator();
        }

        [DocgenIgnore]
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    /// The query builder for `SELECT` command.
    ///
    /// Use <see cref="SqlDbConnection.GetSelectQueryBuilder(TableDescriptor)"/> to create an instance of this object.
    ///
    /// You can also use <see cref="SelectQueryTypeBinder"/> to bind the resultset of a select query to a runtime object.
    /// </summary>
    public class SelectQueryBuilder : QueryWithWhereBuilder, ISqlColumnSource, ITransitionalPrefixTarget
    {
        private const string ScalarInjectionMessage = "Query should not consists of string scalars";
        [DocgenIgnore]
        internal protected SelectQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor mainTable) : base(specifics, mainTable)
        {
            mResultset.Owner = this;
            mOrderBy.Owner = this;
            mGroupBy.Owner = this;
        }

        [DocgenIgnore]
        public new QueryBuilderEntity AddTable(TableDescriptor table, TableDescriptor.ColumnInfo connectingColumn, TableJoinType joinType, QueryBuilderEntity connectToTable, TableDescriptor.ColumnInfo connectToColumn) => base.AddTable(table, connectingColumn, joinType, connectToTable, connectToColumn);

        /// <summary>
        /// Adds a new table to the query.
        ///
        /// If auto-connection flag is set to `true` the table builder will try to connect the entity
        /// to the first entity which is related to this entity by having a foreign key to this entity
        /// or by being reference via foreign key from this entity.
        ///
        /// If the automatic connection does not product the desired result, please use disable auto-connection
        /// <see cref="QueryBuilderEntity.On"/> property of the returned object to configure the join condition.
        /// </summary>
        /// <param name="table">The table descriptor</param>
        /// <param name="autoConnect">The flag indicating whether the table needs to be auto-connected to the existing tables</param>
        /// <returns></returns>
        public new QueryBuilderEntity AddTable(TableDescriptor table, bool autoConnect = true) => base.AddTable(table, autoConnect);

        [DocgenIgnore]
        internal QueryBuilderEntity AddTable(TableDescriptor table, TableJoinType joinType) => base.AddTable(table, null, joinType, null, null);

        /// <summary>
        /// Adds a query to FROM: a select, a union or a hierarchical select, as a derived table.
        ///
        /// The [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryBuilderEntity.Table]Table[/clink] of the entity returned
        /// lists the result columns of the query, by the names the query gives them and their types; use them as the
        /// columns of the entity, for example `select.AddToResultset(entity.Table["total"], entity)` or
        /// `entity.On.Property(entity.Table["id"], entity).Eq().Property(otherColumn)`. Set the join condition with
        /// [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryBuilderEntity.On]On[/clink].
        ///
        /// The query is taken as it is now: a change of it afterwards throws, as for a subquery.
        /// </summary>
        /// <param name="query">The query; a builder that has no statement (a text-only builder) is not accepted.</param>
        /// <param name="joinType">How the query is joined; `None` for a source of its own (no `ON`).</param>
        /// <returns>The entity of the derived table.</returns>
        public QueryBuilderEntity AddTable(AQueryBuilder query, TableJoinType joinType)
        {
            if (query == null)
                throw new ArgumentNullException(nameof(query));
            if (ReferenceEquals(query, this))
                throw new ArgumentException("A query cannot be a source of its own", nameof(query));
            if (query.EmbeddedStatement() == null)
                throw new ArgumentException("The query has no statement to use as a source", nameof(query));
            SqlQueryStatement statement = query.StatementToEmbed();
            var columns = new TableDescriptor($"(query {Entities.Count})");
            IReadOnlyList<SqlResultColumn> results = statement.ResultColumns;
            for (int i = 0; i < results.Count; i++)
                columns.Add(new TableDescriptor.ColumnInfo { Name = mSpecifics.Generator.ResultName(statement, i), DbType = results[i].DbType });
            return AddSource(columns, alias => new SqlQuerySource(statement, alias), joinType);
        }

        /// <summary>
        /// The flag indicating that the query must return only distinct resultset rows.
        /// </summary>
        public bool Distinct
        {
            get => mDistinct;
            set
            {
                BeforeChange();
                mDistinct = value;
            }
        }

        private bool mDistinct;

        /// <summary>
        /// The number of rows to skip from the beginning of matching recordset.
        ///
        /// If value is `0` no rows will be skipped.
        /// </summary>
        public int Skip
        {
            get => mSkip;
            set
            {
                BeforeChange();
                mSkip = value;
            }
        }

        private int mSkip;

        /// <summary>
        /// The maximum number of the first rows to return.
        ///
        /// If value is `0` all rows will be returned.
        /// </summary>
        public int Limit
        {
            get => mLimit;
            set
            {
                BeforeChange();
                mLimit = value;
            }
        }

        private int mLimit;

        protected SelectQueryBuilderResultset mResultset = new SelectQueryBuilderResultset();

        protected ConditionBuilder mHaving = null;

        /// <summary>
        /// The condition for `HAVING` clause.
        /// </summary>
        public ConditionBuilder Having => mHaving ?? (mHaving = new ConditionBuilder(this));

        /// <summary>
        /// The resultset.
        /// </summary>
        public SelectQueryBuilderResultset Resultset => mResultset;

        /// <summary>
        /// Removes all elements from the query resultset.
        /// </summary>
        public void ResetResultset()
        {
            BeforeChange();
            mResultset = new SelectQueryBuilderResultset { Owner = this };
        }

        private int mColumnAlias = 0;

        /// <summary>
        /// Adds a raw SQL expression to the resultset.
        /// </summary>
        /// <param name="expression"></param>
        /// <param name="type"></param>
        /// <param name="isAggregate"></param>
        /// <param name="alias"></param>
        public virtual void AddExpressionToResultset(string expression, DbType type, bool isAggregate = false, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (expression.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(expression));
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }

            if (alias == null)
                alias = $"column{++mColumnAlias}";
            mResultset.Add(new SelectQueryBuilderResultsetItem(expression, alias, isAggregate, type));
        }

        /// <summary>
        /// Adds a column of the specified table to the resultset.
        ///
        /// Use this query when a table is included into the query more than once.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="entity"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }
            mResultset.Add(new SelectQueryBuilderResultsetItem(ColumnNode(column, entity), null, alias, false, column.DbType));
        }

        /// <summary>
        /// Adds a column to the resultset.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(TableDescriptor.ColumnInfo column, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }

            mResultset.Add(new SelectQueryBuilderResultsetItem(ColumnNode(column, null), null, alias, false, column.DbType));
        }

        /// <summary>
        /// Adds a column of the specified table aggregated with the specified function to the resultset.
        ///
        /// Use this query when a table is included into the query more than once.
        /// </summary>
        /// <param name="aggregate"></param>
        /// <param name="column"></param>
        /// <param name="entity"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(AggFn aggregate, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }

            if (alias == null)
                alias = $"column{++mColumnAlias}";
            SqlExpr node = ColumnNode(column, entity, out string text);
            mResultset.Add(new SelectQueryBuilderResultsetItem(Aggregate(aggregate, node), mSpecifics.GetAggFn(aggregate, text), alias, true, column.DbType));
        }

        /// <summary>
        /// Adds a column aggregated with the specified function to the resultset.
        /// </summary>
        /// <param name="aggregate"></param>
        /// <param name="column"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(AggFn aggregate, TableDescriptor.ColumnInfo column, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }

            if (alias == null)
                alias = $"column{++mColumnAlias}";
            SqlExpr node = ColumnNode(column, null, out string text);
            mResultset.Add(new SelectQueryBuilderResultsetItem(Aggregate(aggregate, node), mSpecifics.GetAggFn(aggregate, text), alias, true, column.DbType));
        }

        /// <summary>
        /// Adds an aggregate function without parameters to the resultset.
        ///
        /// Use this method to add <see cref="AggFn.Count"/> function.
        /// </summary>
        /// <param name="aggregate"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(AggFn aggregate, string alias = null)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }

            if (alias == null)
                alias = $"column{++mColumnAlias}";

            string text = mSpecifics.GetAggFn(aggregate, null);
            SqlExpr node = aggregate == AggFn.Count ? new SqlAggregate(AggFn.Count, null, false) : ConditionBuilder.Text(text, false, true);
            mResultset.Add(new SelectQueryBuilderResultsetItem(node, text, alias, true, DbType.Int32));
        }

        /// <summary>
        /// Adds the all the table columns of the specified table to the resultset.
        ///
        /// Use this method when table is used in the query more than once.
        /// </summary>
        /// <param name="table"></param>
        /// <param name="entity"></param>
        /// <param name="aliasPrefix"></param>
        public virtual void AddToResultset(TableDescriptor table, QueryBuilderEntity entity, string aliasPrefix = "")
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (aliasPrefix.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(aliasPrefix));
            }

            foreach (TableDescriptor.ColumnInfo column in table)
            {
                mResultset.Add(new SelectQueryBuilderResultsetItem(ColumnNode(column, entity), null, aliasPrefix + column.Name, false, column.DbType));
            }
        }

        /// <summary>
        /// Adds all columns of the table to the resultset.
        /// </summary>
        /// <param name="table"></param>
        /// <param name="aliasPrefix"></param>
        public virtual void AddToResultset(TableDescriptor table, string aliasPrefix = "")
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (aliasPrefix.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(aliasPrefix));
            }

            foreach (TableDescriptor.ColumnInfo column in table)
            {
                mResultset.Add(new SelectQueryBuilderResultsetItem(ColumnNode(column, null), null, aliasPrefix + column.Name, false, column.DbType));
            }
        }

        /// <summary>
        /// Adds query to resultset.
        /// </summary>
        /// <param name="query"></param>
        /// <param name="type"></param>
        /// <param name="alias"></param>
        public virtual void AddToResultset(SelectQueryBuilder query, DbType type, string alias = null)
        {
            // the query's statement is embedded (Phase 4, step 4), not its text
            SqlQueryStatement statement = query.StatementToEmbed();
            AddSubqueryToResultset(statement, query.PrepareEmbedded(statement, string.IsNullOrEmpty(query.Query)), type, alias, nameof(query));
        }

        /// <summary>
        /// Adds an expression to the resultset.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// The column has the type of the expression when it is known.
        /// </summary>
        /// <param name="expression">The expression.</param>
        /// <param name="alias">The name of the column; null to make one up.</param>
        public void AddToResultset(SqlExpr expression, string alias = null)
        {
            if (expression == null)
                throw new ArgumentNullException(nameof(expression));
            if (!string.IsNullOrEmpty(alias) && !SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries &&
                alias.ContainsScalar())
                throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            AddNodeToResultset(expression, null, expression.DbType ?? DbType.Object, expression.HasAggregate, alias);
        }

        /// <summary>
        /// Adds an expression to the order specification.
        /// </summary>
        /// <param name="expression">The expression.</param>
        /// <param name="direction">The direction.</param>
        public void AddOrderBy(SqlExpr expression, SortDir direction = SortDir.Asc)
            => mOrderBy.Add(new SelectQueryBuilderByItem(expression ?? throw new ArgumentNullException(nameof(expression)), null, direction));

        /// <summary>
        /// Adds an expression to the group specification.
        /// </summary>
        /// <param name="expression">The expression.</param>
        public void AddGroupBy(SqlExpr expression)
            => mGroupBy.Add(new SelectQueryBuilderByItem(expression ?? throw new ArgumentNullException(nameof(expression)), null, SortDir.Asc));

        /// <summary>A subquery added to the resultset; its text is checked as the text of the subquery was.</summary>
        internal void AddSubqueryToResultset(SqlQueryStatement statement, string text, DbType type, string alias, string parameterName = "query")
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (text.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, parameterName);

                if (!string.IsNullOrEmpty(alias) && alias.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(alias));
            }
            // the item's text (Expression) is the subquery's text, as it was
            AddNodeToResultset(new SqlSubquery(statement), $"({text})", type, false, alias);
        }

        /// <summary>An expression of the model added to the resultset; an alias is made up when none is given.</summary>
        internal void AddNodeToResultset(SqlExpr node, string text, DbType type, bool isAggregate, string alias)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            mResultset.Add(new SelectQueryBuilderResultsetItem(node, text, alias, isAggregate, type, n => mSpecifics.Generator.ExpressionText(n)));
        }

        protected SelectQueryBuilderByItemCollection mOrderBy = new SelectQueryBuilderByItemCollection();
        protected SelectQueryBuilderByItemCollection mGroupBy = new SelectQueryBuilderByItemCollection();

        /// <summary>
        /// Adds the specified column to order by direction.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="direction"></param>
        public virtual void AddOrderBy(TableDescriptor.ColumnInfo column, SortDir direction = SortDir.Asc)
        {
            mOrderBy.Add(new SelectQueryBuilderByItem(ColumnNode(column, null), null, direction));
        }

        /// <summary>
        /// Adds the specified column of the specified table to order by direction.
        ///
        /// Use this method when the table are used more than once in the query.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="entity"></param>
        /// <param name="direction"></param>
        public virtual void AddOrderBy(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, SortDir direction = SortDir.Asc)
        {
            mOrderBy.Add(new SelectQueryBuilderByItem(ColumnNode(column, entity), null, direction));
        }

        public bool HasOrderBy => mOrderBy.Count > 0;

        /// <summary>
        /// Adds a column of the specified table to the group specification.
        ///
        /// Use this method when the table are used more than once in the query.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="entity"></param>
        public virtual void AddGroupBy(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            mGroupBy.Add(new SelectQueryBuilderByItem(ColumnNode(column, entity), null, SortDir.Asc));
        }

        /// <summary>
        /// Adds raw SQL expression to the order.
        /// </summary>
        /// <param name="expression"></param>
        /// <param name="direction"></param>
        protected internal void AddOrderByExpr(string expression, SortDir direction = SortDir.Asc)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (expression.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(expression));
            }
            mOrderBy.Add(new SelectQueryBuilderByItem(expression, direction));
        }

        protected internal void AddGroupByExpr(string expression)
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
            {
                if (expression.ContainsScalar())
                    throw new ArgumentException(ScalarInjectionMessage, nameof(expression));
            }

            mGroupBy.Add(new SelectQueryBuilderByItem(expression, SortDir.Asc));
        }

        /// <summary>
        /// Adds the specified column to group specification.
        /// </summary>
        /// <param name="column"></param>
        public virtual void AddGroupBy(TableDescriptor.ColumnInfo column)
        {
            mGroupBy.Add(new SelectQueryBuilderByItem(ColumnNode(column, null), null, SortDir.Asc));
        }

        // The JSON extraction is a framework-generated expression containing a quoted path literal,
        // so these bypass the raw-scalar guard. All of them render the value through the same
        // SqlDbLanguageSpecifics.JsonExtract, so the resultset / order-by / group-by expressions are
        // byte-identical for the same (column, path, type) — which is what GROUP BY matching needs.
        // The text comes from the dialect first, so that it throws here as before; the node renders to the same text.
        private SqlExpr JsonExpr(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type, out string text)
        {
            SqlExpr node = ColumnNode(column, entity, out string columnText);
            text = mSpecifics.JsonExtract(columnText, jsonPath, type, false);
            return new SqlJsonValue(node, jsonPath, type);
        }

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the specified table to the resultset.
        /// </summary>
        public virtual void AddJsonValueToResultset(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type, string alias = null)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            mResultset.Add(new SelectQueryBuilderResultsetItem(JsonExpr(column, entity, jsonPath, type, out string text), text, alias, false, type));
        }

        // A geometry value/scalar expression is framework-generated (some dialects carry a quoted
        // literal), so it bypasses the raw-scalar guard, mirroring the JSON entry points above.
        // GeometryValueForm.Native selects the raw column (a server-side operand); Wkb wraps it in the
        // dialect's WKB output function so a portable byte[] comes back.
        private SqlExpr GeometryValueExpr(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, GeometryValueForm form, out string text)
        {
            SqlExpr node = ColumnNode(column, entity, out string columnText);
            if (form == GeometryValueForm.Native)
            {
                text = columnText;
                return node;
            }
            text = mSpecifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.AsBinary, columnText));
            return new SqlGeoFunction(SqlGeoFunctionId.AsBinary, a: node);
        }

        /// <summary>
        /// Adds a geometry column of the specified table to the resultset. With
        /// <see cref="GeometryValueForm.Wkb"/> (the default) the column is wrapped in the dialect's WKB
        /// output function, so a portable WKB <c>byte[]</c> is returned - the raw column is never selected
        /// (SpatiaLite stores a modified WKB BLOB, and every provider returns a different native object).
        /// With <see cref="GeometryValueForm.Native"/> the raw native geometry is selected unwrapped, for
        /// use as a server-side operand (for example a subquery feeding a geometry predicate); such a
        /// value is not portably readable on the client.
        /// </summary>
        // The column of an entity read, named after its source (<source>_<column>, decision 3 of Phase 9): the name is
        // the source's, not a text made of its alias.
        internal void AddToResultsetNamedAfterSource(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            SqlExpr node = ColumnNode(column, entity);
            mResultset.Add(new SelectQueryBuilderResultsetItem(node, null, SqlResultColumn.NamedAfter(node, entity.Source, column.Name, column.DbType), false, column.DbType));
        }

        // The geometry column of an entity read, as AddGeometryValueToResultset with its WKB form, named after its source.
        internal void AddGeometryValueNamedAfterSource(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            SqlExpr node = GeometryValueExpr(column, entity, GeometryValueForm.Wkb, out string text);
            mResultset.Add(new SelectQueryBuilderResultsetItem(node, text, SqlResultColumn.NamedAfter(node, entity.Source, column.Name, DbType.Binary), false, DbType.Binary));
        }

        public virtual void AddGeometryValueToResultset(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string alias = null, GeometryValueForm form = GeometryValueForm.Wkb)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            mResultset.Add(new SelectQueryBuilderResultsetItem(GeometryValueExpr(column, entity, form, out string text), text, alias, false,
                form == GeometryValueForm.Native ? DbType.Object : DbType.Binary));
        }

        /// <summary>
        /// Adds a geometry column of the first table in the query to the resultset (see the table-qualified
        /// overload for the <paramref name="form"/> semantics).
        /// </summary>
        public virtual void AddGeometryValueToResultset(TableDescriptor.ColumnInfo column, string alias = null, GeometryValueForm form = GeometryValueForm.Wkb)
            => AddGeometryValueToResultset(column, null, alias, form);

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the first table in the query to the resultset.
        /// </summary>
        public virtual void AddJsonValueToResultset(TableDescriptor.ColumnInfo column, string jsonPath, DbType type, string alias = null)
            => AddJsonValueToResultset(column, null, jsonPath, type, alias);

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the specified table, aggregated with
        /// the specified function, to the resultset.
        /// </summary>
        public virtual void AddJsonValueToResultset(AggFn aggregate, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type, string alias = null)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            SqlExpr node = JsonExpr(column, entity, jsonPath, type, out string text);
            mResultset.Add(new SelectQueryBuilderResultsetItem(Aggregate(aggregate, node), mSpecifics.GetAggFn(aggregate, text), alias, true, type));
        }

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the first table in the query,
        /// aggregated with the specified function, to the resultset.
        /// </summary>
        public virtual void AddJsonValueToResultset(AggFn aggregate, TableDescriptor.ColumnInfo column, string jsonPath, DbType type, string alias = null)
            => AddJsonValueToResultset(aggregate, column, null, jsonPath, type, alias);

        /// <summary>
        /// Orders the query by the value at a JSON path inside a JSON column of the specified table.
        /// </summary>
        public virtual void AddJsonValueToOrderBy(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type, SortDir direction = SortDir.Asc)
            => mOrderBy.Add(new SelectQueryBuilderByItem(JsonExpr(column, entity, jsonPath, type, out string text), text, direction));

        /// <summary>
        /// Orders the query by the value at a JSON path inside a JSON column of the first table in the query.
        /// </summary>
        public virtual void AddJsonValueToOrderBy(TableDescriptor.ColumnInfo column, string jsonPath, DbType type, SortDir direction = SortDir.Asc)
            => AddJsonValueToOrderBy(column, null, jsonPath, type, direction);

        /// <summary>
        /// Groups the query by the value at a JSON path inside a JSON column of the specified table.
        /// </summary>
        public virtual void AddJsonValueToGroupBy(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type)
            => mGroupBy.Add(new SelectQueryBuilderByItem(JsonExpr(column, entity, jsonPath, type, out string text), text, SortDir.Asc));

        /// <summary>
        /// Groups the query by the value at a JSON path inside a JSON column of the first table in the query.
        /// </summary>
        public virtual void AddJsonValueToGroupBy(TableDescriptor.ColumnInfo column, string jsonPath, DbType type)
            => AddJsonValueToGroupBy(column, null, jsonPath, type);

        // A geometry scalar (measurement or accessor) is a framework-generated expression, so it bypasses
        // the raw-scalar guard. All of resultset / order-by / group-by render through this one method, so
        // the same (column, op, parameter, tolerance) produces a byte-identical expression - which GROUP BY
        // matching needs. When parameterName is given (a binary op like Distance), the other geometry is a
        // WKB parameter wrapped in the dialect constructor; bind it as a byte[].
        private SqlExpr GeometryScalarExpr(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, SqlGeoFunctionId op, string parameterName, double tolerance, out string text)
        {
            SqlExpr node = ColumnNode(column, entity, out string columnText);
            string b = parameterName == null ? null : mSpecifics.GeometryFunction(new GeoFunctionRequest(
                SqlGeoFunctionId.FromWkb, parameter: mSpecifics.ParameterInQueryPrefix + parameterName, srid: column.Geometry.Srid));
            text = mSpecifics.GeometryFunction(new GeoFunctionRequest(op, a: columnText, b: b, tolerance: tolerance));
            // the parameter is named with the prefix always added, as the text above does
            SqlExpr wkb = parameterName == null ? null : new SqlGeoFunction(SqlGeoFunctionId.FromWkb,
                parameter: new SqlParam(mSpecifics.ParameterInQueryPrefix + parameterName), srid: column.Geometry.Srid);
            return new SqlGeoFunction(op, a: node, b: wkb, tolerance: tolerance);
        }

        /// <summary>
        /// Adds a geometry scalar (measurement or accessor - area, length, distance, X, Y, ...) over a
        /// geometry column of the specified table to the resultset, projected as an ordinary value. For a
        /// binary measurement (<see cref="SqlGeoFunctionId.Distance"/>) pass <paramref name="parameterName"/>
        /// for the second geometry (a WKB <c>byte[]</c> parameter); leave it null for a unary scalar.
        /// </summary>
        public virtual void AddGeometryScalarToResultset(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, DbType type, string alias = null, string parameterName = null, double tolerance = 0)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            mResultset.Add(new SelectQueryBuilderResultsetItem(GeometryScalarExpr(column, entity, op, parameterName, tolerance, out string text), text, alias, false, type));
        }

        /// <summary>
        /// Adds a geometry scalar over a geometry column of the first table in the query to the resultset.
        /// </summary>
        public virtual void AddGeometryScalarToResultset(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, DbType type, string alias = null, string parameterName = null, double tolerance = 0)
            => AddGeometryScalarToResultset(op, column, null, type, alias, parameterName, tolerance);

        /// <summary>
        /// Adds a geometry scalar over a geometry column of the specified table, aggregated with the
        /// specified function, to the resultset (for example <c>AVG(Area(col))</c>).
        /// </summary>
        public virtual void AddGeometryScalarToResultset(AggFn aggregate, SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, DbType type, string alias = null, string parameterName = null, double tolerance = 0)
        {
            if (alias == null)
                alias = $"column{++mColumnAlias}";
            SqlExpr node = GeometryScalarExpr(column, entity, op, parameterName, tolerance, out string text);
            mResultset.Add(new SelectQueryBuilderResultsetItem(Aggregate(aggregate, node), mSpecifics.GetAggFn(aggregate, text), alias, true, type));
        }

        /// <summary>
        /// Adds an aggregated geometry scalar over a geometry column of the first table in the query to the resultset.
        /// </summary>
        public virtual void AddGeometryScalarToResultset(AggFn aggregate, SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, DbType type, string alias = null, string parameterName = null, double tolerance = 0)
            => AddGeometryScalarToResultset(aggregate, op, column, null, type, alias, parameterName, tolerance);

        /// <summary>
        /// Orders the query by a geometry scalar over a geometry column of the specified table (for example
        /// order-by-distance for a nearest-neighbour query).
        /// </summary>
        public virtual void AddGeometryScalarToOrderBy(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, SortDir direction = SortDir.Asc, string parameterName = null, double tolerance = 0)
            => mOrderBy.Add(new SelectQueryBuilderByItem(GeometryScalarExpr(column, entity, op, parameterName, tolerance, out string text), text, direction));

        /// <summary>
        /// Orders the query by a geometry scalar over a geometry column of the first table in the query.
        /// </summary>
        public virtual void AddGeometryScalarToOrderBy(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, SortDir direction = SortDir.Asc, string parameterName = null, double tolerance = 0)
            => AddGeometryScalarToOrderBy(op, column, null, direction, parameterName, tolerance);

        /// <summary>
        /// Groups the query by a geometry scalar over a geometry column of the specified table. The
        /// grouping expression is byte-identical to the same scalar added to the resultset.
        /// </summary>
        public virtual void AddGeometryScalarToGroupBy(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string parameterName = null, double tolerance = 0)
            => mGroupBy.Add(new SelectQueryBuilderByItem(GeometryScalarExpr(column, entity, op, parameterName, tolerance, out string text), text, SortDir.Asc));

        /// <summary>
        /// Groups the query by a geometry scalar over a geometry column of the first table in the query.
        /// </summary>
        public virtual void AddGeometryScalarToGroupBy(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, string parameterName = null, double tolerance = 0)
            => AddGeometryScalarToGroupBy(op, column, null, parameterName, tolerance);

        internal override SqlQueryStatement EmbeddedStatement() => BuildStatement(true);

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            CompiledCommand command = mSpecifics.Generator.Compile(BuildStatement(true), CompileOptions);
            mQuery = command.Text;
            CompiledPrefix = command.Prefix;
            Compiled = command;
        }

        /// <summary>The query without paging (the dialect builders that page by themselves start from it).</summary>
        [DocgenIgnore]
        public virtual StringBuilder PrepareSelectQueryCore() => new StringBuilder(CompileCore().Text);

        /// <summary>The query without paging, compiled; it sets <see cref="AQueryBuilder.CompiledPrefix"/>.</summary>
        internal CompiledCommand CompileCore()
        {
            CompiledCommand command = mSpecifics.Generator.Compile(BuildStatement(false), SqlCompileOptions.Facade);
            CompiledPrefix = command.Prefix;
            return command;
        }

        // The prefix of a text subquery of this query (an MSSQL CTE).
        private string mTransitionalPrefix;

        void ITransitionalPrefixTarget.TakePrefix(string prefix) => mTransitionalPrefix = prefix;

        /// <summary>
        /// The statement of the model the builder describes (Phase 2, step 2). Built anew on each call from the
        /// builder's state; it shares the sources of the builder, so their transitional names stay what
        /// <see cref="GetAlias"/> returned.
        /// </summary>
        internal SqlSelect BuildStatement(bool paging)
        {
            var select = new SqlSelect { TransitionalPrefix = mTransitionalPrefix, NeedsLowering = NeedsLowering, NormalizesBooleans = NormalizesBooleans };
            for (int i = 0; i < mEntities.Count; i++)
            {
                QueryBuilderEntity entity = mEntities[i];
                bool join = i > 0 && entity.JoinType != TableJoinType.None;
                select.From.Add(new SqlFromItem(entity.Source, join ? entity.JoinType : TableJoinType.None, join ? entity.On.Expression : null));
            }
            foreach (SelectQueryBuilderResultsetItem item in mResultset)
                select.Columns.Add(item.Column);
            // as before: DISTINCT only with a resultset
            select.Distinct = Distinct && mResultset.Count > 0;
            select.Where = Where.Expression;
            foreach (SelectQueryBuilderByItem item in mGroupBy)
                select.GroupBy.Add(item.Node);
            select.Having = Having.Expression;
            foreach (SelectQueryBuilderByItem item in mOrderBy)
                select.OrderBy.Add(new SqlOrderItem(item.Node, item.Direction));
            if (paging)
            {
                select.Skip = Skip;
                select.Limit = Limit;
            }
            return select;
        }

        internal SelectQueryBuilderResultsetItem ResultColumn(int index) => mResultset[index];

        // A column of a table of the query: a reference to its source, or (for a table of another query) the text of
        // its alias, which also throws as GetAlias does for a table that is not in the query.
        private SqlExpr ColumnNode(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, out string text)
        {
            text = GetAlias(column, entity);
            return ((ISqlColumnSource)this).ColumnReference(column, entity) ?? ConditionBuilder.Text(text);
        }

        // A column of a table of the query; its text (GetAlias's) is made only when it is read. A column of a table of
        // another query (a correlated column) is a reference to that table's source too, so that it keeps its own name
        // as a result column (no generated AS), as before.
        private SqlExpr ColumnNode(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            SqlExpr reference = ((ISqlColumnSource)this).ColumnReference(column, entity);
            if (reference != null)
                return reference;
            string text = GetAlias(column, entity);
            return entity?.Source != null ? entity.Reference(column) : ConditionBuilder.Text(text);
        }

        // The text of a column reference in transitional names: what GetAlias returned for it.
        internal static string ColumnText(SqlExpr node) =>
            node is SqlColumnRef reference ? reference.Source.TransitionalName + "." + reference.Column.Name : (node as SqlTransitionalText)?.Text;

        private static SqlExpr Aggregate(AggFn aggregate, SqlExpr node) =>
            aggregate == AggFn.None ? node : new SqlAggregate(aggregate, node, aggregate == AggFn.Count);

        SqlExpr ISqlColumnSource.ColumnReference(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
        {
            if (entity == null)
            {
                foreach (QueryBuilderEntity candidate in mEntities)
                    if (candidate.Table == column.Table)
                        return candidate.Reference(column);
                return null;
            }
            foreach (QueryBuilderEntity candidate in mEntities)
                if (candidate == entity)
                    return candidate.Reference(column);
            return null;
        }

        protected string mQuery;

        [DocgenIgnore]
        public override string Query
        {
            get { return mQuery; }
        }

        /// <summary>
        /// Returns the alias of the specified column of the specified table in the query.
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <param name="queryEntity"></param>
        /// <returns></returns>
        public override string GetAlias(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity queryEntity)
        {
            if (queryEntity == null)
            {
                foreach (QueryBuilderEntity entity1 in mEntities)
                    if (entity1.Table == columnInfo.Table)
                    {
                        queryEntity = entity1;
                        break;
                    }
            }

            if (queryEntity == null)
                throw new EfSqlException(EfExceptionCode.NoTableInQuery);

            return $"{queryEntity.Alias}.{columnInfo.Name}";
        }

        protected TableDescriptor mQueryTableDescriptor;

        protected TableDescriptor GetTableDescriptor()
        {
            if (mQueryTableDescriptor == null)
            {
                if (Query == null)
                    PrepareQuery();
                mQueryTableDescriptor = new TableDescriptor($"({Query})");
                foreach (SelectQueryBuilderResultsetItem item in mResultset)
                    mQueryTableDescriptor.Add(new TableDescriptor.ColumnInfo() { Name = item.Alias, DbType = item.DbType });
            }
            return mQueryTableDescriptor;
        }

        /// <summary>
        /// Returns the table descriptor that represents the resultset of the query.
        /// </summary>
        public TableDescriptor QueryTableDescriptor => GetTableDescriptor();
    }

    [ExcludeFromCodeCoverage]
    [Obsolete("Use Having, Where and On properties of the query builder")]
    [DocgenIgnore]
    public static class SelectQueryWithWhereBuilderBackwardCompatibilityExtension
    {
        [Obsolete("Upgrade your code to using query Having property")]
        internal static void AddHavingP(this SelectQueryBuilder builder, string leftSide, CmpOp cmpOp, string rightSide) => builder.Having.Add(LogOp.And, leftSide, cmpOp, rightSide);

        [Obsolete("Upgrade your code to using query Having property")]
        internal static void AddHavingP(this SelectQueryBuilder builder, LogOp logOp, string leftSide, CmpOp cmpOp, string rightSide) => builder.Having.Add(logOp, leftSide, cmpOp, rightSide);

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Having.Add(logOp, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Having.Add(logOp, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(logOp, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Having.Add(logOp, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Having.Add(logOp, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(logOp, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(logOp, null, cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, LogOp logOp, SelectQueryBuilderResultsetItem rsItem, CmpOp cmpOp, string parameterName = null)
        {
            // a column added as an expression has no text: its expression is compared
            if (rsItem.Expression == null)
            {
                SingleConditionBuilder side = builder.Having.Add(logOp).Expression(rsItem.Node).Is(cmpOp);
                if (parameterName != null)
                    side.Parameter(parameterName);
                return;
            }
            builder.Having.Add(logOp, rsItem.Expression, cmpOp, builder.Having.ParameterName(parameterName));
        }

        [Obsolete("Upgrade your code to using query Having property")]
        public static OpBracket AddHavingGroup(this SelectQueryBuilder builder, LogOp logOp) => builder.Having.AddGroup(logOp);

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(entity, columnInfo), cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string parameterName = null)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.ParameterName(parameterName));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, string[] parameterNames)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.ParameterList(parameterNames));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(LogOp.And, builder.Having.PropertyName(aggFn, entity, columnInfo), cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, CmpOp cmpOp, AQueryBuilder subquery)
            => builder.Having.Add(LogOp.And, null, cmpOp, builder.Having.Query(subquery));

        [Obsolete("Upgrade your code to using query Having property")]
        public static void AddHaving(this SelectQueryBuilder builder, SelectQueryBuilderResultsetItem rsItem, CmpOp cmpOp, string parameterName = null)
            => AddHaving(builder, LogOp.And, rsItem, cmpOp, parameterName);

        [Obsolete("Upgrade your code to using query Having property")]
        public static OpBracket AddHavingGroup(this SelectQueryBuilder builder) => builder.Having.AddGroup(LogOp.And);
    }

    /// <summary>
    /// A builder for the group of the parameters.
    ///
    /// Use <see cref="SqlDbLanguageSpecifics.GetParameterGroupBuilder"/> to get an instance of this class.
    /// </summary>
    public class ParameterGroupQueryBuilder : AQueryBuilder
    {
        private readonly StringBuilder mList = new StringBuilder();
        private readonly string mPrefix;

        protected internal ParameterGroupQueryBuilder(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
            mPrefix = mSpecifics.ParameterInQueryPrefix;
        }

        /// <summary>
        /// Adds a parameter.
        /// </summary>
        /// <param name="parameter"></param>
        public void AddParameter(string parameter)
        {
            if (mList.Length > 0)
                mList.Append(", ");
            if (!string.IsNullOrEmpty(mPrefix) &&
                !parameter.StartsWith(mPrefix))
                mList.Append(mPrefix);
            mList.Append(parameter);
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
        }

        [DocgenIgnore]
        public override string Query => mList.ToString();
    }

    /// <summary>
    /// The query builder for `UNION` query.
    ///
    /// Use <see cref="SqlDbConnection.GetUnionQueryBuilder(SelectQueryBuilder)"/> to get an instance of this object.
    /// </summary>
    public class UnionQueryBuilder : AQueryBuilder
    {
        private readonly List<Tuple<bool, SelectQueryBuilder>> mBuilders = new List<Tuple<bool, SelectQueryBuilder>>();
        private TableDescriptor mTableDescriptor;
        private readonly List<SelectQueryBuilderByItem> mSortOrder = new List<SelectQueryBuilderByItem>();

        protected virtual TableDescriptor GetTableDescriptor() => mTableDescriptor;

        /// <summary>
        /// Adds a query to the union.
        ///
        /// The query must:
        /// * Have the same number of columns
        /// * The columns should be name the same way
        /// * The columns should have the same data type
        /// * Order should not be defined.
        /// </summary>
        /// <param name="builder">The query to add</param>
        /// <param name="distinct">A flag indicating whether the union should take only distinct record (`true`) or all record, including duplicates (`false)</param>
        public virtual void AddQuery(SelectQueryBuilder builder, bool distinct)
        {
            if (mBuilders.Count == 0)
                mTableDescriptor = builder.QueryTableDescriptor;
            else
            {
                var td = builder.QueryTableDescriptor;
                if (td.Count != mTableDescriptor.Count)
                    throw new ArgumentException("Each query in union must have the same number of columns in resultset", nameof(builder));

                for (int i = 0; i < td.Count; i++)
                {
                    if (td[i].Name != mTableDescriptor[i].Name ||
                        td[i].DbType != mTableDescriptor[i].DbType)
                        throw new ArgumentException($"Each query should have columns with exactly the same name and type. Column {i + 1}th is different", nameof(builder));
                }
            }

            if (builder.HasOrderBy)
                throw new ArgumentException("The query should not have ORDER BY clause, use UNION to order", nameof(builder));

            BeforeChange();
            mBuilders.Add(new Tuple<bool, SelectQueryBuilder>(distinct, builder));
        }

        /// <summary>
        /// Returns the table descriptor of the query resultset.
        /// </summary>
        public TableDescriptor QueryTableDescriptor => GetTableDescriptor();

        /// <summary>
        /// Adds order by column for the union.
        ///
        /// The column must be a column of the union's resultset (see <see cref="QueryTableDescriptor"/>)
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <param name="direction"></param>
        public void AddOrderBy(TableDescriptor.ColumnInfo columnInfo, SortDir direction = SortDir.Asc)
        {
            if (columnInfo.Table != mTableDescriptor)
                throw new ArgumentException("Use resultset columns to define the sort order for UNION.", nameof(columnInfo));
            BeforeChange();
            mSortOrder.Add(new SelectQueryBuilderByItem(columnInfo.Name, direction));
        }

        private string mQuery = null;

        internal protected UnionQueryBuilder(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            Compiled = mSpecifics.Generator.Compile(BuildStatement(), CompileOptions);
            mQuery = Compiled.Text;
        }

        internal override SqlQueryStatement EmbeddedStatement() => BuildStatement();

        private SqlUnion BuildStatement()
        {
            if (mBuilders.Count < 2)
                throw new InvalidOperationException("At least two select builders must be added to the query");

            // Phase 2, step 5: a union of the parts' statements, ordered by the columns of the first part
            var union = new SqlUnion();
            foreach (Tuple<bool, SelectQueryBuilder> part in mBuilders)
                union.Parts.Add(new SqlUnionPart(part.Item2.BuildStatement(true), !part.Item1));
            SqlSelect first = union.Parts[0].Query;
            foreach (SelectQueryBuilderByItem item in mSortOrder)
            {
                SqlResultColumn column = null;
                for (int i = 0; i < first.Columns.Count && column == null; i++)
                    if (mSpecifics.Generator.ResultName(first, i) == item.Expression)
                        column = first.Columns[i];
                if (column == null)
                    throw new InvalidOperationException($"The union has no column {item.Expression} to order by");
                union.OrderBy.Add(new SqlUnionOrder(column, item.Direction));
            }
            return union;
        }

        [DocgenIgnore]
        public override string Query => mQuery;
    }
}