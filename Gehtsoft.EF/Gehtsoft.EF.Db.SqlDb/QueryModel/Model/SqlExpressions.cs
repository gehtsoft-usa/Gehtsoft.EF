using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The factory of the expressions a query builder accepts.
    ///
    /// An expression is built here from values, parameters, numbers and other expressions, and passed to a builder,
    /// for example to [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder.AddToResultset]AddToResultset[/clink]
    /// or to the Expression side of a condition. A reference to a column is taken from the builder or the query that
    /// owns the table: [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryWithWhereBuilder]QueryWithWhereBuilder.Column[/clink]
    /// at the low level, [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.ConditionEntityQueryBase.InQueryName]InQueryName.Expression[/clink]
    /// for an entity query.
    ///
    /// No text is carried into the SQL: a value is bound as a parameter, a number is written as a number, and a
    /// parameter name must be an identifier.
    /// </summary>
    public static class SqlExpressions
    {
        private static readonly Regex gIdentifier = new Regex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        /// <summary>
        /// The NULL value.
        /// </summary>
        public static SqlExpr Null => SqlLiteral.Null;

        /// <summary>
        /// A value bound as a parameter of the query.
        ///
        /// The parameter is named and bound when the query is compiled and executed through its builder.
        /// </summary>
        /// <param name="value">The value. An expression is not a value and is rejected.</param>
        /// <param name="type">The database type of the value.</param>
        public static SqlExpr Value(object value, DbType type) => new SqlValue(value, type);

        /// <summary>
        /// A parameter the caller binds by name.
        /// </summary>
        /// <param name="name">The name of the parameter, without the prefix of the dialect. It must be an identifier.</param>
        /// <param name="type">The database type of the parameter, if known.</param>
        public static SqlExpr Parameter(string name, DbType? type = null)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (!gIdentifier.IsMatch(name))
                throw new ArgumentException("A parameter name must be an identifier", nameof(name));
            return new SqlParam(name, type);
        }

        /// <summary>
        /// An integer number written into the query.
        /// </summary>
        /// <param name="value">The number.</param>
        public static SqlExpr Number(int value) => new SqlLiteral(value);

        /// <summary>
        /// A long integer number written into the query.
        /// </summary>
        /// <param name="value">The number.</param>
        public static SqlExpr Number(long value) => new SqlLiteral(value);

        /// <summary>
        /// A floating-point number written into the query.
        /// </summary>
        /// <param name="value">The number.</param>
        public static SqlExpr Number(double value) => new SqlLiteral(value);

        /// <summary>
        /// A decimal number written into the query.
        /// </summary>
        /// <param name="value">The number.</param>
        public static SqlExpr Number(decimal value) => new SqlLiteral(value);

        /// <summary>
        /// A text value, written in the code as a number is with [c]Number[/c] and bound as a string parameter of the query.
        ///
        /// The text is never written into the SQL, so any text is safe, quotes included. The same as
        /// [c]Value(value, DbType.String)[/c]; a null text is a null string value.
        /// </summary>
        /// <param name="value">The text.</param>
        public static SqlExpr Text(string value) => new SqlValue(value, DbType.String);

        /// <summary>
        /// A comparison of two expressions.
        /// </summary>
        /// <param name="left">The left side.</param>
        /// <param name="op">The comparison: Eq, Neq, Ls, Le, Gt, Ge or Like.</param>
        /// <param name="right">The right side.</param>
        public static SqlExpr Compare(SqlExpr left, CmpOp op, SqlExpr right) => SqlFactory.Compare(Required(left, nameof(left)), op, Required(right, nameof(right)));

        /// <summary>
        /// The condition that two expressions are equal.
        /// </summary>
        public static SqlExpr Eq(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Eq, right);

        /// <summary>
        /// The condition that two expressions are not equal.
        /// </summary>
        public static SqlExpr Neq(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Neq, right);

        /// <summary>
        /// The condition that the left expression is less than the right one.
        /// </summary>
        public static SqlExpr Ls(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Ls, right);

        /// <summary>
        /// The condition that the left expression is less than or equal to the right one.
        /// </summary>
        public static SqlExpr Le(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Le, right);

        /// <summary>
        /// The condition that the left expression is greater than the right one.
        /// </summary>
        public static SqlExpr Gt(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Gt, right);

        /// <summary>
        /// The condition that the left expression is greater than or equal to the right one.
        /// </summary>
        public static SqlExpr Ge(SqlExpr left, SqlExpr right) => Compare(left, CmpOp.Ge, right);

        /// <summary>
        /// The condition that a string expression matches a LIKE pattern.
        /// </summary>
        public static SqlExpr Like(SqlExpr value, SqlExpr pattern) => Compare(value, CmpOp.Like, pattern);

        /// <summary>
        /// The condition that an expression is NULL.
        /// </summary>
        public static SqlExpr IsNull(SqlExpr operand) => new SqlIsNull(Required(operand, nameof(operand)));

        /// <summary>
        /// The condition that an expression is not NULL.
        /// </summary>
        public static SqlExpr NotNull(SqlExpr operand) => new SqlIsNull(Required(operand, nameof(operand)), true);

        /// <summary>
        /// The condition that an expression is one of the listed values.
        /// </summary>
        /// <param name="operand">The expression.</param>
        /// <param name="items">The values; at least one.</param>
        public static SqlExpr In(SqlExpr operand, params SqlExpr[] items) => new SqlIn(Required(operand, nameof(operand)), List(items));

        /// <summary>
        /// The condition that an expression is none of the listed values.
        /// </summary>
        /// <param name="operand">The expression.</param>
        /// <param name="items">The values; at least one.</param>
        public static SqlExpr NotIn(SqlExpr operand, params SqlExpr[] items) => new SqlIn(Required(operand, nameof(operand)), List(items), true);

        /// <summary>
        /// The condition that an expression is one of the rows of a subquery.
        ///
        /// The subquery is the statement of the builder as it is now; it is compiled together with the query that uses it.
        /// </summary>
        /// <param name="operand">The expression.</param>
        /// <param name="subquery">A select, union or hierarchical select builder.</param>
        public static SqlExpr In(SqlExpr operand, AQueryBuilder subquery) => new SqlIn(Required(operand, nameof(operand)), Statement(subquery));

        /// <summary>
        /// The condition that an expression is none of the rows of a subquery.
        /// </summary>
        /// <param name="operand">The expression.</param>
        /// <param name="subquery">A select, union or hierarchical select builder.</param>
        public static SqlExpr NotIn(SqlExpr operand, AQueryBuilder subquery) => new SqlIn(Required(operand, nameof(operand)), Statement(subquery), true);

        /// <summary>
        /// The condition that a subquery returns at least one row.
        /// </summary>
        /// <param name="subquery">A select, union or hierarchical select builder.</param>
        public static SqlExpr Exists(AQueryBuilder subquery) => new SqlExists(Statement(subquery));

        /// <summary>
        /// The condition that a subquery returns no rows.
        /// </summary>
        /// <param name="subquery">A select, union or hierarchical select builder.</param>
        public static SqlExpr NotExists(AQueryBuilder subquery) => new SqlExists(Statement(subquery), true);

        /// <summary>
        /// The value of a subquery that returns one row of one column.
        /// </summary>
        /// <param name="subquery">A select, union or hierarchical select builder.</param>
        public static SqlExpr Subquery(AQueryBuilder subquery) => Statement(subquery);

        /// <summary>
        /// The conjunction of conditions.
        /// </summary>
        /// <param name="conditions">The conditions; at least one.</param>
        public static SqlExpr And(params SqlExpr[] conditions) => Logical(SqlLogicalOp.And, conditions);

        /// <summary>
        /// The disjunction of conditions.
        /// </summary>
        /// <param name="conditions">The conditions; at least one.</param>
        public static SqlExpr Or(params SqlExpr[] conditions) => Logical(SqlLogicalOp.Or, conditions);

        /// <summary>
        /// The negation of a condition.
        /// </summary>
        public static SqlExpr Not(SqlExpr condition) => new SqlNot(Condition(condition, nameof(condition)));

        /// <summary>
        /// The sum of two expressions.
        /// </summary>
        public static SqlExpr Add(SqlExpr left, SqlExpr right) => Binary(SqlBinaryOp.Add, left, right);

        /// <summary>
        /// The difference of two expressions.
        /// </summary>
        public static SqlExpr Subtract(SqlExpr left, SqlExpr right) => Binary(SqlBinaryOp.Subtract, left, right);

        /// <summary>
        /// The product of two expressions.
        /// </summary>
        public static SqlExpr Multiply(SqlExpr left, SqlExpr right) => Binary(SqlBinaryOp.Multiply, left, right);

        /// <summary>
        /// The quotient of two expressions.
        /// </summary>
        public static SqlExpr Divide(SqlExpr left, SqlExpr right) => Binary(SqlBinaryOp.Divide, left, right);

        /// <summary>
        /// The concatenation of two string expressions.
        /// </summary>
        public static SqlExpr Concat(SqlExpr left, SqlExpr right) => Binary(SqlBinaryOp.Concat, left, right);

        /// <summary>
        /// A function of the dialect applied to arguments.
        /// </summary>
        /// <param name="function">The function.</param>
        /// <param name="arguments">The arguments, as the function takes them.</param>
        public static SqlExpr Function(SqlFunctionId function, params SqlExpr[] arguments)
        {
            if (arguments == null)
                throw new ArgumentNullException(nameof(arguments));
            return new SqlCall(function, arguments);
        }

        /// <summary>
        /// A geometry function of the dialect.
        ///
        /// [clink=Gehtsoft.EF.Db.SqlDb.SqlGeoFunctionId.FromWkb.ZP4]FromWkb[/clink] makes a geometry of a WKB value, for
        /// example `Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter("shape", DbType.Binary), srid: 4326)`
        /// as the value of a geometry column of an insert or an update. Distance takes two geometries; every other
        /// function takes one.
        /// </summary>
        /// <param name="function">The function.</param>
        /// <param name="geometry">The geometry; for FromWkb, the WKB value.</param>
        /// <param name="other">The second geometry of Distance; null otherwise.</param>
        /// <param name="srid">The SRID of the geometry FromWkb makes; 0 otherwise.</param>
        /// <param name="tolerance">The tolerance of the measure, for the dialects that take one (Oracle); 0 for their default.</param>
        public static SqlExpr Geometry(SqlGeoFunctionId function, SqlExpr geometry, SqlExpr other = null, int srid = 0, double tolerance = 0)
        {
            Required(geometry, nameof(geometry));
            if (function == SqlGeoFunctionId.Distance)
            {
                if (other == null)
                    throw new ArgumentNullException(nameof(other), "Distance takes two geometries");
            }
            else if (other != null)
                throw new ArgumentException($"{function} takes one geometry", nameof(other));
            if (srid != 0 && function != SqlGeoFunctionId.FromWkb)
                throw new ArgumentException("Only FromWkb takes an SRID", nameof(srid));
            if (tolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(tolerance), "The tolerance cannot be negative");
            if (function == SqlGeoFunctionId.FromWkb)
            {
                if (tolerance != 0)
                    throw new ArgumentException("FromWkb takes no tolerance", nameof(tolerance));
                return new SqlGeoFunction(function, parameter: geometry, srid: srid);
            }
            return new SqlGeoFunction(function, a: geometry, b: other, tolerance: tolerance);
        }

        /// <summary>
        /// A geometry predicate of the dialect: a relation of two geometries, a condition.
        /// </summary>
        /// <param name="predicate">The predicate.</param>
        /// <param name="a">The first geometry.</param>
        /// <param name="b">The second geometry.</param>
        /// <param name="distance">The distance of DWithin; 0 otherwise.</param>
        /// <param name="tolerance">The tolerance, for the dialects that take one (Oracle); 0 for their default.</param>
        public static SqlExpr GeometryPredicate(SqlGeoPredicateId predicate, SqlExpr a, SqlExpr b, double distance = 0, double tolerance = 0)
        {
            Required(a, nameof(a));
            Required(b, nameof(b));
            if (predicate == SqlGeoPredicateId.DWithin)
            {
                if (distance < 0)
                    throw new ArgumentOutOfRangeException(nameof(distance), "The distance cannot be negative");
            }
            else if (distance != 0)
                throw new ArgumentException("Only DWithin takes a distance", nameof(distance));
            if (tolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(tolerance), "The tolerance cannot be negative");
            return new SqlGeoPredicate(predicate, a, b, distance, tolerance);
        }

        /// <summary>
        /// An aggregate function of an expression.
        /// </summary>
        /// <param name="function">The aggregate function.</param>
        /// <param name="argument">The expression aggregated; null only for Count, which then counts the rows.</param>
        /// <param name="distinct">True to aggregate the distinct values only.</param>
        public static SqlExpr Aggregate(AggFn function, SqlExpr argument, bool distinct = false) => new SqlAggregate(function, argument, distinct);

        /// <summary>
        /// The number of rows.
        /// </summary>
        public static SqlExpr Count() => new SqlAggregate(AggFn.Count, null);

        /// <summary>
        /// A value chosen by a condition.
        /// </summary>
        /// <param name="when">The condition.</param>
        /// <param name="then">The value when the condition is true.</param>
        /// <param name="otherwise">The value otherwise; null for NULL.</param>
        public static SqlExpr Case(SqlExpr when, SqlExpr then, SqlExpr otherwise = null)
            => Case(new[] { (when, then) }, otherwise);

        /// <summary>
        /// A value chosen by the first of several conditions that is true.
        /// </summary>
        /// <param name="branches">The conditions and their values, in order; at least one.</param>
        /// <param name="otherwise">The value when no condition is true; null for NULL.</param>
        public static SqlExpr Case(IEnumerable<(SqlExpr When, SqlExpr Then)> branches, SqlExpr otherwise = null)
        {
            if (branches == null)
                throw new ArgumentNullException(nameof(branches));
            var list = branches.ToList();
            foreach (var (when, _) in list)
                Condition(when, nameof(branches));
            return new SqlCase(list, otherwise);
        }

        // ---- checks ----------------------------------------------------------------------------------------------

        private static SqlExpr Required(SqlExpr expression, string name) => expression ?? throw new ArgumentNullException(name);

        private static SqlExpr Condition(SqlExpr expression, string name)
        {
            Required(expression, name);
            if (!expression.IsCondition)
                throw new ArgumentException("A condition is expected, not a value", name);
            return expression;
        }

        private static SqlValueList List(SqlExpr[] items)
        {
            if (items == null)
                throw new ArgumentNullException(nameof(items));
            if (items.Length == 0)
                throw new ArgumentException("The list needs at least one item", nameof(items));
            return new SqlValueList(items);
        }

        private static SqlExpr Logical(SqlLogicalOp op, SqlExpr[] conditions)
        {
            if (conditions == null)
                throw new ArgumentNullException(nameof(conditions));
            if (conditions.Length == 0)
                throw new ArgumentException("At least one condition is needed", nameof(conditions));
            foreach (SqlExpr condition in conditions)
                Condition(condition, nameof(conditions));
            return SqlLogical.Combine(op, conditions);
        }

        private static SqlExpr Binary(SqlBinaryOp op, SqlExpr left, SqlExpr right)
            => new SqlBinary(op, Required(left, nameof(left)), Required(right, nameof(right)));

        private static SqlSubquery Statement(AQueryBuilder subquery)
        {
            if (subquery == null)
                throw new ArgumentNullException(nameof(subquery));
            SqlQueryStatement statement = subquery.StatementToEmbed()
                ?? throw new ArgumentException("The builder has no statement to embed (only a select, a union or a hierarchical select has one)", nameof(subquery));
            return new SqlSubquery(statement);
        }
    }
}
