using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    [DocgenIgnore]
    public interface IConditionBuilderInfoProvider
    {
        SqlDbLanguageSpecifics Specifics { get; }

        string GetAlias(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity queryEntity);

        /// <summary>
        /// Whether the owning builder suppresses the string-scalar guard on raw condition operands.
        /// See <see cref="AQueryBuilder.SuppressScalarProtection"/>.
        /// </summary>
        bool SuppressScalarProtection { get; }
    }

    /// <summary>
    /// Builder for a single condition.
    ///
    /// The builder for a single condition is returned
    /// by <see cref="ConditionBuilder"/>.
    ///
    /// Define a condition as a following:
    /// * Set the left side
    /// * Set the operation
    /// * Set the right side
    ///
    /// ```cs
    /// query.Where.Property(table["column"]).Is(CmpOp.Eq).Parameter("c1");
    /// ```
    ///
    /// Use this class to define one comparison or check within a
    /// complex condition. See <see cref="SingleConditionBuilderExtension"/>
    /// to easier and more readable definition of the condition.
    /// </summary>
    public class SingleConditionBuilder
    {
        internal ConditionBuilder Builder { get; }

        private readonly LogOp mLogOp;
        private CmpOp? mCmpOp = null;

        // The two sides as expressions of the model (Phase 2, step 1); text written by the caller is transitional text.
        internal SqlExpr Right { get; set; }

        internal SqlExpr Left { get; set; }

        internal bool HasOp => mCmpOp != null;

        internal SingleConditionBuilder(ConditionBuilder builder, LogOp logOp)
        {
            Builder = builder;
            mLogOp = logOp;
            builder.SetCurrentSignleConditionBuilder(this);
        }

        /// <summary>
        /// Adds a raw SQL code.
        /// </summary>
        /// <param name="rawExpression"></param>
        /// <returns></returns>
        public SingleConditionBuilder Raw(string rawExpression)
        {
            if (!Builder.InfoProvider.SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                if (rawExpression.ContainsScalar())
                    throw new ArgumentException("Query should not consists of string scalars", nameof(rawExpression));

            return SetSide(ConditionBuilder.Text(rawExpression));
        }

        internal SingleConditionBuilder SetSide(SqlExpr side)
        {
            if (mCmpOp == null)
                Left = side;
            else
                Right = side;
            return this;
        }

        /// <summary>
        /// Adds a property of the specified table in the query aggregated using the specified function.
        /// </summary>
        /// <param name="aggFn"></param>
        /// <param name="columnInfo"></param>
        /// <param name="entity"></param>
        /// <returns></returns>
        public SingleConditionBuilder Property(AggFn aggFn, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity) => SetSide(Builder.ColumnExpression(aggFn, entity, columnInfo));

        /// <summary>
        /// Adds a property of the first table in the query aggregated using the specified function.
        /// </summary>
        /// <param name="aggFn"></param>
        /// <param name="columnInfo"></param>
        /// <returns></returns>
        public SingleConditionBuilder Property(AggFn aggFn, TableDescriptor.ColumnInfo columnInfo) => SetSide(Builder.ColumnExpression(aggFn, null, columnInfo));

        /// <summary>
        /// Adds a property of the specified table in the query.
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <param name="entity"></param>
        /// <returns></returns>
        public SingleConditionBuilder Property(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity) => SetSide(Builder.ColumnExpression(AggFn.None, entity, columnInfo));

        /// <summary>
        /// Adds a property of the first table in the query.
        /// </summary>
        /// <param name="columnInfo"></param>
        /// <returns></returns>
        public SingleConditionBuilder Property(TableDescriptor.ColumnInfo columnInfo) => SetSide(Builder.ColumnExpression(AggFn.None, null, columnInfo));

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the specified table, extracted and
        /// cast to the specified type, as the current argument.
        ///
        /// Supported only on dialects where <see cref="SqlDbLanguageSpecifics.SupportsJson"/> is
        /// `true`; other dialects throw <see cref="EfExceptionCode.FeatureNotSupported"/>.
        /// </summary>
        /// <param name="columnInfo">The JSON column.</param>
        /// <param name="entity">The table occurrence the column belongs to.</param>
        /// <param name="jsonPath">The JSON path, for example <c>"$.age"</c>.</param>
        /// <param name="type">The primitive type of the value at the path.</param>
        public SingleConditionBuilder JsonValue(TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, string jsonPath, System.Data.DbType type)
            => JsonValueCore(Builder.PropertyName(entity, columnInfo), entity, columnInfo, jsonPath, type);

        /// <summary>
        /// Adds the value at a JSON path inside a JSON column of the first table in the query,
        /// extracted and cast to the specified type, as the current argument.
        /// </summary>
        /// <param name="columnInfo">The JSON column.</param>
        /// <param name="jsonPath">The JSON path, for example <c>"$.age"</c>.</param>
        /// <param name="type">The primitive type of the value at the path.</param>
        public SingleConditionBuilder JsonValue(TableDescriptor.ColumnInfo columnInfo, string jsonPath, System.Data.DbType type)
            => JsonValueCore(Builder.PropertyName(columnInfo), null, columnInfo, jsonPath, type);

        // The JSON extraction is a framework-generated expression containing a quoted path literal,
        // so it bypasses the raw-scalar guard (as the function Wrap does), setting the side directly.
        // The dialect is asked for the text first, so that an unsupported dialect or a bad path throws here, as before.
        private SingleConditionBuilder JsonValueCore(string columnText, QueryBuilderEntity entity, TableDescriptor.ColumnInfo columnInfo, string jsonPath, System.Data.DbType type)
        {
            Builder.InfoProvider.Specifics.JsonExtract(columnText, jsonPath, type, false);
            return SetSide(new SqlJsonValue(Builder.ColumnExpression(AggFn.None, entity, columnInfo), jsonPath, type));
        }

        /// <summary>
        /// Adds a complete geometry predicate (a DE-9IM topological relationship or a within-distance
        /// test between the geometry column and a bound WKB parameter) as a standalone boolean condition.
        /// The predicate SQL comes whole from the dialect (already normalized to a boolean), so it is not
        /// followed by a comparison. The WKB parameter is wrapped in the dialect's constructor function;
        /// bind it as a <c>byte[]</c>. For <see cref="SqlGeoPredicateId.DWithin"/> pass the distance.
        /// </summary>
        /// <param name="op">The predicate.</param>
        /// <param name="column">The geometry column.</param>
        /// <param name="entity">The table occurrence the column belongs to.</param>
        /// <param name="parameterName">The name of the bound WKB parameter for the other geometry.</param>
        /// <param name="distance">The distance bound for <see cref="SqlGeoPredicateId.DWithin"/>.</param>
        public SingleConditionBuilder GeoPredicate(SqlGeoPredicateId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string parameterName, double distance = 0)
            => GeoPredicateCore(op, entity, Builder.PropertyName(entity, column), column, parameterName, distance);

        /// <summary>
        /// Adds a complete geometry predicate against the geometry column of the first table in the query
        /// (see the table-qualified overload).
        /// </summary>
        public SingleConditionBuilder GeoPredicate(SqlGeoPredicateId op, TableDescriptor.ColumnInfo column, string parameterName, double distance = 0)
            => GeoPredicateCore(op, null, Builder.PropertyName(column), column, parameterName, distance);

        // The dialect is asked for the text first, so that what it rejects throws here, as before; the side is the model.
        private SingleConditionBuilder GeoPredicateCore(SqlGeoPredicateId op, QueryBuilderEntity entity, string a, TableDescriptor.ColumnInfo column, string parameterName, double distance)
        {
            SqlDbLanguageSpecifics specifics = Builder.InfoProvider.Specifics;
            string b = specifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb,
                parameter: Builder.ParameterName(parameterName), srid: column.Geometry.Srid));
            specifics.GeometryPredicate(new GeoPredicateRequest(op, a, b, distance));
            var wkb = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: new SqlParam(parameterName), srid: column.Geometry.Srid);
            return SetSide(new SqlGeoPredicate(op, Builder.ColumnExpression(AggFn.None, entity, column), wkb, distance));
        }

        /// <summary>
        /// Adds a complete geometry predicate between the geometry column and the geometry produced by a
        /// subquery. The subquery must yield a <b>native</b> geometry (project it with
        /// <see cref="GeometryValueForm.Native"/>, not the WKB output form), because it is passed straight
        /// to the predicate as a geometry operand - no constructor wrapping is applied. For
        /// <see cref="SqlGeoPredicateId.DWithin"/> pass the distance.
        /// </summary>
        /// <param name="op">The predicate.</param>
        /// <param name="column">The geometry column.</param>
        /// <param name="entity">The table occurrence the column belongs to.</param>
        /// <param name="subquery">The subquery producing the other (native) geometry.</param>
        /// <param name="distance">The distance bound for <see cref="SqlGeoPredicateId.DWithin"/>.</param>
        public SingleConditionBuilder GeoPredicate(SqlGeoPredicateId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, AQueryBuilder subquery, double distance = 0)
            => GeoPredicateSubqueryCore(op, entity, column, Builder.PropertyName(entity, column), subquery, distance);

        /// <summary>
        /// Adds a complete geometry predicate between the geometry column of the first table in the query
        /// and the geometry produced by a subquery (see the table-qualified overload).
        /// </summary>
        public SingleConditionBuilder GeoPredicate(SqlGeoPredicateId op, TableDescriptor.ColumnInfo column, AQueryBuilder subquery, double distance = 0)
            => GeoPredicateSubqueryCore(op, null, column, Builder.PropertyName(column), subquery, distance);

        private SingleConditionBuilder GeoPredicateSubqueryCore(SqlGeoPredicateId op, QueryBuilderEntity entity, TableDescriptor.ColumnInfo column, string a, AQueryBuilder subquery, double distance)
        {
            SqlDbLanguageSpecifics specifics = Builder.InfoProvider.Specifics;
            // Builder.Query wraps the subquery SQL in parentheses; it is a native geometry operand, so it
            // is passed to the predicate as-is (no ST_GeomFromWKB constructor wrap).
            string b = Builder.Query(subquery);
            specifics.GeometryPredicate(new GeoPredicateRequest(op, a, b, distance));
            return SetSide(new SqlGeoPredicate(op, Builder.ColumnExpression(AggFn.None, entity, column), ConditionBuilder.Text(b), distance));
        }

        /// <summary>
        /// Adds a geometry scalar (measurement or accessor - distance, area, length, X, Y, ...) as the
        /// current argument, to be compared like any other value. Pass <paramref name="parameterName"/>
        /// for the second geometry of a binary measurement (<see cref="SqlGeoFunctionId.Distance"/>);
        /// leave it null for a unary scalar. For example
        /// <c>Where.GeoScalar(SqlGeoFunctionId.Area, col).Gt().Parameter("min")</c>.
        /// </summary>
        /// <param name="op">The scalar function.</param>
        /// <param name="column">The geometry column.</param>
        /// <param name="entity">The table occurrence the column belongs to.</param>
        /// <param name="parameterName">The bound WKB parameter for the second geometry (binary ops), or null.</param>
        /// <param name="tolerance">The tolerance for dialects that require one (Oracle).</param>
        public SingleConditionBuilder GeoScalar(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, QueryBuilderEntity entity, string parameterName = null, double tolerance = 0)
            => GeoScalarCore(op, entity, Builder.PropertyName(entity, column), column, parameterName, tolerance);

        /// <summary>
        /// Adds a geometry scalar over the geometry column of the first table in the query (see the
        /// table-qualified overload).
        /// </summary>
        public SingleConditionBuilder GeoScalar(SqlGeoFunctionId op, TableDescriptor.ColumnInfo column, string parameterName = null, double tolerance = 0)
            => GeoScalarCore(op, null, Builder.PropertyName(column), column, parameterName, tolerance);

        // Geometry expressions are framework-generated (some carry a quoted literal - the Oracle RELATE
        // mask), so they bypass the raw-scalar guard, setting the side directly (like the JSON value).
        private SingleConditionBuilder GeoScalarCore(SqlGeoFunctionId op, QueryBuilderEntity entity, string a, TableDescriptor.ColumnInfo column, string parameterName, double tolerance)
        {
            SqlDbLanguageSpecifics specifics = Builder.InfoProvider.Specifics;
            string b = parameterName == null ? null : specifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb,
                parameter: Builder.ParameterName(parameterName), srid: column.Geometry.Srid));
            specifics.GeometryFunction(new GeoFunctionRequest(op, a: a, b: b, tolerance: tolerance));
            SqlExpr wkb = parameterName == null ? null : new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: new SqlParam(parameterName), srid: column.Geometry.Srid);
            return SetSide(new SqlGeoFunction(op, a: Builder.ColumnExpression(AggFn.None, entity, column), b: wkb, tolerance: tolerance));
        }

        /// <summary>
        /// Adds a parameter.
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public SingleConditionBuilder Parameter(string name)
        {
            if (string.IsNullOrEmpty(name))
                return Raw(Builder.ParameterName(name));
            // the name goes into the text: guarded as when it went through Raw
            CheckScalar(Builder.ParameterName(name), nameof(name));
            return SetSide(new SqlParam(name));
        }

        // The guard of Raw, for text the builder puts into the SQL itself.
        private void CheckScalar(string text, string parameterName)
        {
            if (!Builder.InfoProvider.SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries &&
                text.ContainsScalar())
                throw new ArgumentException("Query should not consists of string scalars", parameterName);
        }

        /// <summary>
        /// Adds a list of the parameters.
        /// </summary>
        /// <param name="names"></param>
        /// <returns></returns>
        public SingleConditionBuilder Parameters(params string[] names)
        {
            if (names == null || names.Length == 0 || names.Any(string.IsNullOrEmpty))
                return Raw(Builder.ParameterList(names));
            CheckScalar(Builder.ParameterList(names), nameof(names));
            return SetSide(new SqlValueList(names.Select(name => new SqlParam(name))));
        }

        /// <summary>
        /// Adds a subquery.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public SingleConditionBuilder Query(AQueryBuilder builder)
        {
            SqlQueryStatement statement = builder.StatementToEmbed();
            if (statement == null)
                return Raw(Builder.Query(builder));
            // the statement is embedded (Phase 4, step 4); its text is still checked as the text was
            CheckScalar(builder.PrepareEmbedded(statement, false), nameof(builder));
            return SetSide(new SqlSubquery(statement));
        }

        /// <summary>
        /// Sets the left or the right side of the condition to an expression.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="expression">The expression.</param>
        public SingleConditionBuilder Expression(SqlExpr expression)
            => SetSide(expression ?? throw new ArgumentNullException(nameof(expression)));

        /// <summary>
        /// Adds a comparison.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        public SingleConditionBuilder Is(CmpOp op)
        {
            mCmpOp = op;
            return this;
        }

        /// <summary>
        /// Adds the next condition and connect it by the specified logical operator.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        public SingleConditionBuilder Add(LogOp op) => Builder.Add(op);

        internal void Push()
        {
            if (mCmpOp == null)
                Builder.AddExpression(mLogOp, Left);
            else
                Builder.AddExpression(mLogOp, Builder.Comparison(Left, (CmpOp)mCmpOp, Right));
        }
    }

    /// <summary>
    /// The interface to provide information about a column involved into a query.
    ///
    /// The interface is used when a column from a main query needs to be used
    /// in a subquery condition.
    ///
    /// Use [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryWithWhereBuilder.GetReference]GetReference[/clink] to get a reference
    /// to a field.
    /// </summary>
    public interface IInQueryFieldReference
    {
        string Alias { get; }
    }

    internal class InQueryFieldReference : IInQueryFieldReference
    {
        private readonly Func<SqlExpr> mExpression;

        public string Alias { get; }

        /// <summary>The column the reference names, as a node; null when the query cannot give one.</summary>
        public SqlExpr Expression => mExpression?.Invoke();

        public InQueryFieldReference(string alias, Func<SqlExpr> expression = null)
        {
            Alias = alias;
            mExpression = expression;
        }

        // The side of a condition a reference gives (Phase 9 step 1): the column node of the library's own references,
        // which the generator names; the text only for a reference implemented outside the library.
        internal static SingleConditionBuilder Side(SingleConditionBuilder builder, IInQueryFieldReference reference)
        {
            SqlExpr node = null;
            if (reference is InQueryFieldReference own)
                node = own.Expression;
            else if (reference is ConditionEntityQueryBase.InQueryName name)
                node = name.Expression;
            return node != null ? builder.SetSide(node) : builder.Raw(reference.Alias);
        }
    }

    /// <summary>
    /// The extension class to simpler building of the condition.
    /// </summary>
    public static class SingleConditionBuilderExtension
    {
        /// <summary>
        /// Sets "equals to" comparison.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Eq(this SingleConditionBuilder builder) => builder.Is(CmpOp.Eq);

        /// <summary>
        /// Sets "not equals to" comparison
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Neq(this SingleConditionBuilder builder) => builder.Is(CmpOp.Neq);

        /// <summary>
        /// Sets "less than or equals to" comparison.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Le(this SingleConditionBuilder builder) => builder.Is(CmpOp.Le);

        /// <summary>
        /// Sets "less than" comparison.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Ls(this SingleConditionBuilder builder) => builder.Is(CmpOp.Ls);

        /// <summary>
        /// Sets "greater than or equals to" comparison.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Ge(this SingleConditionBuilder builder) => builder.Is(CmpOp.Ge);

        /// <summary>
        /// Sets "greater than" comparison
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Gt(this SingleConditionBuilder builder) => builder.Is(CmpOp.Gt);

        /// <summary>
        /// Sets "is like" comparison.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Like(this SingleConditionBuilder builder) => builder.Is(CmpOp.Like);

        /// <summary>
        /// Sets "in" comparison.
        ///
        /// Use only parameter group or subquery as a right side argument.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder In(this SingleConditionBuilder builder) => builder.Is(CmpOp.In);

        /// <summary>
        /// Sets "is null" check.
        ///
        /// The right-side argument will be ignored.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder IsNull(this SingleConditionBuilder builder) => builder.Is(CmpOp.IsNull);

        /// <summary>
        /// Sets "is not null" check.
        ///
        /// The right-side argument will be ignored.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder NotNull(this SingleConditionBuilder builder) => builder.Is(CmpOp.NotNull);

        /// <summary>
        /// Sets "not in" comparison.
        ///
        /// Use only parameter group or sub-query as a right side argument.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder NotIn(this SingleConditionBuilder builder) => builder.Is(CmpOp.NotIn);

        /// <summary>
        /// Sets "exists" comparison.
        ///
        /// The left-side argument is ignored, use subquery as a right-side argument.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Exists(this SingleConditionBuilder builder) => builder.Is(CmpOp.Exists);

        /// <summary>
        /// Sets "not exists" comparison.
        ///
        /// The left-side argument is ignored, use subquery as a right-side argument.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder NotExists(this SingleConditionBuilder builder) => builder.Is(CmpOp.NotExists);

        /// <summary>
        /// Adds an integer constant.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Value(this SingleConditionBuilder builder, int value) => builder.SetSide(new SqlLiteral(value));

        /// <summary>
        /// Adds a double constant.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Value(this SingleConditionBuilder builder, double value) => builder.SetSide(new SqlLiteral(value));

        /// <summary>
        /// Sets the left or the right side of the condition to a value bound as a parameter.
        ///
        /// The value is bound when the query is executed through
        /// [clink=Gehtsoft.EF.Db.SqlDb.SqlDbConnection.GetQuery]SqlDbConnection.GetQuery[/clink] with the builder;
        /// a query created from the text of the builder does not get it.
        /// </summary>
        /// <param name="builder">The condition.</param>
        /// <param name="value">The value.</param>
        /// <param name="type">The database type of the value.</param>
        public static SingleConditionBuilder Value(this SingleConditionBuilder builder, object value, System.Data.DbType type) => builder.SetSide(new SqlValue(value, type));

        /// <summary>
        /// Adds a string value.
        ///
        /// Note: By default, literals in queries are disabled to prevent SQL injection attack. Use <see cref="SqlInjectionProtectionPolicy"/> to enable or disable SQL injection protection.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Value(this SingleConditionBuilder builder, string value) => builder.Raw($"\"{value}\"");

        /// <summary>
        /// Adds reference as argument.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="reference"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Reference(this SingleConditionBuilder builder, IInQueryFieldReference reference) => InQueryFieldReference.Side(builder, reference);

        /// <summary>
        /// Wraps previous argument in a function specified.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="function"></param>
        /// <param name="arg1">The second argument for two-argument functions, e.g. `Round` or `Left`</param>
        /// <returns></returns>
        internal static SingleConditionBuilder Wrap(this SingleConditionBuilder builder, SqlFunctionId function, int? arg1 = null)
        {
            SqlExpr side = builder.HasOp ? builder.Right : builder.Left;
            if (side == null && function != SqlFunctionId.Count)
                throw new InvalidOperationException("Nothing to process with a function");

            SqlExpr[] arguments;
            if (side == null)
                arguments = Array.Empty<SqlExpr>();
            else if (arg1 != null)
                arguments = new SqlExpr[] { side, new SqlLiteral(arg1.Value) };
            else
                arguments = new SqlExpr[] { side };

            // a function the dialect does not know leaves the side empty, as before
            string[] texts = arguments.Select(a => builder.Builder.TextOf(a)).ToArray();
            SqlExpr wrapped = builder.Builder.InfoProvider.Specifics.GetSqlFunction(function, texts) == null ? null : new SqlCall(function, arguments);
            if (builder.HasOp)
                builder.Right = wrapped;
            else
                builder.Left = wrapped;
            return builder;
        }

        /// <summary>
        /// Wraps argument into `Sum` function.
        ///
        /// Use this function for `HAVING` conditions only.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Sum(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Sum);

        /// <summary>
        /// Wraps argument into `Min` function.
        ///
        /// Use this function for `HAVING` conditions only.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>public static SingleConditionBuilder Avg(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Avg);
        public static SingleConditionBuilder Min(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Min);

        /// <summary>
        /// Wraps argument into `Max` function.
        ///
        /// Use this function for `HAVING` conditions only.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        ///
        public static SingleConditionBuilder Max(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Max);

        /// <summary>
        /// Wraps argument into `Avg` function.
        ///
        /// Use this function for `HAVING` conditions only.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        ///
        public static SingleConditionBuilder Avg(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Avg);

        /// <summary>
        /// Wraps argument into `Count` function.
        ///
        /// Use this function for `HAVING` conditions only.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Count(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Count);

        /// <summary>
        /// Wraps argument into Trim function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Trim(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Trim);

        /// <summary>
        /// Wraps argument into Upper function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Upper(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Upper);

        /// <summary>
        /// Wraps argument into Lower function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Lower(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Lower);

        /// <summary>
        /// Wraps argument into Abs function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Abs(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Abs);

        /// <summary>
        /// Wraps argument into Year function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Year(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Year);

        /// <summary>
        /// Wraps argument into Month function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Month(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Month);

        /// <summary>
        /// Wraps argument into Day function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Day(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Day);

        /// <summary>
        /// Wraps argument into Hour function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Hour(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Hour);

        /// <summary>
        /// Wraps argument into Minute function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Minute(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Minute);

        /// <summary>
        /// Wraps argument into Second function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Second(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Second);

        /// <summary>
        /// Wraps argument into Length function
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Length(this SingleConditionBuilder builder) => builder.Wrap(SqlFunctionId.Length);

        /// <summary>
        /// Wraps argument into Round function
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="digitsAfterDecimalPoint"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Round(this SingleConditionBuilder builder, int digitsAfterDecimalPoint = 0) => builder.Wrap(SqlFunctionId.Round, digitsAfterDecimalPoint == 0 ? (int?)null : digitsAfterDecimalPoint);

        /// <summary>
        /// Wraps argument into Left function
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="characters"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Left(this SingleConditionBuilder builder, int characters) => builder.Wrap(SqlFunctionId.Left, characters);

        /// <summary>
        /// Adds another condition and connect it using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder And(this SingleConditionBuilder builder) => builder.Add(LogOp.And);

        /// <summary>
        /// Adds another condition and connect it using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Or(this SingleConditionBuilder builder) => builder.Add(LogOp.Or);

        /// <summary>
        /// Adds another negative condition and connect it using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder AndNot(this SingleConditionBuilder builder) => builder.Add(LogOp.And | LogOp.Not);

        /// <summary>
        /// Adds another condition and connect it using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder OrNot(this SingleConditionBuilder builder) => builder.Add(LogOp.Or | LogOp.Not);

        /// <summary>
        /// Adds another complex condition in brackets and connect it using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        /// <returns></returns>
        public static ConditionBuilder And(this SingleConditionBuilder builder, Action<ConditionBuilder> action)
        {
            builder.Builder.And(action);
            return builder.Builder;
        }

        /// <summary>
        /// Adds another complex condition in brackets and connect it using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        /// <returns></returns>
        public static ConditionBuilder Or(this SingleConditionBuilder builder, Action<ConditionBuilder> action)
        {
            builder.Builder.Or(action);
            return builder.Builder;
        }

        /// <summary>
        /// Adds another negative complex condition in brackets and connect it using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        /// <returns></returns>
        public static ConditionBuilder AndNot(this SingleConditionBuilder builder, Action<ConditionBuilder> action)
        {
            builder.Builder.AndNot(action);
            return builder.Builder;
        }

        /// <summary>
        /// Adds another negative complex condition in brackets and connect it using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        /// <returns></returns>
        public static ConditionBuilder OrNot(this SingleConditionBuilder builder, Action<ConditionBuilder> action)
        {
            builder.Builder.OrNot(action);
            return builder.Builder;
        }
    }

    /// <summary>
    /// The build of the condition.
    ///
    /// The most convenient way to use the condition builder is to
    /// add <see cref="SingleConditionBuilder"/> for each individual
    /// condition using <see cref="ConditionBuilder.Add(LogOp)"/> or
    /// <see cref="ConditionBuilder.AddGroup(LogOp)"/> methods.
    ///
    /// The rest of methods are designed for EF infrastructure or may be
    /// used to construct complex queries that aren't supported by EF.
    ///
    /// Use also <see cref="ConditionBuilderExtension"/> to easier and more readable
    /// definition of the conditions.
    ///
    /// The condition builder is used to build `where`, `on` and `having` clauses of SQL queries.
    /// </summary>
    public class ConditionBuilder : IOpBracketAcceptor
    {
        // One frame per open group, the outermost first: the conditions of the group with the operation that joins
        // each to the one before it (Phase 2, step 1). A frame becomes an expression by SQL precedence, which is what
        // the flat text built here before meant.
        private sealed class Frame
        {
            public Frame(LogOp op)
            {
                Op = op;
            }

            public LogOp Op { get; }
            public List<KeyValuePair<LogOp, SqlExpr>> Items { get; } = new List<KeyValuePair<LogOp, SqlExpr>>();
        }

        // made on the first condition: most builders have condition builders they never use (ON of a table)
        private List<Frame> mFrames;

        private List<Frame> Frames => mFrames ?? (mFrames = new List<Frame> { new Frame(LogOp.And) });

        private Frame Current => Frames[Frames.Count - 1];

        [DocgenIgnore]
        public IConditionBuilderInfoProvider InfoProvider { get; protected set; }

        [DocgenIgnore]
        public bool IsEmpty
        {
            get
            {
                SetCurrentSignleConditionBuilder(null);
                return mFrames == null || (mFrames.Count == 1 && mFrames[0].Items.Count == 0);
            }
        }

        [DocgenIgnore]
        public ConditionBuilder(IConditionBuilderInfoProvider infoProvider)
        {
            InfoProvider = infoProvider;
        }

        private SingleConditionBuilder mCurrentSingleConditionBuilder = null;

        internal void SetCurrentSignleConditionBuilder(SingleConditionBuilder singleConditionBuilder)
        {
            // a new condition is a change: it throws when it starts, not when it would be pushed (Phase 4, step 8)
            if (singleConditionBuilder != null)
                BeforeChange();
            if (mCurrentSingleConditionBuilder != null)
            {
                var c = mCurrentSingleConditionBuilder;
                mCurrentSingleConditionBuilder = null;
                c.Push();
            }
            mCurrentSingleConditionBuilder = singleConditionBuilder;
        }

        // ---- the model --------------------------------------------------------------------------------

        /// <summary>
        /// Text written by a caller, as a node of the model: written as is, never put in parentheses (the text was
        /// spliced in the same way before). Null for an empty text.
        /// </summary>
        internal static SqlExpr Text(string text, bool isCondition = false, bool isAggregate = false) =>
            string.IsNullOrWhiteSpace(text) ? null : new SqlTransitionalText(text, null, isCondition, isAggregate, true);

        /// <summary>The text of an expression in transitional names, as the string API returns it.</summary>
        internal string TextOf(SqlExpr expression) => expression == null ? null : InfoProvider.Specifics.Generator.ExpressionText(expression);

        /// <summary>
        /// A column of a table of the query, aggregated when <paramref name="aggFn"/> is not None: a column reference when
        /// the query knows its sources, otherwise the text of <see cref="PropertyName(QueryBuilderEntity, TableDescriptor.ColumnInfo)"/>.
        /// </summary>
        internal SqlExpr ColumnExpression(AggFn aggFn, QueryBuilderEntity entity, TableDescriptor.ColumnInfo column)
        {
            SqlExpr reference = column == null ? null : (InfoProvider as ISqlColumnSource)?.ColumnReference(column, entity);
            if (reference == null)
                return aggFn == AggFn.None ? Text(PropertyName(entity, column)) : Text(PropertyName(aggFn, entity, column), false, true);
            return aggFn == AggFn.None ? reference : new SqlAggregate(aggFn, reference, aggFn == AggFn.Count);
        }

        /// <summary>
        /// The condition of a single condition builder. IN, IS NULL, EXISTS over an embedded statement and the
        /// comparisons are nodes; EXISTS over text, a missing side or an unknown operation is the dialect's text, as before.
        /// </summary>
        internal SqlExpr Comparison(SqlExpr left, CmpOp op, SqlExpr right)
        {
            switch (op)
            {
                case CmpOp.Eq:
                case CmpOp.Neq:
                case CmpOp.Gt:
                case CmpOp.Ge:
                case CmpOp.Ls:
                case CmpOp.Le:
                case CmpOp.Like:
                    if (left != null && right != null)
                        return SqlFactory.Compare(left, op, right);
                    break;
                case CmpOp.In:
                case CmpOp.NotIn:
                    if (left != null && right != null)
                        return InPredicate(left, right, op == CmpOp.NotIn);
                    break;
                case CmpOp.IsNull:
                case CmpOp.NotNull:
                    if (left != null)
                        return new SqlIsNull(left, op == CmpOp.NotNull);
                    break;
                case CmpOp.Exists:
                case CmpOp.NotExists:
                    // the dialect's text ignored the left side; so does the node
                    if (right is SqlSubquery subquery)
                        return new SqlExists(subquery, op == CmpOp.NotExists);
                    break;
            }
            return Text(InfoProvider.Specifics.GetOp(op, TextOf(left), TextOf(right)), true);
        }

        private static SqlIn InPredicate(SqlExpr left, SqlExpr right, bool negated)
        {
            switch (right)
            {
                case SqlValueList list:
                    return new SqlIn(left, list, negated);
                case SqlSubquery subquery:
                    return new SqlIn(left, subquery, negated);
                case SqlTransitionalText text:
                    return new SqlIn(left, text, negated);
                default:
                    return new SqlIn(left, new SqlValueList(new[] { right }), negated);
            }
        }

        // A change of a builder whose change would be lost throws (Phase 4, step 8).
        internal void BeforeChange() => (InfoProvider as AQueryBuilder)?.BeforeChange();

        /// <summary>Adds a condition of the model, joined to the conditions before it by <paramref name="logOp"/>.</summary>
        internal void AddExpression(LogOp logOp, SqlExpr condition)
        {
            SetCurrentSignleConditionBuilder(null);
            if (condition == null)
                return;
            BeforeChange();
            if (Current.Items.Count > 0)
                InfoProvider.Specifics.GetLogOp(logOp);     // an operation the dialect does not know throws, as before
            Current.Items.Add(new KeyValuePair<LogOp, SqlExpr>(logOp, condition));
        }

        /// <summary>The whole condition as an expression of the model; null when it is empty. Open groups are not in it.</summary>
        internal SqlExpr Expression
        {
            get
            {
                SetCurrentSignleConditionBuilder(null);
                return mFrames == null || mFrames[0].Items.Count == 0 ? null : Build(mFrames[0]);
            }
        }

        // AND binds tighter than OR: the conditions are split at OR into AND-chains. The operation of the first
        // condition is ignored but for its NOT, as in the text built before.
        private static SqlExpr Build(Frame frame)
        {
            if (frame.Items.Count == 1)
                return (frame.Items[0].Key & LogOp.Not) == LogOp.Not ? new SqlNot(frame.Items[0].Value) : frame.Items[0].Value;
            var chains = new List<List<SqlExpr>>();
            List<SqlExpr> chain = null;
            for (int i = 0; i < frame.Items.Count; i++)
            {
                LogOp op = frame.Items[i].Key;
                SqlExpr condition = frame.Items[i].Value;
                if (chain == null || (op & LogOp.Or) == LogOp.Or)
                {
                    chain = new List<SqlExpr>();
                    chains.Add(chain);
                }
                chain.Add((op & LogOp.Not) == LogOp.Not ? new SqlNot(condition) : condition);
            }
            var terms = chains.Select(c => c.Count == 1 ? c[0] : new SqlLogical(SqlLogicalOp.And, c)).ToList();
            return terms.Count == 1 ? terms[0] : new SqlLogical(SqlLogicalOp.Or, terms);
        }

        // A group the caller wrote keeps its parentheses (Phase 2 plan, rule 2). A single structured condition needs
        // none, unless it holds caller text that is more than a name: the text may hold anything (an OR), so the
        // group keeps the parentheses it had, as text.
        private SqlExpr Group(SqlExpr condition)
        {
            switch (condition)
            {
                case SqlLogical logical:
                    return new SqlLogical(logical.Op, logical.Operands, true);
                case SqlTransitionalText text:
                    return Text("(" + text.Text + ")", true);
                default:
                    return HoldsText(condition) ? Text("(" + TextOf(condition) + ")", true) : condition;
            }
        }

        private static bool HoldsText(SqlExpr expression)
        {
            if (expression is SqlTransitionalText text)
                return !SqlGenerator.IsAtomText(text.Text);
            foreach (SqlExpr child in expression.Children)
                if (HoldsText(child))
                    return true;
            return false;
        }

        /// <summary>
        /// Adds a condition and connects it to the previous one with the specified logical operator.
        ///
        /// Build the condition with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="logOp">The logical operator.</param>
        /// <param name="condition">The condition; a value is rejected.</param>
        public void Add(LogOp logOp, SqlExpr condition) => AddCondition(logOp, condition);

        // A condition of the model; a value is rejected.
        internal void AddCondition(LogOp logOp, SqlExpr condition)
        {
            if (condition == null)
                throw new ArgumentNullException(nameof(condition));
            if (!condition.IsCondition)
                throw new ArgumentException("A condition is expected, not a value", nameof(condition));
            AddExpression(logOp, condition);
        }

        // ---- the string API ---------------------------------------------------------------------------

        /// <summary>
        /// Adds raw SQL expression and connects it to previous condition with the specified logical operator.
        /// </summary>
        /// <param name="logOp"></param>
        /// <param name="rawExpression"></param>
        public virtual void Add(LogOp logOp, string rawExpression)
        {
            SetCurrentSignleConditionBuilder(null);

            if (string.IsNullOrWhiteSpace(rawExpression))
                return;

            AddExpression(logOp, Text(rawExpression, true));
        }

        /// <summary>
        /// Adds an expression defined by two raw SQL argument and comparison operation connects it to previous condition with the specified logical operator.
        /// </summary>
        /// <param name="logOp"></param>
        /// <param name="leftSide"></param>
        /// <param name="cmpOp"></param>
        /// <param name="rightSide"></param>
        public virtual void Add(LogOp logOp, string leftSide, CmpOp cmpOp, string rightSide) => Add(logOp, InfoProvider.Specifics.GetOp(cmpOp, leftSide, rightSide));

        /// <summary>
        /// Adds an expression defined by two raw SQL argument and comparison operation connects it to previous condition with the logical and operator.
        /// </summary>
        /// <param name="leftSide"></param>
        /// <param name="cmpOp"></param>
        /// <param name="rightSide"></param>
        public virtual void Add(string leftSide, CmpOp cmpOp, string rightSide) => Add(LogOp.And, InfoProvider.Specifics.GetOp(cmpOp, leftSide, rightSide));

        [DocgenIgnore]
        public virtual string PropertyName(QueryBuilderEntity entity, TableDescriptor.ColumnInfo columnDescriptor) => columnDescriptor != null ? InfoProvider.GetAlias(columnDescriptor, entity) : null;

        [DocgenIgnore]
        public virtual string PropertyName(AggFn aggFn, QueryBuilderEntity entity, TableDescriptor.ColumnInfo columnDescriptor) => InfoProvider.Specifics.GetAggFn(aggFn, InfoProvider.GetAlias(columnDescriptor, entity));

        [DocgenIgnore]
        public virtual string PropertyName(TableDescriptor.ColumnInfo columnDescriptor) => InfoProvider.GetAlias(columnDescriptor, null);

        [DocgenIgnore]
        public virtual string PropertyName(AggFn aggFn, TableDescriptor.ColumnInfo columnDescriptor) => InfoProvider.Specifics.GetAggFn(aggFn, InfoProvider.GetAlias(columnDescriptor, null));

        [DocgenIgnore]
        public virtual string ParameterName(string parameterName)
        {
            if (parameterName == null)
                return null;

            string prefix = InfoProvider.Specifics.ParameterInQueryPrefix;
            if (!string.IsNullOrEmpty(prefix) && !parameterName.StartsWith(prefix))
                parameterName = prefix + parameterName;
            return parameterName;
        }

        [DocgenIgnore]
        public virtual string ParameterList(string[] parameterNames)
        {
            var builder = InfoProvider.Specifics.GetParameterGroupBuilder();
            for (int i = 0; i < parameterNames.Length; i++)
                builder.AddParameter(parameterNames[i]);
            builder.PrepareQuery();
            return builder.Query;
        }

        [DocgenIgnore]
        public virtual string Query(AQueryBuilder queryBuilder)
        {
            SqlQueryStatement statement = queryBuilder.StatementToEmbed();
            if (statement != null)
            {
                // a subquery that refers to this query cannot be compiled alone (Phase 4, step 7): its text is then
                // made as it reads inside this query
                string embedded = queryBuilder.PrepareEmbedded(statement, false);
                if (!ReferenceEquals(embedded, queryBuilder.Query))
                    return "(" + embedded + ")";
            }
            else if (queryBuilder.Query == null)
                queryBuilder.PrepareQuery();
            // a prefix of the subquery (an MSSQL CTE) goes in front of the outer query (Phase 2 plan, rule 4)
            string prefix = queryBuilder.CompiledPrefix;
            if (prefix != null && InfoProvider is ITransitionalPrefixTarget target && queryBuilder.Query.StartsWith(prefix, StringComparison.Ordinal))
            {
                target.TakePrefix(prefix);
                return $"({queryBuilder.Query.Substring(prefix.Length)})";
            }
            return $"({queryBuilder.Query})";
        }

        /// <summary>
        /// Adds a group of conditions enclosed into brackets and connects it with the previous expression using the specified logical operator.
        ///
        /// The group of conditions is considered finished when the object returned is disposed.
        /// </summary>
        /// <param name="logOp"></param>
        /// <returns></returns>
        public virtual OpBracket AddGroup(LogOp logOp = LogOp.And)
        {
            SetCurrentSignleConditionBuilder(null);
            BeforeChange();
            if (Current.Items.Count > 0)
                InfoProvider.Specifics.GetLogOp(logOp);     // an operation the dialect does not know throws, as before
            Frames.Add(new Frame(logOp));
            return new OpBracket(this, logOp);
        }

        [DocgenIgnore]
        public virtual void BracketClosed(OpBracket op)
        {
            SetCurrentSignleConditionBuilder(null);
            BeforeChange();
            if (Frames.Count < 2)
                throw new InvalidOperationException("No group of conditions is open");
            Frame frame = Current;
            mFrames.RemoveAt(mFrames.Count - 1);
            if (frame.Items.Count == 0)
                throw new EfSqlException(EfExceptionCode.WhereBracketIsEmpty);
            Current.Items.Add(new KeyValuePair<LogOp, SqlExpr>(frame.Op, Group(Build(frame))));
        }

        [DocgenIgnore]
        public override string ToString()
        {
            // a dynamic property is lowered as a condition read alone: there is no statement to join it into (Phase 5)
            SqlExpr expression = EntityQueries.DynamicPropertyLowering.LowerCondition(Expression);
            return expression == null ? string.Empty : TextOf(expression);
        }

        /// <summary>
        /// Adds a single condition and connects it using the specified logical operator.
        /// </summary>
        /// <param name="logOp"></param>
        /// <returns></returns>
        public SingleConditionBuilder Add(LogOp logOp) => new SingleConditionBuilder(this, logOp);

        /// <summary>
        /// Adds a group of conditions enclosed into brackets and connects it with the previous expression using the specified logical operator.
        ///
        /// Pass an action to define the content of the condition group.
        /// </summary>
        /// <param name="logOp"></param>
        /// <param name="builder"></param>
        public void Add(LogOp logOp, Action<ConditionBuilder> builder)
        {
            using (var bracket = AddGroup(logOp))
                builder.Invoke(this);
        }
    }

    /// <summary>
    /// A query builder that knows the sources of its statement (Phase 2): it gives a condition a column reference
    /// instead of the text of an alias.
    /// </summary>
    internal interface ISqlColumnSource
    {
        /// <summary>A reference to the column of the table occurrence (null: the first one); null when it is not known.</summary>
        SqlExpr ColumnReference(TableDescriptor.ColumnInfo column, QueryBuilderEntity entity);
    }

    /// <summary>
    /// TRANSITIONAL (Phase 2 plan, rule 4): a query builder that puts the prefix of a text subquery (an MSSQL CTE) in
    /// front of its own statement. One prefix per query; a later one replaces an earlier one, as before.
    /// </summary>
    internal interface ITransitionalPrefixTarget
    {
        void TakePrefix(string prefix);
    }

    /// <summary>
    /// The extensions for the `ConditionBuilder` class.
    /// </summary>
    public static class ConditionBuilderExtension
    {
        /// <summary>
        /// Adds a single condition and connects it to the previous condition using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder And(this ConditionBuilder builder) => new SingleConditionBuilder(builder, LogOp.And);

        /// <summary>
        /// Starts a new single condition with an expression as the first argument and connects it to the previous condition with logical and.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="builder">The condition.</param>
        /// <param name="expression">The expression.</param>
        public static SingleConditionBuilder Expression(this ConditionBuilder builder, SqlExpr expression) => new SingleConditionBuilder(builder, LogOp.And).Expression(expression);

        /// <summary>
        /// Adds a single condition and connects it to the previous condition using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Or(this ConditionBuilder builder) => new SingleConditionBuilder(builder, LogOp.Or);

        /// <summary>
        /// Adds a single negative condition and connects it to the previous condition using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Not(this ConditionBuilder builder) => AndNot(builder);

        /// <summary>
        /// Adds a single condition and connects it to the previous condition using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder OrNot(this ConditionBuilder builder) => new SingleConditionBuilder(builder, LogOp.Or | LogOp.Not);

        /// <summary>
        /// Adds a single condition and connects it to the previous condition using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder AndNot(this ConditionBuilder builder) => new SingleConditionBuilder(builder, LogOp.And | LogOp.Not);

        /// <summary>
        /// Adds a complex condition in brackets and connects it to the previous condition using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        public static void And(this ConditionBuilder builder, Action<ConditionBuilder> action) => builder.Add(LogOp.And, action);

        /// <summary>
        /// Adds a complex condition in brackets and connects it to the previous condition using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        public static void Or(this ConditionBuilder builder, Action<ConditionBuilder> action) => builder.Add(LogOp.Or, action);

        /// <summary>
        /// Adds a negative complex condition in brackets and connects it to the previous condition using logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        public static void AndNot(this ConditionBuilder builder, Action<ConditionBuilder> action) => builder.Add(LogOp.And | LogOp.Not, action);

        /// <summary>
        /// Adds a complex condition in brackets and connects it to the previous condition using logical or.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="action"></param>
        public static void OrNot(this ConditionBuilder builder, Action<ConditionBuilder> action) => builder.Add(LogOp.Or | LogOp.Not, action);

        /// <summary>
        /// Starts a new single condition, sets the a column of the specified table in the query as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="columnInfo"></param>
        /// <param name="entity"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Property(this ConditionBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity) => new SingleConditionBuilder(builder, LogOp.And).Property(columnInfo, entity);

        /// <summary>
        /// Starts a new single condition, sets the a column of the first table in the query as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="columnInfo"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Property(this ConditionBuilder builder, TableDescriptor.ColumnInfo columnInfo) => new SingleConditionBuilder(builder, LogOp.And).Property(columnInfo);

        /// <summary>
        /// Starts a new single condition, sets the a column of the specified table in the query, aggregated with the specified function, as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="fn"></param>
        /// <param name="entity"></param>
        /// <param name="columnInfo"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Property(this ConditionBuilder builder, AggFn fn, QueryBuilderEntity entity, TableDescriptor.ColumnInfo columnInfo) => new SingleConditionBuilder(builder, LogOp.And).Property(fn, columnInfo, entity);

        /// <summary>
        /// Starts a new single condition, sets the a column of the first table in the query, aggregated with the specified function as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="fn"></param>
        /// <param name="columnInfo"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Property(this ConditionBuilder builder, AggFn fn, TableDescriptor.ColumnInfo columnInfo) => new SingleConditionBuilder(builder, LogOp.And).Property(fn, columnInfo);

        /// <summary>
        /// Starts a new single condition, sets the value at a JSON path inside a JSON column of the
        /// specified table as the first argument, and connects it to the previous condition with
        /// logical and.
        /// </summary>
        public static SingleConditionBuilder JsonValue(this ConditionBuilder builder, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, string jsonPath, System.Data.DbType type)
            => new SingleConditionBuilder(builder, LogOp.And).JsonValue(columnInfo, entity, jsonPath, type);

        /// <summary>
        /// Starts a new single condition, sets the value at a JSON path inside a JSON column of the
        /// first table in the query as the first argument, and connects it to the previous condition
        /// with logical and.
        /// </summary>
        public static SingleConditionBuilder JsonValue(this ConditionBuilder builder, TableDescriptor.ColumnInfo columnInfo, string jsonPath, System.Data.DbType type)
            => new SingleConditionBuilder(builder, LogOp.And).JsonValue(columnInfo, jsonPath, type);

        /// <summary>
        /// Starts a new single condition connected with logical and, and adds a complete geometry
        /// predicate (topological relationship or within-distance) between the geometry column of the
        /// specified table and a bound WKB parameter. Not followed by a comparison.
        /// </summary>
        public static SingleConditionBuilder GeoPredicate(this ConditionBuilder builder, SqlGeoPredicateId op, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, string parameterName, double distance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoPredicate(op, columnInfo, entity, parameterName, distance);

        /// <summary>
        /// Starts a new single condition connected with logical and, and adds a complete geometry
        /// predicate against the geometry column of the first table in the query.
        /// </summary>
        public static SingleConditionBuilder GeoPredicate(this ConditionBuilder builder, SqlGeoPredicateId op, TableDescriptor.ColumnInfo columnInfo, string parameterName, double distance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoPredicate(op, columnInfo, parameterName, distance);

        /// <summary>
        /// Starts a new single condition connected with logical and, and adds a complete geometry
        /// predicate between the geometry column of the specified table and the geometry produced by a
        /// subquery (which must project a native geometry - see the <see cref="SingleConditionBuilder"/> overload).
        /// </summary>
        public static SingleConditionBuilder GeoPredicate(this ConditionBuilder builder, SqlGeoPredicateId op, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, AQueryBuilder subquery, double distance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoPredicate(op, columnInfo, entity, subquery, distance);

        /// <summary>
        /// Starts a new single condition connected with logical and, and adds a complete geometry
        /// predicate between the geometry column of the first table in the query and the geometry produced
        /// by a subquery (which must project a native geometry).
        /// </summary>
        public static SingleConditionBuilder GeoPredicate(this ConditionBuilder builder, SqlGeoPredicateId op, TableDescriptor.ColumnInfo columnInfo, AQueryBuilder subquery, double distance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoPredicate(op, columnInfo, subquery, distance);

        /// <summary>
        /// Starts a new single condition connected with logical and, and sets a geometry scalar
        /// (measurement or accessor) over the geometry column of the specified table as the first
        /// argument, to be compared like any other value.
        /// </summary>
        public static SingleConditionBuilder GeoScalar(this ConditionBuilder builder, SqlGeoFunctionId op, TableDescriptor.ColumnInfo columnInfo, QueryBuilderEntity entity, string parameterName = null, double tolerance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoScalar(op, columnInfo, entity, parameterName, tolerance);

        /// <summary>
        /// Starts a new single condition connected with logical and, and sets a geometry scalar over the
        /// geometry column of the first table in the query as the first argument.
        /// </summary>
        public static SingleConditionBuilder GeoScalar(this ConditionBuilder builder, SqlGeoFunctionId op, TableDescriptor.ColumnInfo columnInfo, string parameterName = null, double tolerance = 0)
            => new SingleConditionBuilder(builder, LogOp.And).GeoScalar(op, columnInfo, parameterName, tolerance);

        /// <summary>
        /// Starts a new single condition, sets the parameter specified as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="parameter"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Parameter(this ConditionBuilder builder, string parameter)
        {
            var b = new SingleConditionBuilder(builder, LogOp.And);
            return b.Parameter(parameter);
        }

        /// <summary>
        /// Starts a new single condition, sets column reference as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="reference"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Reference(this ConditionBuilder builder, IInQueryFieldReference reference) => InQueryFieldReference.Side(new SingleConditionBuilder(builder, LogOp.And), reference);

        /// <summary>
        /// Starts a new single condition, connect it to the previous expression using logical and, and set the operator to exists.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Exists(this ConditionBuilder builder)
        {
            SingleConditionBuilder singleBuilder = new SingleConditionBuilder(builder, LogOp.And);
            return singleBuilder.Exists();
        }

        /// <summary>
        /// Starts a new single condition, connect it to the previous expression using logical and, and set the operator to not exists.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public static SingleConditionBuilder NotExists(this ConditionBuilder builder)
        {
            SingleConditionBuilder singleBuilder = new SingleConditionBuilder(builder, LogOp.And);
            return singleBuilder.NotExists();
        }

        /// <summary>
        /// Starts a new single condition, sets the raw SQL expression as the first argument and connect it to the previous condition with logical and.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="rawExpression"></param>
        /// <returns></returns>
        public static SingleConditionBuilder Raw(this ConditionBuilder builder, string rawExpression)
        {
            SingleConditionBuilder singleBuilder = new SingleConditionBuilder(builder, LogOp.And);
            singleBuilder.Raw(rawExpression);
            return singleBuilder;
        }
    }
}