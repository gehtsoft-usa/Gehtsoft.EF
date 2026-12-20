using System;
using System.Collections;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The condition builder for a single condition of entity query.
    ///
    /// Use <see cref="EntityQueryConditionBuilder.Add(LogOp)"/> to create a signle condition.
    ///
    /// Use <see cref="SingleEntityQueryConditionBuilderExtension" /> to created easier to read
    /// conditions.
    /// </summary>
    public class SingleEntityQueryConditionBuilder
    {
        private readonly LogOp mLogOp;
        private DbType? mParameterType = null;

        // When the left side is a JSON value extraction, the compared value must be encoded to the
        // form the extraction yields (bool/DateTime) before binding - see SqlDbLanguageSpecifics.JsonEncodeValue.
        private DbType? mJsonEncodeType = null;
        private CmpOp? mCmpOp;

        internal SqlExpr Left { get; set; }

        internal SqlExpr Right { get; set; }

        // The condition builder the sides are built for (WHERE or HAVING), and the path index of the query.
        private ConditionBuilder Conditions => Builder.BaseWhere.ConditionBuilder;

        private IEntityInfoProvider Paths => Builder.BaseQuery.Where.BaseWhere.EntityInfoProvider;

        internal CmpOp? Op => mCmpOp;

        [DocgenIgnore]
        public EntityQueryConditionBuilder Builder { get; }

        [DocgenIgnore]
        public SingleEntityQueryConditionBuilder(LogOp logop, EntityQueryConditionBuilder builder)
        {
            Builder = builder;
            Builder.SetCurrentSingleEntityQueryConditionBuilder(this);
            mLogOp = logop;
            Left = Right = null;
        }

        /// <summary>
        /// Always null: a value set by <c>Value</c> has no name until the query is compiled. Kept until Phase 9.
        /// </summary>
        [DocgenIgnore]
        public string ParameterName { get; private set; }

        /// <summary>
        /// Always null: values set by <c>Values</c> have no names until the query is compiled. Kept until Phase 9.
        /// </summary>
        [DocgenIgnore]
        public string[] ParameterNames { get; private set; }

        [DocgenIgnore]
        public SingleEntityQueryConditionBuilder Raw(string raw, DbType? columnType = null)
        {
            if (SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                if (raw.ContainsScalar())
                    throw new ArgumentException("Query should not consists of string scalars", nameof(raw));

            return SetSide(ConditionBuilder.Text(raw), columnType);
        }

        // Sets the current side; the type of a left side is the type a following value binds with.
        private SingleEntityQueryConditionBuilder SetSide(SqlExpr side, DbType? leftType = null)
        {
            if (mCmpOp == null)
            {
                if (Left != null)
                    throw new InvalidOperationException("Left side is already set");
                if (leftType != null)
                    mParameterType = leftType;
                Left = side;
            }
            else
            {
                if (Right != null)
                    throw new InvalidOperationException("Right side is already set");
                Right = side;
            }
            return this;
        }

        // A column of the query as a side: a reference to its source (Phase 4).
        private SingleEntityQueryConditionBuilder ColumnSide(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity)
            => SetSide(Conditions.ColumnExpression(AggFn.None, entity, column), column.DbType);

        private void Resolve(string path, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity)
        {
            if (!Paths.TryResolveColumn(path, out column, out entity))
                throw new EfSqlException(EfExceptionCode.ColumnNotFound, path);
        }

        private void Resolve(Type type, int occurrence, string name, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity)
        {
            if (!Paths.TryResolveColumn(type, occurrence, name, out column, out entity))
                throw new EfSqlException(EfExceptionCode.ColumnNotFound, name);
        }

        /// <summary>
        /// Sets the comparison operation.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        public virtual SingleEntityQueryConditionBuilder Is(CmpOp op)
        {
            if (mCmpOp != null)
                throw new InvalidOperationException("Operation is already set");
            mCmpOp = op;
            return this;
        }

        /// <summary>
        /// Sets left or right part of the expression to the property.
        /// </summary>
        /// <param name="propertyPath"></param>
        /// <returns></returns>
        public virtual SingleEntityQueryConditionBuilder Property(string propertyPath)
        {
            if (propertyPath == null)
                return SetSide(null);   // no side, as the text of a null path was

            Resolve(propertyPath, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            return ColumnSide(column, entity);
        }

        /// <summary>
        /// Sets the left or right part of the expression to the property of the specified occurrence of the specified type.
        /// </summary>
        /// <param name="name"></param>
        /// <param name="type"></param>
        /// <param name="occurrence"></param>
        /// <returns></returns>
        public virtual SingleEntityQueryConditionBuilder PropertyOf(string name, Type type = null, int occurrence = 0)
        {
            Resolve(type, occurrence, name, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            return ColumnSide(column, entity);
        }

        /// <summary>
        /// Sets the left or right part of the expression to the property of the specified occurrence of the specified type (generic version).
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name"></param>
        /// <param name="occurrence"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder PropertyOf<T>(string name, int occurrence = 0)
        {
            Resolve(typeof(T), occurrence, name, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            return ColumnSide(column, entity);
        }

        /// <summary>
        /// Sets the left or right part of the expression to a value at a JSON path inside a JSON
        /// property of the entity.
        /// </summary>
        /// <param name="propertyPath">The name of the JSON property.</param>
        /// <param name="jsonPath">The JSON path to the value, for example <c>"$.age"</c>.</param>
        /// <param name="type">The primitive type of the value at the path.</param>
        public virtual SingleEntityQueryConditionBuilder JsonProperty(string propertyPath, string jsonPath, DbType type)
        {
            Resolve(propertyPath, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            return SetJsonSide(column, entity, jsonPath, type);
        }

        /// <summary>
        /// Sets the left or right part of the expression to a value at a JSON path inside a JSON
        /// property of the specified occurrence of the specified type.
        /// </summary>
        public virtual SingleEntityQueryConditionBuilder JsonPropertyOf(string name, string jsonPath, DbType type, Type entityType = null, int occurrence = 0)
        {
            Resolve(entityType, occurrence, name, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            return SetJsonSide(column, entity, jsonPath, type);
        }

        // Renders the JSON extraction (a framework-generated expression with a quoted path literal)
        // and sets it as the current side directly, bypassing the raw-scalar guard; remembers the
        // value type so a following Value() can bind the parameter.
        private SingleEntityQueryConditionBuilder SetJsonSide(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string jsonPath, DbType type)
        {
            // the dialect is asked for the text first, so that an unsupported dialect or a bad path throws here, as before
            SqlExpr columnExpression = Conditions.ColumnExpression(AggFn.None, entity, column);
            Conditions.InfoProvider.Specifics.JsonExtract(Conditions.TextOf(columnExpression), jsonPath, type, false);
            var side = new SqlJsonValue(columnExpression, jsonPath, type);
            if (mCmpOp == null && Left == null)
                mJsonEncodeType = type;
            return SetSide(side, type);
        }

        /// <summary>
        /// Adds a complete geometry predicate (a DE-9IM topological relationship or a within-distance test)
        /// between a geometry property and a bound WKB geometry, as a standalone boolean condition. The
        /// operand is bound internally under a generated parameter and wrapped in the dialect's constructor;
        /// the whole predicate comes from the dialect already normalized to a boolean, so it is not followed
        /// by a comparison. For <see cref="SqlGeoPredicateId.DWithin"/> pass the distance.
        /// </summary>
        /// <param name="name">The geometry property name.</param>
        /// <param name="op">The predicate.</param>
        /// <param name="operandWkb">The other geometry as WKB (bound as a <c>byte[]</c> parameter).</param>
        /// <param name="entityType">The entity type owning the property (null = the main entity).</param>
        /// <param name="occurrence">The occurrence of the entity type in the query.</param>
        /// <param name="distance">The distance bound for <see cref="SqlGeoPredicateId.DWithin"/>.</param>
        public virtual SingleEntityQueryConditionBuilder GeoPredicateOf(string name, SqlGeoPredicateId op, byte[] operandWkb, Type entityType = null, int occurrence = 0, double distance = 0)
        {
            SqlExpr column = ResolveGeo(name, entityType, occurrence, out SqlDbLanguageSpecifics specifics, out string a, out int srid);
            var operand = new SqlValue(operandWkb, DbType.Binary);
            string b = specifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb, parameter: Conditions.TextOf(operand), srid: srid));
            specifics.GeometryPredicate(new GeoPredicateRequest(op, a, b, distance));
            var wkb = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: operand, srid: srid);
            return SetGeoSide(new SqlGeoPredicate(op, column, wkb, distance));
        }

        /// <summary>
        /// Adds a complete geometry predicate between a geometry property and the geometry produced by a
        /// subquery. The subquery must yield a <b>native</b> geometry (projected with
        /// <see cref="GeometryValueForm.Native"/>) - it is passed to the predicate as-is, with no constructor
        /// wrapping. For <see cref="SqlGeoPredicateId.DWithin"/> pass the distance.
        /// </summary>
        public virtual SingleEntityQueryConditionBuilder GeoPredicateOf(string name, SqlGeoPredicateId op, AQueryBuilder nativeSubquery, Type entityType = null, int occurrence = 0, double distance = 0)
        {
            SqlExpr column = ResolveGeo(name, entityType, occurrence, out SqlDbLanguageSpecifics specifics, out string a, out int _);
            SqlQueryStatement statement = nativeSubquery.StatementToEmbed();
            if (statement == null)
                nativeSubquery.PrepareQuery();
            // the dialect is asked with the text, as before; the statement is embedded (Phase 4, step 4)
            string b = statement == null ? Conditions.Query(nativeSubquery) : "(" + nativeSubquery.PrepareEmbedded(statement, true) + ")";
            specifics.GeometryPredicate(new GeoPredicateRequest(op, a, b, distance));
            return SetGeoSide(new SqlGeoPredicate(op, column, statement == null ? ConditionBuilder.Text(b) : new SqlSubquery(statement), distance));
        }

        /// <summary>
        /// Sets the current side to a geometry scalar (a measurement or accessor - Area, Length, Distance,
        /// X, Y, ...) of a geometry property, so it can be compared like any other value (for example
        /// <c>.GeoScalarOf("Shape", SqlGeoFunctionId.Area).Gt(500.0)</c>). Pass <paramref name="operandWkb"/>
        /// for the second geometry of a binary measurement (<see cref="SqlGeoFunctionId.Distance"/>); leave
        /// it null for a unary scalar. <paramref name="resultType"/> is the type the following compared value
        /// is bound as (default <see cref="DbType.Double"/>, the measurement case).
        /// </summary>
        public virtual SingleEntityQueryConditionBuilder GeoScalarOf(string name, SqlGeoFunctionId op, byte[] operandWkb = null, DbType resultType = DbType.Double, Type entityType = null, int occurrence = 0, double tolerance = 0)
        {
            SqlExpr column = ResolveGeo(name, entityType, occurrence, out SqlDbLanguageSpecifics specifics, out string a, out int srid);
            string b = null;
            SqlExpr wkb = null;
            if (operandWkb != null)
            {
                var operand = new SqlValue(operandWkb, DbType.Binary);
                b = specifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb, parameter: Conditions.TextOf(operand), srid: srid));
                wkb = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: operand, srid: srid);
            }
            specifics.GeometryFunction(new GeoFunctionRequest(op, a: a, b: b, tolerance: tolerance));
            return SetGeoSide(new SqlGeoFunction(op, a: column, b: wkb, tolerance: tolerance), resultType);
        }

        // Resolves the geometry property to its aliased column reference (identical to what the pure-SQL
        // ConditionBuilder produces) plus the dialect specifics and the declared SRID, via the Phase-5
        // resolution seam. Throws ColumnNotFound (like the Alias path) when the property is unknown.
        private SqlExpr ResolveGeo(string name, Type entityType, int occurrence, out SqlDbLanguageSpecifics specifics, out string a, out int srid)
        {
            Resolve(entityType, occurrence, name, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
            specifics = Conditions.InfoProvider.Specifics;
            SqlExpr columnExpression = Conditions.ColumnExpression(AggFn.None, entity, column);
            a = Conditions.TextOf(columnExpression);
            srid = column.Geometry?.Srid ?? 0;
            return columnExpression;
        }

        // A geometry expression is framework-generated (some carry a quoted literal - the Oracle RELATE
        // mask), so it bypasses the raw-scalar guard, setting the side directly (like SetJsonSide). For a
        // scalar, resultType lets a following comparison value bind without an explicit type.
        private SingleEntityQueryConditionBuilder SetGeoSide(SqlExpr expression, DbType? resultType = null) => SetSide(expression, resultType);

        /// <summary>
        /// Sets the left or right part of the expression to the reference to a column of another entity.
        ///
        /// This method is typically used to add references between the main query and a subquery.
        ///
        /// Use [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.ConditionEntityQueryBase.GetReference]ConditionEntityQueryBase.GetReference()[/clink]
        /// method to get a reference.
        /// </summary>
        /// <param name="reference"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Reference(ConditionEntityQueryBase.InQueryName reference)
        {
            return ColumnSide(reference.Item.Column, reference.Item.QueryEntity);
        }

        /// <summary>
        /// Sets the left or the right side of the condition to an expression.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// A value compared with it is bound with the type of the expression when it is known.
        /// </summary>
        /// <param name="expression">The expression.</param>
        public SingleEntityQueryConditionBuilder Expression(SqlExpr expression)
        {
            if (expression == null)
                throw new ArgumentNullException(nameof(expression));
            return SetSide(expression, expression.DbType);
        }

        /// <summary>
        /// Sets the left or right part of the expression the parameter.
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Parameter(string name)
        {
            if (name == null)
                return SetSide(null);   // no side, as the text of a null name was
            if (name.Length == 0)
                throw new ArgumentException("A parameter needs a name", nameof(name));
            CheckScalar(Builder.Parameter(name), nameof(name));
            return SetSide(new SqlParam(name));
        }

        // The guard of Raw, for text the builder puts into the SQL itself.
        private static void CheckScalar(string text, string parameterName)
        {
            if (SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries && text.ContainsScalar())
                throw new ArgumentException("Query should not consists of string scalars", parameterName);
        }

        /// <summary>
        /// Sets the left or right part of the expression to the parameter list.
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Parameters(string[] name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (name.Length == 0 || name.Any(string.IsNullOrEmpty))
                throw new ArgumentException("A list of parameters needs at least one name, and every parameter a name", nameof(name));
            CheckScalar(Builder.Parameters(name), nameof(name));
            return SetSide(new SqlValueList(name.Select(n => new SqlParam(n))));
        }

        /// <summary>
        /// Sets the left or right part of the expression to the query (via query builder).
        ///
        /// Query may be used with any condition, but unless the condition is `Exists` or `In`
        /// the query must return one value in one row.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="columnType"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Query(AQueryBuilder builder, DbType? columnType = null)
        {
            SqlQueryStatement statement = builder.StatementToEmbed();
            if (statement == null)
            {
                // a builder of text (raw SQL, the FTS select): it has no statement, its text is the subquery
                builder.PrepareQuery();
                string text = Builder.Query(builder);
                CheckScalar(text, nameof(builder));
                return SetSide(ConditionBuilder.Text(text), columnType);
            }
            CheckScalar(builder.PrepareEmbedded(statement, true), nameof(builder));
            return SetSide(new SqlSubquery(statement), columnType);
        }

        /// <summary>
        /// Sets the left or right part of the expression to the query (via entity query).
        /// Query may be used with any condition, but unless the condition is `Exists` or `In`
        /// the query must return one value in one row.
        /// </summary>
        /// <param name="query"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Query(SelectEntitiesQueryBase query)
        {
            SqlQueryStatement statement = Builder.BaseQuery.Embed(query, out string text);
            CheckScalar(text, nameof(query));
            SelectQueryBuilderResultsetItem firstColumn = query.ResultColumn(0);
            return SetSide(new SqlSubquery(statement), firstColumn.DbType);
        }

        /// <summary>
        /// Sets the right part of the expression to the value.
        /// </summary>
        /// <param name="value"></param>
        /// <param name="valueDbType"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Value(object value, DbType? valueDbType = null)
        {
            if (Left == null)
                throw new InvalidOperationException("Value cannot be used at the left");

            if (mParameterType == null && valueDbType != null)
                mParameterType = valueDbType;

            if (mParameterType == null)
                throw new InvalidOperationException("If parameter value is used, the parameter type must be either specified implicitly or be discoverable from the left side of the expression");

            // the value has no name until the query is compiled (Phase 4 plan, decision 1)
            ParameterName = null;

            return SetSide(new SqlValue(value, (DbType)mParameterType, mJsonEncodeType));
        }

        /// <summary>
        /// Sets the right part of the expression to the values (using the default type)
        /// </summary>
        /// <param name="values"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Values(params object[] values) => Values(null, values);

        /// <summary>
        /// Sets the right part of the expression to the values (using the specified DB type)
        /// </summary>
        /// <param name="valueDbType"></param>
        /// <param name="values"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Values(DbType? valueDbType, params object[] values)
        {
            if (Left == null)
                throw new InvalidOperationException("Values cannot be used at the left");

            if (mParameterType == null && valueDbType != null)
                mParameterType = valueDbType;

            if (mParameterType == null)
                throw new InvalidOperationException("If parameter values are used, the parameter type must be either specified implicitly or be discoverable from the left side of the expression");

            if (values.Length == 1 && (values[0] is Array arr))
            {
                values = new object[arr.Length];
                for (int i = 0; i < values.Length; i++)
                    values[i] = arr.GetValue(i);
            }
            else if (values.Length == 1 && (values[0] is ICollection coll))
            {
                values = new object[coll.Count];
                int i = 0;
                foreach (var o in coll)
                    values[i++] = o;
            }

            // the values have no names until the query is compiled (Phase 4 plan, decision 1)
            ParameterNames = null;

            DbType type = (DbType)mParameterType;
            return SetSide(new SqlValueList(values.Select(v => new SqlValue(v, type, mJsonEncodeType))));
        }

        internal protected void Push()
        {
            ConditionBuilder conditions = Conditions;
            conditions.AddExpression(mLogOp, mCmpOp == null ? Left : conditions.Comparison(Left, (CmpOp)mCmpOp, Right));
        }
    }

    /// <summary>
    /// The condition builder for WHERE and HAVING clauses of entity queries.
    ///
    /// Each individual condition in the expression is build using <see cref="SingleEntityQueryConditionBuilder"/>.
    ///
    /// Use <see cref="EntityQueryConditionBuilderExtension"/> to create an easier to read conditions.
    /// </summary>
    public class EntityQueryConditionBuilder
    {
        [DocgenIgnore]
        public ConditionEntityQueryBase BaseQuery { get; }
        internal EntityConditionBuilder BaseWhere { get; }

        internal EntityQueryConditionBuilder(ConditionEntityQueryBase query, EntityConditionBuilder builder)
        {
            BaseQuery = query;
            BaseWhere = builder;
        }

        private SingleEntityQueryConditionBuilder mCurrentBuilder = null;

        internal void SetCurrentSingleEntityQueryConditionBuilder(SingleEntityQueryConditionBuilder currentBuilder)
        {
            // a new condition is a change: it throws when it starts, not when it would be pushed (Phase 4, step 8)
            if (currentBuilder != null)
                BaseWhere.ConditionBuilder.BeforeChange();
            if (mCurrentBuilder != null)
            {
                var c = mCurrentBuilder;
                mCurrentBuilder = null;
                c.Push();
            }
            mCurrentBuilder = currentBuilder;
        }

        /// <summary>
        /// Adds one condition and connects it to the rest of the expression using the specified logical operator.
        ///
        /// Note: for the first condition only `Not` is accounted. `And` and `Or` are ignored.
        /// </summary>
        /// <param name="logOp"></param>
        /// <returns></returns>
        public SingleEntityQueryConditionBuilder Add(LogOp logOp = LogOp.And) => new SingleEntityQueryConditionBuilder(logOp, this);

        /// <summary>
        /// Adds a raw SQL expression.
        /// </summary>
        /// <param name="logOp"></param>
        /// <param name="rawExpression"></param>
        public virtual void Add(LogOp logOp, string rawExpression)
        {
            SetCurrentSingleEntityQueryConditionBuilder(null);
            BaseWhere.ConditionBuilder.Add(logOp, rawExpression);
        }

        /// <summary>
        /// Adds a condition and connects it to the previous one with the specified logical operator.
        ///
        /// Build the condition with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="logOp">The logical operator.</param>
        /// <param name="condition">The condition; a value is rejected.</param>
        public void Add(LogOp logOp, SqlExpr condition) => AddCondition(logOp, condition);

        // A condition of the model, for the library (the LINQ layer): the name keeps it apart from the string API.
        internal void AddCondition(LogOp logOp, SqlExpr condition)
        {
            SetCurrentSingleEntityQueryConditionBuilder(null);
            BaseWhere.ConditionBuilder.AddCondition(logOp, condition);
        }

        [DocgenIgnore]
        public virtual void Add(LogOp logOp, string left, CmpOp op, string right)
        {
            SetCurrentSingleEntityQueryConditionBuilder(null);
            BaseWhere.ConditionBuilder.Add(logOp, left, op, right);
        }

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string PropertyName(string propertyPath) => propertyPath == null ? null : BaseWhere.EntityInfoProvider.Alias(propertyPath, out DbType _);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string PropertyOfName(string name, Type type = null, int occurrence = 0) => BaseWhere.EntityInfoProvider.Alias(type, occurrence, name, out DbType _);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string PropertyOfName<T>(string name, int occurrence = 0) => BaseWhere.EntityInfoProvider.Alias(typeof(T), occurrence, name, out DbType _);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string ReferenceName(ConditionEntityQueryBase.InQueryName reference) => $"{reference.Item.QueryEntity.Alias}.{reference.Item.Column.Name}";

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string Value(object parameterValue, DbType dbType)
        {
            string name = BaseQuery.NextParam;
            if (parameterValue == null)
                BaseQuery.BindNull(name, dbType);
            else
                BaseQuery.Query.BindParam(name, dbType, parameterValue);
            return Parameter(name);
        }

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string Parameter(string parameterName) => BaseWhere.ConditionBuilder.ParameterName(parameterName);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string Parameters(string[] parameterNames) => BaseWhere.ConditionBuilder.ParameterList(parameterNames);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string Query(AQueryBuilder queryBuilder) => BaseWhere.ConditionBuilder.Query(queryBuilder);

        [DocgenIgnore]
        [ExcludeFromCodeCoverage]
        public virtual string Query(SelectEntitiesQueryBase query)
        {
            query.PrepareQuery();   // its values are bound when it is compiled
            BaseQuery.CopyParametersFrom(query);
            return Query(query.EntityQueryBuilder.QueryBuilder);
        }

        /// <summary>
        /// Adds a group of conditions and connects it to the already defined condition using the logical operator specified.
        ///
        /// The method returns a disposable object. The condition is considered closed when the returned object is disposed.
        /// </summary>
        /// <param name="logOp"></param>
        /// <returns></returns>
        public virtual OpBracket AddGroup(LogOp logOp = LogOp.And)
        {
            SetCurrentSingleEntityQueryConditionBuilder(null);
            var g = BaseWhere.ConditionBuilder.AddGroup(logOp);
            g.OnClose += (s, e) => this.SetCurrentSingleEntityQueryConditionBuilder(null);
            return g;
        }

        /// <summary>
        /// Adds a group of conditions and connects it to the already defined condition using the logical operator specified.
        ///
        /// The condition is defined within the action specified.
        /// </summary>
        /// <param name="logOp"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public virtual EntityQueryConditionBuilder AddGroup(LogOp logOp, Action<EntityQueryConditionBuilder> group)
        {
            using (var g = AddGroup(logOp))
                group(this);
            return this;
        }

        [DocgenIgnore]
        public override string ToString()
        {
            SetCurrentSingleEntityQueryConditionBuilder(null);
            return BaseWhere.ConditionBuilder.ToString();
        }
    }

    /// <summary>
    /// The extension methods for the entity condition builder.
    /// </summary>
    public static class EntityQueryConditionBuilderExtension
    {
        /// <summary>
        /// Starts a new single condition and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder And(this EntityQueryConditionBuilder builder) => new SingleEntityQueryConditionBuilder(LogOp.And, builder);

        /// <summary>
        /// Starts a new single negative condition and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder AndNot(this EntityQueryConditionBuilder builder) => new SingleEntityQueryConditionBuilder(LogOp.And | LogOp.Not, builder);

        /// <summary>
        /// Starts a new single condition and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Or(this EntityQueryConditionBuilder builder) => new SingleEntityQueryConditionBuilder(LogOp.Or, builder);

        /// <summary>
        /// Starts a new single condition with an expression as the first argument and connects it to the previous condition with logical and.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="builder">The condition.</param>
        /// <param name="expression">The expression.</param>
        public static SingleEntityQueryConditionBuilder Expression(this EntityQueryConditionBuilder builder, SqlExpr expression) => new SingleEntityQueryConditionBuilder(LogOp.And, builder).Expression(expression);

        /// <summary>
        /// Starts a new single negative condition and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder OrNot(this EntityQueryConditionBuilder builder) => new SingleEntityQueryConditionBuilder(LogOp.Or | LogOp.Not, builder);

        /// <summary>
        /// Starts condition that compares a property and connects it to the other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="propertyPath"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Property(this EntityQueryConditionBuilder builder, string propertyPath)
        {
            var rc = new SingleEntityQueryConditionBuilder(LogOp.And, builder);
            rc.Property(propertyPath);
            return rc;
        }

        /// <summary>
        /// Starts raw condition connects it to the other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="raw"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Raw(this EntityQueryConditionBuilder builder, string raw)
        {
            var rc = new SingleEntityQueryConditionBuilder(LogOp.And, builder);
            rc.Raw(raw);
            return rc;
        }

        /// <summary>
        /// Starts condition that compares a property of the specified type and connects it to the other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="property"></param>
        /// <param name="type"></param>
        /// <param name="occurrence"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder PropertyOf(this EntityQueryConditionBuilder builder, string property, Type type = null, int occurrence = 0)
        {
            var rc = new SingleEntityQueryConditionBuilder(LogOp.And, builder);
            rc.PropertyOf(property, type, occurrence);
            return rc;
        }

        /// <summary>
        /// Starts condition that compares a property of the specified type and connects it to the other conditions using logical and (generic version).
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="builder"></param>
        /// <param name="property"></param>
        /// <param name="occurrence"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder PropertyOf<T>(this EntityQueryConditionBuilder builder, string property, int occurrence = 0)
            => PropertyOf(builder, property, typeof(T), occurrence);

        internal static SingleEntityQueryConditionBuilder Is(this EntityQueryConditionBuilder builder, CmpOp op)
        {
            var rc = new SingleEntityQueryConditionBuilder(LogOp.And, builder);
            rc.Is(op);
            return rc;
        }

        /// <summary>
        /// Starts checks whether the query returns a non-empty resultset connects it to the other conditions using logical and. The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Exists(this EntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.Exists).Query(query);

        /// <summary>
        /// Starts checks whether the query returns a non-empty resultset connects it to the other conditions using logical and. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Exists(this EntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.Exists).Query(query);

        /// <summary>
        /// Starts checks whether the query returns an empty resultset connects it to the other conditions using logical and. The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotExists(this EntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.NotExists).Query(query);

        /// <summary>
        /// Starts checks whether the query returns an empty resultset connects it to the other conditions using logical and. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotExists(this EntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.NotExists).Query(query);

        /// <summary>
        /// Starts a new group of conditions, define it using the actions specified and connect it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder And(this EntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.AddGroup(LogOp.And, group);

        /// <summary>
        /// Starts a new group of conditions, define it using the actions specified and connect it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder Or(this EntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.AddGroup(LogOp.Or, group);

        /// <summary>
        /// Starts a new group of conditions, define it using the actions specified, negate the condition and connect it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder AndNot(this EntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.AddGroup(LogOp.And | LogOp.Not, group);

        /// <summary>
        /// Starts a new group of conditions, define it using the actions specified, negate the condition and connect it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder OrNot(this EntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.AddGroup(LogOp.Or | LogOp.Not, group);
    }

    /// <summary>
    /// The extensions methods for a single condition in the entity condition builder.
    /// </summary>
    public static class SingleEntityQueryConditionBuilderExtension
    {
        /// <summary>
        /// Sets the condition to "equals to".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Eq(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Eq);

        /// <summary>
        /// Sets the condition to "not equals to".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Neq(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Neq);

        /// <summary>
        /// Sets the condition to "less than or equals to".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Le(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Le);

        /// <summary>
        /// Sets the condition to "less than".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Ls(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Ls);

        /// <summary>
        /// Sets the condition to "greater than or equals to".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Ge(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Ge);

        /// <summary>
        /// Sets the condition to "greater than".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Gt(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Gt);

        /// <summary>
        /// Sets the condition to "like".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Like(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Like);

        /// <summary>
        /// Sets the condition to "exists (returns non-empty resulset)".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Exists(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.Exists);

        /// <summary>
        /// Sets the condition to "not exists (returns empty resultset)".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotExists(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.NotExists);

        /// <summary>
        /// Sets the condition to "in".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder In(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.In);

        /// <summary>
        /// Sets the condition to "not in".
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotIn(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.NotIn);

        /// <summary>
        /// Sets the condition to "is null".
        ///
        /// This condition does not expect the right part.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder IsNull(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.IsNull);

        /// <summary>
        /// Sets the condition to "is not null".
        ///
        /// This condition does not expect the right part.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotNull(this SingleEntityQueryConditionBuilder builder) => builder.Is(CmpOp.NotNull);

        /// <summary>
        /// Sets the condition to "equals to" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Eq(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Eq).Value(value);

        /// <summary>
        /// Sets the condition to "not equals to" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Neq(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Neq).Value(value);

        /// <summary>
        /// Sets the condition to "less than or equals to" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Le(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Le).Value(value);

        /// <summary>
        /// Sets the condition to "less than" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Ls(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Ls).Value(value);

        /// <summary>
        /// Sets the condition to "greater than or equals to" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Ge(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Ge).Value(value);

        /// <summary>
        /// Sets the condition to "greater than" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Gt(this SingleEntityQueryConditionBuilder builder, object value) => builder.Is(CmpOp.Gt).Value(value);

        /// <summary>
        /// Sets the condition to "is like" the value specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Like(this SingleEntityQueryConditionBuilder builder, string value) => builder.Is(CmpOp.Like).Value(value);

        /// <summary>
        /// Sets the condition to "exists". The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Exists(this SingleEntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.Exists).Query(query);

        /// <summary>
        /// Sets the condition to "exists" the value specified. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Exists(this SingleEntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.Exists).Query(query);

        /// <summary>
        /// Sets the condition to "not exists". The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotExists(this SingleEntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.NotExists).Query(query);

        /// <summary>
        /// Sets the condition to "not exists" the value specified. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotExists(this SingleEntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.NotExists).Query(query);

        /// <summary>
        /// Sets the condition to "in" in a sub-query. The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder In(this SingleEntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.In).Query(query);

        /// <summary>
        /// Sets the condition to "in" in a sub-query. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder In(this SingleEntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.In).Query(query);

        /// <summary>
        /// Sets the condition to "not in" in a sub-query. The query is set by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotIn(this SingleEntityQueryConditionBuilder builder, AQueryBuilder query) => builder.Is(CmpOp.NotIn).Query(query);

        /// <summary>
        /// Sets the condition to "not in" in a sub-query. The query is set by an entity query.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="query"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder NotIn(this SingleEntityQueryConditionBuilder builder, SelectEntitiesQueryBase query) => builder.Is(CmpOp.NotIn).Query(query);

        // A function over the side, as a call of the model. The dialect is asked for the text first: a function it does
        // not know leaves the side empty, as before.
        private static SqlExpr Wrap(this SingleEntityQueryConditionBuilder builder, SqlExpr arg, SqlFunctionId function, int? arg2)
        {
            ConditionBuilder conditions = builder.Builder.BaseQuery.Where.BaseWhere.ConditionBuilder;
            SqlExpr[] arguments;
            if (arg == null)
            {
                if (function != SqlFunctionId.Count)
                    throw new InvalidOperationException("Nothing to wrap");
                arguments = Array.Empty<SqlExpr>();
            }
            else if (arg2 != null)
                arguments = new SqlExpr[] { arg, new SqlLiteral(arg2.Value) };
            else
                arguments = new SqlExpr[] { arg };
            // a dynamic property is asked as the text of its value read alone (Phase 5)
            string[] texts = arguments.Select(a => conditions.TextOf(DynamicPropertyLowering.LowerCondition(a))).ToArray();
            return conditions.InfoProvider.Specifics.GetSqlFunction(function, texts) == null ? null : new SqlCall(function, arguments);
        }

        internal static SingleEntityQueryConditionBuilder Wrap(this SingleEntityQueryConditionBuilder builder, SqlFunctionId function, int? arg2 = null)
        {
            if (builder.Op == null)
                builder.Left = Wrap(builder, builder.Left, function, arg2);
            else
                builder.Right = Wrap(builder, builder.Right, function, arg2);
            return builder;
        }

        /// <summary>
        /// Wraps the left or right part by Sum function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Sum(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Sum);

        /// <summary>
        /// Wraps the left or right part by Min function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Min(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Min);

        /// <summary>
        /// Wraps the left or right part by Max function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Max(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Max);

        /// <summary>
        /// Wraps the left or right part by Avg function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Avg(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Avg);

        /// <summary>
        /// Wraps the left or right part by Count function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Count(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Count);

        /// <summary>
        /// Wraps the left or right part by ToString function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToString(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.ToString);

        /// <summary>
        /// Wraps the left or right part by ToInteger function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToInteger(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.ToInteger);

        /// <summary>
        /// Wraps the left or right part by ToDate function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToDate(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.ToDate);

        /// <summary>
        /// Wraps the left or right part by ToDouble function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToDouble(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.ToDouble);

        /// <summary>
        /// Wraps the left or right part by ToTimestamp function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToTimestamp(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.ToTimestamp);

        /// <summary>
        /// Wraps the left or right part by ToUpper function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToUpper(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Upper);

        /// <summary>
        /// Wraps the left or right part by ToLower function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder ToLower(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Lower);

        /// <summary>
        /// Wraps the left or right part by Trim function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Trim(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Trim);

        /// <summary>
        /// Wraps the left or right part by Abs function.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Abs(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Abs);

        /// <summary>
        /// Wraps argument into Year function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Year(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Year);

        /// <summary>
        /// Wraps argument into Month function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Month(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Month);

        /// <summary>
        /// Wraps argument into Day function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Day(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Day);

        /// <summary>
        /// Wraps argument into Hour function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Hour(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Hour);

        /// <summary>
        /// Wraps argument into Minute function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Minute(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Minute);

        /// <summary>
        /// Wraps argument into Second function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Second(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Second);

        /// <summary>
        /// Wraps argument into Round function
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="digitsAfterDecimalPoint"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Round(this SingleEntityQueryConditionBuilder builder, int digitsAfterDecimalPoint = 0) => builder.Wrap(SqlFunctionId.Round, digitsAfterDecimalPoint == 0 ? (int?)null : digitsAfterDecimalPoint);

        /// <summary>
        /// Wraps argument into Left function
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="characters"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Left(this SingleEntityQueryConditionBuilder builder, int characters) => builder.Wrap(SqlFunctionId.Left, characters);

        /// <summary>
        /// Wraps argument into Length function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Length(this SingleEntityQueryConditionBuilder builder) => builder.Wrap(SqlFunctionId.Length);

        /// <summary>
        /// Adds another single condition and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder And(this SingleEntityQueryConditionBuilder builder)
            => builder.Builder.Add(LogOp.And);

        /// <summary>
        /// Adds another single condition and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Or(this SingleEntityQueryConditionBuilder builder)
            => builder.Builder.Add(LogOp.Or);

        /// <summary>
        /// Adds another negative single condition and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder AndNot(this SingleEntityQueryConditionBuilder builder)
            => builder.Builder.Add(LogOp.And | LogOp.Not);

        /// <summary>
        /// Adds another negative single condition and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder OrNot(this SingleEntityQueryConditionBuilder builder)
            => builder.Builder.Add(LogOp.Or | LogOp.Not);

        /// <summary>
        /// Adds a group of the conditions defined by the actions and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder And(this SingleEntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.Builder.AddGroup(LogOp.And, group);

        /// <summary>
        /// Adds a group of the conditions defined by the actions and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder Or(this SingleEntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.Builder.AddGroup(LogOp.Or, group);

        /// <summary>
        /// Adds a group of the conditions defined by the actions, negates it and connects it to other conditions using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder AndNot(this SingleEntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.Builder.AddGroup(LogOp.And | LogOp.Not, group);

        /// <summary>
        /// Adds a group of the conditions defined by the actions, negates it and connects it to other conditions using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="group"></param>
        /// <returns></returns>
        public static EntityQueryConditionBuilder OrNot(this SingleEntityQueryConditionBuilder builder, Action<EntityQueryConditionBuilder> group)
            => builder.Builder.AddGroup(LogOp.Or | LogOp.Not, group);
    }
}