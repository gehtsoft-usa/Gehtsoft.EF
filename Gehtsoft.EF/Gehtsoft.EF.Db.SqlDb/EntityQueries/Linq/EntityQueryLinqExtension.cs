using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

#pragma warning disable S1133 // Deprecated code should be removed

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq
{
    /// <summary>
    /// Extensions to use LINQ expressions in queries.
    /// </summary>
    public static class EntityQueryLinqExtension
    {
        internal static void AddToResultset(this SelectEntitiesQueryBase query, Expression expression, string alias)
        {
            ExpressionCompiler.Result result = new ExpressionCompiler(query).Projection(expression);
            if (result.DynamicPropertyType != null)
            {
                DynamicPropertyValueType type = result.DynamicPropertyType.Value;
                query.AddToResultset(result.Node, SelectEntitiesQueryBase.ClrTypeOf(type), new SelectEntitiesQueryBase.DynamicPropertyResultDecoder(type), alias);
            }
            else if (result.JsonValueType != null)
                query.AddToResultset(result.Node, expression.Type, SelectEntitiesQueryBase.JsonResultDecoder.For(result.JsonValueType.Value), alias);
            else
                query.AddToResultset(result.Node, expression.Type, null, alias);
        }

        /// <summary>
        /// Adds expression that involves one entity to the resultset.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="TRes"></typeparam>
        /// <param name="query"></param>
        /// <param name="expression"></param>
        /// <param name="alias"></param>
        public static void AddToResultset<T, TRes>(this SelectEntitiesQueryBase query, Expression<Func<T, TRes>> expression, string alias = null) => AddToResultset(query, expression.Body, alias);

        /// <summary>
        /// Adds expression that involves two entities to the resultset.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="T1"></typeparam>
        /// <typeparam name="TRes"></typeparam>
        /// <param name="query"></param>
        /// <param name="expression"></param>
        /// <param name="alias"></param>
        public static void AddToResultset<T, T1, TRes>(this SelectEntitiesQueryBase query, Expression<Func<T, T1, TRes>> expression, string alias = null) => AddToResultset(query, expression.Body, alias);

        internal static void AddOrderBy(this SelectEntitiesQueryBase query, Expression expression, SortDir direction)
        {
            query.AddOrderBy(new ExpressionCompiler(query).Value(expression), direction);
        }

        /// <summary>
        /// Adds expression to the order by
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="query"></param>
        /// <param name="expression"></param>
        /// <param name="direction"></param>
        public static void AddOrderBy<T>(this SelectEntitiesQueryBase query, Expression<Func<T, object>> expression, SortDir direction = SortDir.Asc) => AddOrderBy(query, expression.Body, direction);

        internal static void AddGroupBy(this SelectEntitiesQueryBase query, Expression expression)
        {
            query.AddGroupBy(new ExpressionCompiler(query).Value(expression));
        }

        /// <summary>
        /// Adds expression to the group by
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="query"></param>
        /// <param name="expression"></param>
        public static void AddGroupBy<T>(this SelectEntitiesQueryBase query, Expression<Func<T, object>> expression) => AddGroupBy(query, expression.Body);

        internal static void AddEntity(this SelectEntitiesQueryBase query, Type type, TableJoinType joinType, Expression joinExpression)
        {
            var x = query.AddEntity(type, TableJoinType.None);
            SqlExpr condition = new ExpressionCompiler(query).Condition(joinExpression);
            x.JoinType = joinType;
            x.On.AddCondition(LogOp.And, condition);
        }

        /// <summary>
        /// Adds entity to the query using the specified expression to join
        /// </summary>
        /// <typeparam name="T1"></typeparam>
        /// <typeparam name="T2"></typeparam>
        /// <param name="query"></param>
        /// <param name="type"></param>
        /// <param name="joinType"></param>
        /// <param name="joinExpression"></param>
        public static void AddEntity<T1, T2>(this SelectEntitiesQueryBase query, Type type, TableJoinType joinType, Expression<Func<T1, T2, bool>> joinExpression) => AddEntity(query, type, joinType, joinExpression.Body);

        /// <summary>
        /// Adds entity to the query using the specified expression that connects new entity to two other entities.
        /// </summary>
        /// <typeparam name="T1"></typeparam>
        /// <typeparam name="T2"></typeparam>
        /// <typeparam name="T3"></typeparam>
        /// <param name="query"></param>
        /// <param name="type"></param>
        /// <param name="joinType"></param>
        /// <param name="joinExpression"></param>
        public static void AddEntity<T1, T2, T3>(this SelectEntitiesQueryBase query, Type type, TableJoinType joinType, Expression<Func<T1, T2, T3, bool>> joinExpression) => AddEntity(query, type, joinType, joinExpression.Body);

        /// <summary>
        /// Add the value to set to all the records for the specified property.
        /// </summary>
        /// <typeparam name="TE"></typeparam>
        /// <typeparam name="TR"></typeparam>
        /// <param name="query"></param>
        /// <param name="propertyName"></param>
        /// <param name="expression"></param>
        public static void AddUpdateColumn<TE, TR>(this MultiUpdateEntityQuery query, string propertyName, Expression<Func<TE, TR>> expression)
        {
            query.AddUpdateColumn(propertyName, new ExpressionCompiler(query).Value(expression.Body));
        }
    }

    /// <summary>
    /// Extensions to use LINQ expressions in query conditions.
    /// </summary>
    public static class EntityQueryConditionLinqExtension
    {
        internal static EntityQueryConditionBuilder AddCondition(this EntityQueryConditionBuilder builder, LogOp op, Expression expression)
        {
            builder.AddCondition(op, new ExpressionCompiler(builder.BaseQuery).Condition(expression));
            return builder;
        }

        /// <summary>
        /// Add the expression to a condition and connect it using And.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="builder"></param>
        /// <param name="expression"></param>
        public static EntityQueryConditionBuilder Expression<T>(this EntityQueryConditionBuilder builder, Expression<Func<T, bool>> expression) => builder.AddCondition(LogOp.And, expression.Body);

        /// <summary>
        /// Add the expression, that uses two entities, to a query condition and connect it using And.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="T1"></typeparam>
        /// <param name="builder"></param>
        /// <param name="expression"></param>
        public static EntityQueryConditionBuilder Expression<T, T1>(this EntityQueryConditionBuilder builder, Expression<Func<T, T1, bool>> expression) => builder.AddCondition(LogOp.And, expression.Body);

        /// <summary>
        /// Add the expression and connect it using the specified logical operator.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="builder"></param>
        /// <param name="logOp"></param>
        /// <param name="expression"></param>
        public static EntityQueryConditionBuilder Expression<T>(this EntityQueryConditionBuilder builder, LogOp logOp, Expression<Func<T, bool>> expression) => builder.AddCondition(logOp, expression.Body);

        internal static SingleEntityQueryConditionBuilder Expression(this SingleEntityQueryConditionBuilder builder, Expression expression)
        {
            builder.Expression(new ExpressionCompiler(builder.Builder.BaseQuery).Value(expression));
            return builder;
        }

        /// <summary>
        /// Sets a condition to the expression.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="builder"></param>
        /// <param name="expression"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Expression<T>(this SingleEntityQueryConditionBuilder builder, Expression<Func<T, bool>> expression) => builder.Expression(expression.Body);

        /// <summary>
        /// Sets a condition to the expression that uses two entities.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <typeparam name="T1"></typeparam>
        /// <param name="builder"></param>
        /// <param name="expression"></param>
        /// <returns></returns>
        public static SingleEntityQueryConditionBuilder Expression<T, T1>(this SingleEntityQueryConditionBuilder builder, Expression<Func<T, T1, bool>> expression) => builder.Expression(expression.Body);
    }

    [ExcludeFromCodeCoverage]
    [DocgenIgnore]
    public static class EntityQueryLinqExtensionBackwardCompatibility
    {
        [Obsolete("Use Where property of the query instead")]
        internal static void AddWhereFilter(this ConditionEntityQueryBase query, LogOp logOp, Expression expression)
        {
            query.Where.AddCondition(logOp, new ExpressionCompiler(query).Condition(expression));
        }

        [Obsolete("Use Where property of the query instead")]
        public static void AddWhereFilter<T>(this ConditionEntityQueryBase query, Expression<Func<T, bool>> expression) => query.AddWhereFilter(LogOp.And, expression.Body);

        [Obsolete("Use Where property of the query instead")]
        public static void AddWhereFilter<T, T1>(this ConditionEntityQueryBase query, Expression<Func<T, T1, bool>> expression) => query.AddWhereFilter(LogOp.And, expression.Body);

        [Obsolete("Use Where property of the query instead")]
        public static void AddWhereFilter<T>(this ConditionEntityQueryBase query, LogOp logOp, Expression<Func<T, bool>> expression) => query.AddWhereFilter(logOp, expression.Body);

        [Obsolete("Use Where property of the query instead")]
        public static void AddWhereFilter<T, T1>(this SelectEntitiesQueryBase query, LogOp logOp, Expression<Func<T, T1, bool>> expression) => query.AddWhereFilter(logOp, expression.Body);
    }
}
