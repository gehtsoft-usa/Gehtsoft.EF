using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq
{
    internal class ExpressionCompiler
    {
        internal class ExpressionParameter
        {
            internal string Name { get; set; }
            internal object Value { get; set; }
            internal Delegate CompiledExpression { get; set; }

            // When set, the resolved value is encoded into its dynamic-property storage form
            // (bool -> 0/1, DateTime -> UTC ticks) before being bound - so a comparison against a
            // bool/DateTime dynamic property (whose column stores the encoded value) is correct.
            internal DynamicPropertyValueType? EncodeAs { get; set; }

            // When set, the resolved value is encoded into the JSON extraction's form for this DbType
            // (SqlDbLanguageSpecifics.JsonEncodeValue) before being bound - so a comparison against a
            // JSON bool/DateTime value is correct on every driver.
            internal DbType? JsonEncodeAs { get; set; }
        }

        internal class Result
        {
            public StringBuilder Expression { get; } = new StringBuilder();
            public List<ExpressionParameter> Params { get; set; } = new List<ExpressionParameter>();
            public bool IsParameterExpression { get; private set; }
            public bool HasAggregates { get; set; }

            // Set when this expression is a dynamic property read (its value column). Carries the
            // declared value type so ProcessBinary can encode a compared constant and the read path
            // can decode a projected value. Null for every ordinary expression.
            public DynamicPropertyValueType? DynamicPropertyType { get; set; }

            // Set when this expression is a JSON value extraction. Carries the extraction DbType so
            // ProcessBinary can encode a compared constant (bool/DateTime) and the read path can decode
            // a projected value. Null for every ordinary expression.
            public DbType? JsonValueType { get; set; }

            public Result()
            {
                IsParameterExpression = false;
            }

            public Result(SqlDbLanguageSpecifics specifics, string name, object value)
            {
                IsParameterExpression = true;
                Expression.Append(specifics.ParameterInQueryPrefix).Append(name);
                Params.Add(new ExpressionParameter() { Name = specifics.ParameterPrefix + name, Value = value });
            }

            public void Add(Result otherResult)
            {
                Params.AddRange(otherResult.Params);
                Expression.Append(otherResult.Expression);
                IsParameterExpression = false;
            }

            public void AddWithoutExpression(Result otherResult)
            {
                Params.AddRange(otherResult.Params);
                IsParameterExpression = false;
            }
        }

        private static string NextLeqParam => QueryNames.Placeholder("leq");

        private readonly ConditionEntityQueryBase mQuery;
        private readonly SqlDbLanguageSpecifics mSpecifics;

        public ExpressionCompiler(ConditionEntityQueryBase query)
        {
            mQuery = query;
            mSpecifics = mQuery.Query.Connection.GetLanguageSpecifics();
        }

        [ExcludeFromCodeCoverage]
        public void ThrowExpressionType(Type type, string parameterName) => throw new ArgumentException($"Unsupported LINQ expression class {type.Name}", parameterName);

        [ExcludeFromCodeCoverage]
        public void ThrowExpressionOperation(ExpressionType type, string parameterName) => throw new ArgumentException($"Unsupported LINQ expression type {type}", parameterName);

        public void ThrowUnknowPropertyOfType(Type type, string property, string parameterName) => throw new ArgumentException($"Unknown property {property} of {type.Name}", parameterName);

#pragma warning disable S3928 // Parameter names used into ArgumentException constructors should match an existing one 
        [ExcludeFromCodeCoverage]
        public void ThrowQueryArgument() => throw new ArgumentException("The operation requires a sub query as an argument", "subquery");

        [ExcludeFromCodeCoverage]
        public void ThrowReferenceArgument() => throw new ArgumentException("The operation requires a reference as an argument", "reference");
#pragma warning restore S3928 // Parameter names used into ArgumentException constructors should match an existing one 

        public Result Visit<T, TR>(Expression<Func<T, TR>> expression) => Visit(expression.Body);

        public Result Visit<T, T1, TR>(Expression<Func<T, T1, TR>> expression) => Visit(expression.Body);

        public Result Visit(Expression node)
        {
            if (node is ConstantExpression constantExpression)
            {
                return new Result(mSpecifics, NextLeqParam, (constantExpression).Value);
            }
            else if (node is UnaryExpression unaryExpression)
            {
                if (unaryExpression.NodeType == ExpressionType.Quote)
                {
                    LambdaExpression expression = (LambdaExpression)unaryExpression.Operand;
                    return Visit(expression.Body);
                }
                else
                {
                    Result arg = unaryExpression.NodeType == ExpressionType.Not ? VisitCondition(unaryExpression.Operand) : Visit(unaryExpression.Operand);
                    if (arg.IsParameterExpression)
                    {
                        arg.Params[0].Value = node;
                        return arg;
                    }
                    else
                    {
                        return ProcessUnary(unaryExpression, arg);
                    }
                }
            }
            else if (node is MemberExpression memberExpression)
            {
                // a static member (e.g. DateTime.Now) is a value evaluated locally, like a captured variable
                if (memberExpression.Expression == null)
                    return new Result(mSpecifics, NextLeqParam, node);

                Result res = new Result();
                if (memberExpression.Expression.Type == typeof(DateTime))
                {
                    if (memberExpression.Member.Name == nameof(DateTime.Year))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Year, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    if (memberExpression.Member.Name == nameof(DateTime.Month))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Month, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    if (memberExpression.Member.Name == nameof(DateTime.Day))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Day, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    if (memberExpression.Member.Name == nameof(DateTime.Hour))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Hour, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    if (memberExpression.Member.Name == nameof(DateTime.Minute))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Minute, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    if (memberExpression.Member.Name == nameof(DateTime.Second))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Second, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    throw new ArgumentException($"The property {memberExpression.Member.Name} of DateTime type is not supported", nameof(node));
                }
                else if (memberExpression.Expression.Type == typeof(string))
                {
                    if (memberExpression.Member.Name == nameof(string.Length))
                    {
                        var e = Visit(memberExpression.Expression);
                        res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Length, new string[] { e.Expression.ToString() }));
                        res.AddWithoutExpression(e);
                        return res;
                    }
                    throw new ArgumentException($"The property {memberExpression.Member.Name} of string type is not supported", nameof(node));
                }
                else
                {
                    // A member chain that descends into a JSON property (e.g. e.Profile.Address.State)
                    // is a JSON value extraction, not a mapped column - resolve it before the normal
                    // column lookup, which would otherwise reject it.
                    if (TryResolveJson(memberExpression, out string jsonAlias, out string jsonPath, out Type jsonLeaf))
                    {
                        DbType jsonDbType = JsonDbType(jsonLeaf, nameof(node));
                        res.Expression.Append(mSpecifics.JsonExtract(jsonAlias, jsonPath, jsonDbType, false));
                        res.JsonValueType = jsonDbType;
                        return res;
                    }

                    EntityQueryWithWhereBuilder.EntityQueryItem queryPath = IsQueryPath(memberExpression);
                    if (queryPath != null)
                    {
                        ConditionEntityQueryBase.InQueryName n = mQuery.GetReference(queryPath);
                        res.Expression.Append(n.Alias);
                        return res;
                    }
                    else
                    {
                        return new Result(mSpecifics, NextLeqParam, node);
                    }
                }
            }
            else if (node is BinaryExpression binaryExpression)
            {
                // A terminal array-element access into a JSON property (e.g. e.Profile.Scores[0]) is a
                // JSON value extraction with an [index] path step.
                if (binaryExpression.NodeType == ExpressionType.ArrayIndex)
                {
                    Result jsonArray = TryResolveJsonArray(binaryExpression);
                    if (jsonArray != null)
                        return jsonArray;
                }
                bool logical = binaryExpression.NodeType == ExpressionType.AndAlso || binaryExpression.NodeType == ExpressionType.OrElse ||
                               binaryExpression.NodeType == ExpressionType.And || binaryExpression.NodeType == ExpressionType.Or;
                Result left = logical ? VisitCondition(binaryExpression.Left) : Visit(binaryExpression.Left);
                Result right = logical ? VisitCondition(binaryExpression.Right) : Visit(binaryExpression.Right);
                if (left.IsParameterExpression && right.IsParameterExpression)
                {
                    left.Params[0].Value = node;
                    return left;
                }
                else
                {
                    return ProcessBinary(binaryExpression, left, right);
                }
            }
            else if (node is MethodCallExpression methodCallExpression)
            {
                return ProcessCall(methodCallExpression);
            }
            else if (node is ConditionalExpression conditionalExpression)
            {
                return ProcessConditional(conditionalExpression);
            }
            else if (node.NodeType == ExpressionType.Parameter)
            {
                ParameterExpression param = (ParameterExpression)node;
                Type parameterType = param.Type;
                EntityQueryWithWhereBuilder.EntityQueryItem r = mQuery.GetItem(parameterType, AllEntities.Inst[parameterType].PrimaryKey.ID, 0);
                if (r == null)
                    ThrowExpressionType(node.Type, nameof(node));
                Result res = new Result();
                if (r != null)
                    res.Expression.Append(r.QueryEntity.Alias ?? "").Append('.').Append(r.Column.Name);
                return res;
            }
            else
            {
                ThrowExpressionType(node.Type, nameof(node));
                return null;
            }
        }

        /// <summary>
        /// Translates an expression used as a condition: a where or join condition, an operand of a logical operation, the
        /// condition of a conditional expression.
        /// </summary>
        internal Result VisitCondition(Expression node)
        {
            // a where condition comes as a quoted lambda
            if (node.NodeType == ExpressionType.Quote)
                node = ((UnaryExpression)node).Operand;
            if (node is LambdaExpression lambda)
                node = lambda.Body;

            // A bool condition ? a : b as a condition: (condition AND a) OR (NOT condition AND b). A CASE would
            // return a and b as values, and a condition is not a value in SQL Server and Oracle.
            if (node is ConditionalExpression conditional && (Nullable.GetUnderlyingType(node.Type) ?? node.Type) == typeof(bool))
            {
                Result test = Visit(conditional.Test);
                if (test.IsParameterExpression)
                    return VisitCondition(Decide(conditional.Test) ? conditional.IfTrue : conditional.IfFalse);
                test = AsCondition(conditional.Test, test);
                Result notTest = VisitCondition(conditional.Test);
                Result whenTrue = VisitCondition(conditional.IfTrue);
                Result whenFalse = VisitCondition(conditional.IfFalse);

                Result logic = new Result();
                logic.Expression.Append("((");
                logic.Add(test);
                logic.Expression.Append(" AND ");
                logic.Add(whenTrue);
                logic.Expression.Append(") OR (NOT (");
                logic.Add(notTest);
                logic.Expression.Append(") AND ");
                logic.Add(whenFalse);
                logic.Expression.Append("))");
                logic.HasAggregates = test.HasAggregates || whenTrue.HasAggregates || whenFalse.HasAggregates;
                return logic;
            }

            return AsCondition(node, Visit(node));
        }

        // The value of a condition that does not depend on the rows (a captured value), decided before the query is sent.
        private static bool Decide(Expression condition) => Expression.Lambda(condition).Compile().DynamicInvoke() is bool b && b;

        // A bool value is not a condition in SQL Server and Oracle: a bool column becomes column = true, and a captured
        // value is decided now. Comparisons, logical operations and calls are conditions already.
        private Result AsCondition(Expression node, Result value)
        {
            if ((Nullable.GetUnderlyingType(node.Type) ?? node.Type) != typeof(bool))
                return value;

            Result result = new Result();
            if (value.IsParameterExpression)
            {
                result.Expression.Append(Decide(node) ? "(1 = 1)" : "(1 = 0)");
                return result;
            }

            if (!(node is MemberExpression))
                return value;

            Result truth = new Result(mSpecifics, NextLeqParam, true);
            MarkDynamicPropertyEncoding(value, truth);
            MarkJsonEncoding(value, truth);
            result.Expression.Append("(");
            result.Add(value);
            result.Expression.Append(" = ");
            result.Add(truth);
            result.Expression.Append(")");
            result.HasAggregates = value.HasAggregates;
            return result;
        }

        // condition ? a : b is CASE WHEN condition THEN a ELSE b END. A condition that does not depend on the
        // rows (a captured value) is decided now, and only the chosen branch is translated.
        private Result ProcessConditional(ConditionalExpression node)
        {
            Result test;
            if (node.Test is ConditionalExpression)
                test = VisitCondition(node.Test);
            else
            {
                test = Visit(node.Test);
                if (test.IsParameterExpression)
                    return Visit(Decide(node.Test) ? node.IfTrue : node.IfFalse);
                test = AsCondition(node.Test, test);
            }
            Result whenTrue = Visit(node.IfTrue);
            Result whenFalse = Visit(node.IfFalse);

            Result result = new Result();
            result.Expression.Append("(CASE WHEN ");
            result.Add(test);
            result.Expression.Append(" THEN ");
            result.Add(whenTrue);
            result.Expression.Append(" ELSE ");
            result.Add(whenFalse);
            result.Expression.Append(" END)");
            result.HasAggregates = test.HasAggregates || whenTrue.HasAggregates || whenFalse.HasAggregates;
            return result;
        }

        // &, | and ~ on integers are bitwise; SQL AND, OR and NOT are logical, so only bool operands are translated.
        private static void RejectBitwise(ExpressionType operation, Type operandType)
        {
            if ((operation == ExpressionType.And || operation == ExpressionType.Or || operation == ExpressionType.Not) &&
                (Nullable.GetUnderlyingType(operandType) ?? operandType) != typeof(bool))
                throw new NotSupportedException($"The bitwise operation {operation} on {operandType.Name} is not supported");
        }

        private Result ProcessUnary(UnaryExpression node, Result arg)
        {
            RejectBitwise(node.NodeType, node.Operand.Type);
            Result result = new Result();
            result.Expression.Append("(");
            switch (node.NodeType)
            {
                case ExpressionType.Convert:
                    Type sourceConvertType = Nullable.GetUnderlyingType(node.Operand.Type) ?? node.Operand.Type;
                    Type targetConvertType = Nullable.GetUnderlyingType(node.Type) ?? node.Type;
                    if (sourceConvertType.IsEnum)
                        sourceConvertType = Enum.GetUnderlyingType(sourceConvertType);
                    if (targetConvertType.IsEnum)
                        targetConvertType = Enum.GetUnderlyingType(targetConvertType);
                    if (sourceConvertType == targetConvertType)
                        return arg;
                    if (node.Type == typeof(int) || node.Type == typeof(short) || node.Type == typeof(long))
                    {
                        result.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToInteger, new string[] { arg.Expression.ToString() }));
                        result.Params.AddRange(arg.Params);
                    }
                    else if (node.Type == typeof(double) || node.Type == typeof(float))
                    {
                        result.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToDouble, new string[] { arg.Expression.ToString() }));
                        result.Params.AddRange(arg.Params);
                    }
                    else if (node.Type == typeof(DateTime))
                    {
                        result.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToDate, new string[] { arg.Expression.ToString() }));
                        result.Params.AddRange(arg.Params);
                    }
                    else if (node.Type == typeof(string))
                    {
                        result.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToString, new string[] { arg.Expression.ToString() }));
                    }
                    else
                    {
                        return arg;
                    }
                    break;

                case ExpressionType.UnaryPlus:
                    result.Expression.Append("+(");
                    result.Add(arg);
                    result.Expression.Append(")");
                    break;

                case ExpressionType.Negate:
                    result.Expression.Append("-(");
                    result.Add(arg);
                    result.Expression.Append(")");
                    break;

                case ExpressionType.Not:
                    result.Expression.Append("NOT (");
                    result.Add(arg);
                    result.Expression.Append(")");
                    break;
            }
            result.Expression.Append(")");
            result.HasAggregates = arg.HasAggregates;
            return result;
        }

        // Whether the result is a single bound value that is null: a null constant, or a captured or static
        // value that evaluates to null now. The parameters are bound right after the compilation, so the
        // value checked here is the value that would be bound.
        private static bool IsNullValue(Result r)
        {
            if (!r.IsParameterExpression || r.Params.Count != 1)
                return false;

            ExpressionParameter p = r.Params[0];
            if (p.Value == null)
                return true;
            if (!(p.Value is Expression e))
                return false;
            if (e.Type.IsValueType && Nullable.GetUnderlyingType(e.Type) == null)
                return false;
            if (p.CompiledExpression == null)
                p.CompiledExpression = Expression.Lambda(e).Compile();
            return p.CompiledExpression.DynamicInvoke() == null;
        }

        private Result ProcessBinary(BinaryExpression node, Result left, Result right)
        {
            RejectBitwise(node.NodeType, node.Left.Type);
            Result result = new Result();

            // a comparison with null (a constant or a captured value that is null) is IS [NOT] NULL;
            // keep the null on the right so the switch below handles both "x == null" and "null == x"
            bool nullCheck = false;
            if (node.NodeType == ExpressionType.Equal || node.NodeType == ExpressionType.NotEqual)
            {
                if (IsNullValue(right))
                    nullCheck = true;
                else if (IsNullValue(left))
                {
                    (left, right) = (right, left);
                    nullCheck = true;
                }
            }

            MarkDynamicPropertyEncoding(left, right);
            MarkJsonEncoding(left, right);

            if (node.NodeType == ExpressionType.Add &&
                node.Left.Type == typeof(string) &&
                node.Right.Type == typeof(string))
            {
                result.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Concat, new string[] { left.Expression.ToString(), right.Expression.ToString() }));
                result.AddWithoutExpression(left);
                result.AddWithoutExpression(right);
                return result;
            }

            result.Expression.Append("(");
            result.HasAggregates = left.HasAggregates || right.HasAggregates;
            result.Add(left);

            string op;
            bool suppressRight = false;

            switch (node.NodeType)
            {
                case ExpressionType.Add:
                    op = "+";
                    break;

                case ExpressionType.Subtract:
                    op = "-";
                    break;

                case ExpressionType.Multiply:
                    op = "*";
                    break;

                case ExpressionType.Divide:
                    op = "/";
                    break;

                case ExpressionType.And:
                    op = " AND ";
                    break;

                case ExpressionType.AndAlso:
                    op = " AND ";
                    break;

                case ExpressionType.Or:
                    op = " OR ";
                    break;

                case ExpressionType.OrElse:
                    op = " OR ";
                    break;

                case ExpressionType.Equal:
                    op = nullCheck ? " IS NULL" : "=";
                    suppressRight = nullCheck;
                    break;

                case ExpressionType.NotEqual:
                    op = nullCheck ? " IS NOT NULL" : "<>";
                    suppressRight = nullCheck;
                    break;

                case ExpressionType.GreaterThan:
                    op = ">";
                    break;

                case ExpressionType.GreaterThanOrEqual:
                    op = ">=";
                    break;

                case ExpressionType.LessThan:
                    op = "<";
                    break;

                case ExpressionType.LessThanOrEqual:
                    op = "<=";
                    break;

                default:
                    ThrowExpressionOperation(node.NodeType, nameof(node));
                    return null;
            }

            result.Expression.Append(op);
            if (!suppressRight)
                result.Add(right);

            result.Expression.Append(")");
            return result;
        }

        // Translates a SqlSpatial.* marker call into a geometry predicate (complete boolean condition) or a
        // geometry scalar operand. The first argument is the geometry column (resolved to its ColumnInfo so
        // column.Geometry.Srid is available, like TryResolveJson reads column.Json); the operand is a bound
        // WKB byte[] wrapped in the dialect FromWkb constructor; rendering delegates to the driver's
        // GeometryPredicate / GeometryFunction. Mirrors the entity-level GeoPredicateOf / GeoScalarOf.
        private Result ProcessGeoCall(MethodCallExpression callNode)
        {
            if ((callNode.Arguments?.Count ?? 0) < 1 || !(callNode.Arguments[0] is MemberExpression columnMember))
                throw new ArgumentException("A spatial function requires a geometry property as its first argument", nameof(callNode));

            EntityQueryWithWhereBuilder.EntityQueryItem item = IsQueryPath(columnMember);
            if (item == null || item.Column == null || item.Column.Geometry == null)
                throw new ArgumentException("A spatial function requires a geometry property as its first argument", nameof(callNode));

            string a = mQuery.GetReference(item).Alias;
            int srid = item.Column.Geometry.Srid;
            string name = callNode.Method.Name;
            Result res = new Result();

            if (TryGeoPredicate(name, out SqlGeoPredicateId predicate))
            {
                Result operand = Visit(callNode.Arguments[1]);
                string b = mSpecifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb, parameter: operand.Expression.ToString(), srid: srid));
                double distance = predicate == SqlGeoPredicateId.DWithin
                    ? Convert.ToDouble(Expression.Lambda(callNode.Arguments[2]).Compile().DynamicInvoke(), System.Globalization.CultureInfo.InvariantCulture)
                    : 0;
                res.Expression.Append(mSpecifics.GeometryPredicate(new GeoPredicateRequest(predicate, a, b, distance)));
                res.AddWithoutExpression(operand);
                return res;
            }

            if (TryGeoScalar(name, out SqlGeoFunctionId scalar))
            {
                string b = null;
                if (scalar == SqlGeoFunctionId.Distance)
                {
                    Result operand = Visit(callNode.Arguments[1]);
                    b = mSpecifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb, parameter: operand.Expression.ToString(), srid: srid));
                    res.AddWithoutExpression(operand);
                }
                res.Expression.Append(mSpecifics.GeometryFunction(new GeoFunctionRequest(scalar, a: a, b: b)));
                return res;
            }

            throw new ArgumentException($"Spatial function {name} is not supported", nameof(callNode));
        }

        private static bool TryGeoPredicate(string name, out SqlGeoPredicateId op)
        {
            switch (name)
            {
                case nameof(SqlSpatial.Intersects): op = SqlGeoPredicateId.Intersects; return true;
                case nameof(SqlSpatial.Contains): op = SqlGeoPredicateId.Contains; return true;
                case nameof(SqlSpatial.Within): op = SqlGeoPredicateId.Within; return true;
                case nameof(SqlSpatial.Disjoint): op = SqlGeoPredicateId.Disjoint; return true;
                case nameof(SqlSpatial.Touches): op = SqlGeoPredicateId.Touches; return true;
                case nameof(SqlSpatial.Overlaps): op = SqlGeoPredicateId.Overlaps; return true;
                case nameof(SqlSpatial.Crosses): op = SqlGeoPredicateId.Crosses; return true;
                case nameof(SqlSpatial.SpatialEquals): op = SqlGeoPredicateId.Equals; return true;
                case nameof(SqlSpatial.DWithin): op = SqlGeoPredicateId.DWithin; return true;
                default: op = default; return false;
            }
        }

        private static bool TryGeoScalar(string name, out SqlGeoFunctionId op)
        {
            switch (name)
            {
                case nameof(SqlSpatial.Area): op = SqlGeoFunctionId.Area; return true;
                case nameof(SqlSpatial.Length): op = SqlGeoFunctionId.Length; return true;
                case nameof(SqlSpatial.Distance): op = SqlGeoFunctionId.Distance; return true;
                case nameof(SqlSpatial.X): op = SqlGeoFunctionId.X; return true;
                case nameof(SqlSpatial.Y): op = SqlGeoFunctionId.Y; return true;
                default: op = default; return false;
            }
        }

        private EntityQueryWithWhereBuilder.EntityQueryItem IsQueryPath(MemberExpression node)
        {
            if (node.Expression != null && node.NodeType == ExpressionType.MemberAccess && node.Member.MemberType == MemberTypes.Property)
            {
                if (node.Expression.NodeType == ExpressionType.Parameter)
                {
                    ParameterExpression leftSide = (ParameterExpression)node.Expression;
                    Type parameterType = leftSide.Type;
                    EntityQueryWithWhereBuilder.EntityQueryItem r = mQuery.GetItem(parameterType, node.Member.Name);
                    return r;
                }
                else if (node.Expression.NodeType == ExpressionType.MemberAccess)
                {
                    EntityQueryWithWhereBuilder.EntityQueryItem rleft = IsQueryPath((MemberExpression)node.Expression);
                    if (node.Member.Name == "Value" &&
                        (node.Expression.Type.IsGenericType && node.Expression.Type.GetGenericTypeDefinition() == typeof(Nullable<>)) &&
                        node.Expression.NodeType == ExpressionType.MemberAccess)
                        return rleft;
                    if (rleft == null)
                        return null;
                    EntityQueryWithWhereBuilder.EntityQueryItem res = mQuery.GetItem($"{rleft.Path}.{node.Member.Name}");
                    if (res == null)
                        throw new ArgumentException("The property does not exists. Check whether the related type is added to the query", nameof(node));
                    return res;
                }
                else if (node.Expression.NodeType == ExpressionType.ArrayIndex)
                {
                    BinaryExpression arrayExpression = (BinaryExpression)node.Expression;
                    if (arrayExpression.Left.NodeType == ExpressionType.Parameter)
                    {
                        Type parameterType = arrayExpression.Left.Type.GetElementType();
                        int occurrence = (int)Expression.Lambda(arrayExpression.Right).Compile().DynamicInvoke();
                        EntityQueryWithWhereBuilder.EntityQueryItem r = mQuery.GetItem(parameterType, node.Member.Name, occurrence);
                        return r;
                    }
                }
                else if (node.Expression.NodeType == ExpressionType.Call)
                {
                    MethodCallExpression call = (MethodCallExpression)node.Expression;
                    if (call.Object.NodeType == ExpressionType.Parameter &&
                        call.Method.Name == "Get" &&
                        call.Arguments.Count == 1 &&
                        call.Arguments[0].Type == typeof(int))
                    {
                        var pe = (ParameterExpression)call.Object;
                        if (pe.Type.IsArray)
                        {
                            var elementType = pe.Type.GetElementType();
                            int occurrence = (int)Expression.Lambda(call.Arguments[0]).Compile().DynamicInvoke();
                            EntityQueryWithWhereBuilder.EntityQueryItem r = mQuery.GetItem(elementType, node.Member.Name, occurrence);
                            return r;
                        }
                    }
                }
                else if (node.Expression.Type == typeof(ConditionEntityQueryBase.InQueryName))
                {
                    object value = Expression.Lambda(node).Compile().DynamicInvoke();
                    return ((ConditionEntityQueryBase.InQueryName)value).Item;
                }
                else
                    return null;
            }
            return null;
        }

        // A dynamic property read is  <entity>.DynamicProperties.Get<T>("name")  - the generic
        // Get<T> on the property bag (the non-generic Get(string) returning object is not it).
        private static bool IsDynamicPropertyGet(MethodCallExpression callNode)
            => callNode.Method.DeclaringType == typeof(DynamicPropertyBag) &&
               callNode.Method.Name == nameof(DynamicPropertyBag.Get) &&
               callNode.Method.IsGenericMethod;

        // Compiles e.DynamicProperties.Get<T>("name") into the value column of a (reused) join to the
        // owner's dynamic-property side table, tagging the result with T's storage type.
        private Result ProcessDynamicPropertyGet(MethodCallExpression callNode)
        {
            if (!(callNode.Object is MemberExpression bagExpression) ||
                bagExpression.Member.Name != nameof(IDynamicPropertiesOwner.DynamicProperties) ||
                !(bagExpression.Expression is ParameterExpression ownerParameter))
                throw new ArgumentException("A dynamic property must be read as '<entity>.DynamicProperties.Get<T>(name)'", nameof(callNode));

            Type declared = callNode.Method.GetGenericArguments()[0];
            Type underlying = Nullable.GetUnderlyingType(declared) ?? declared;
            DynamicPropertyValueType valueType = MapDynamicPropertyType(underlying);

            object nameValue = callNode.Arguments[0] is ConstantExpression nameConstant
                ? nameConstant.Value
                : Expression.Lambda(callNode.Arguments[0]).Compile().DynamicInvoke();
            string name = (string)nameValue;
            if (name == null)
                throw new ArgumentException("The dynamic property name must not be null", nameof(callNode));

            if (!(mQuery is SelectEntitiesQueryBase select))
                throw new InvalidOperationException("Dynamic properties are only supported in LINQ SELECT queries");

            DynamicPropertyJoin join = DynamicPropertyProjection.EnsureJoin(select, ownerParameter.Type, name, 0, valueType);

            Result res = new Result();
            res.Expression.Append(join.ColumnAlias);
            res.DynamicPropertyType = valueType;
            return res;
        }

        private static DynamicPropertyValueType MapDynamicPropertyType(Type underlying)
        {
            if (underlying == typeof(string))
                return DynamicPropertyValueType.String;
            if (underlying == typeof(int))
                return DynamicPropertyValueType.Integer;
            if (underlying == typeof(long))
                return DynamicPropertyValueType.Long;
            if (underlying == typeof(double))
                return DynamicPropertyValueType.Real;
            if (underlying == typeof(bool))
                return DynamicPropertyValueType.Boolean;
            if (underlying == typeof(DateTime))
                return DynamicPropertyValueType.DateTime;
            throw new ArgumentException($"The type '{underlying.FullName}' is not a supported dynamic property value type");
        }

        // When a bool/DateTime dynamic property is one operand of a comparison, the other operand
        // (a constant / captured value) must be bound in the encoded storage form to match the
        // column. Marks that parameter; the actual encoding happens at bind time in
        // BindExpressionParameters. Numeric / string properties need no encoding.
        private static void MarkDynamicPropertyEncoding(Result left, Result right)
        {
            DynamicPropertyValueType? type = left.DynamicPropertyType ?? right.DynamicPropertyType;
            if (type != DynamicPropertyValueType.Boolean && type != DynamicPropertyValueType.DateTime)
                return;

            Result other = left.DynamicPropertyType != null ? right : left;
            if (other.IsParameterExpression && other.Params.Count > 0 && other.Params[0].Value != null)
                other.Params[0].EncodeAs = type;
        }

        // When one side is a JSON bool/DateTime value and the other is a bound constant, the constant
        // must be encoded to the JSON extraction's form (per driver) before binding.
        private static void MarkJsonEncoding(Result left, Result right)
        {
            DbType? type = left.JsonValueType ?? right.JsonValueType;
            if (type != DbType.Boolean && type != DbType.DateTime && type != DbType.DateTime2 && type != DbType.Date)
                return;

            Result other = left.JsonValueType != null ? right : left;
            if (other.IsParameterExpression && other.Params.Count > 0 && other.Params[0].Value != null)
                other.Params[0].JsonEncodeAs = type;
        }

        // Resolves a member chain that descends into a JSON property (e.g. e.Profile.Address.State):
        // the innermost member must resolve (occurrence 0) to a column carrying JSON metadata, and
        // there must be at least one member above it forming the JSON path. Returns the column alias,
        // the JSON path ("$.a.b") and the leaf CLR type.
        private bool TryResolveJson(MemberExpression node, out string alias, out string jsonPath, out Type leafType)
        {
            alias = null;
            jsonPath = null;
            leafType = null;

            List<MemberExpression> members = new List<MemberExpression>();
            Expression current = node;
            while (current is MemberExpression m)
            {
                members.Add(m);
                current = m.Expression;
            }
            if (current == null || current.NodeType != ExpressionType.Parameter || members.Count < 2)
                return false;

            MemberExpression inner = members[members.Count - 1];
            Type parameterType = ((ParameterExpression)current).Type;
            EntityQueryWithWhereBuilder.EntityQueryItem item = mQuery.GetItem(parameterType, inner.Member.Name, 0);
            if (item == null || item.Column == null || item.Column.Json == null)
                return false;

            alias = mQuery.GetReference(item).Alias;
            StringBuilder pathBuilder = new StringBuilder("$");
            for (int i = members.Count - 2; i >= 0; i--)
                pathBuilder.Append('.').Append(members[i].Member.Name);
            jsonPath = pathBuilder.ToString();
            leafType = members[0].Type;
            return true;
        }

        // Resolves e.JsonProperty.Array[index] into a JSON value extraction with an [index] path step.
        private Result TryResolveJsonArray(BinaryExpression node)
        {
            if (!(node.Left is MemberExpression arrayMember))
                return null;
            if (!(node.Right is ConstantExpression indexConstant) || !(indexConstant.Value is int index))
                return null;
            if (!TryResolveJson(arrayMember, out string alias, out string jsonPath, out Type _))
                return null;

            DbType dbType = JsonDbType(node.Type, nameof(node));
            Result res = new Result();
            res.Expression.Append(mSpecifics.JsonExtract(alias, $"{jsonPath}[{index}]", dbType, false));
            res.JsonValueType = dbType;
            return res;
        }

        // Maps a JSON leaf CLR type to the DbType the value is extracted/compared as. bool and DateTime
        // get dedicated DbTypes (the codec handles their per-driver representation); the rest go through
        // the normal type map.
        private DbType JsonDbType(Type leafType, string parameterName)
        {
            Type underlying = Nullable.GetUnderlyingType(leafType) ?? leafType;
            if (underlying == typeof(bool))
                return DbType.Boolean;
            if (underlying == typeof(DateTime))
                return DbType.DateTime;
            if (!mSpecifics.TypeToDb(underlying, out DbType dbType))
                throw new ArgumentException($"The JSON value type {underlying.Name} is not supported", parameterName);
            return dbType;
        }

        private Result ProcessCall(MethodCallExpression callNode)
        {
            // A dynamic property read - e.DynamicProperties.Get<T>("name") - is recognized here,
            // before the argument-visit loop and the "all arguments are constants => evaluate
            // locally" short-circuit below (which would try to run Get against a null bag).
            if (IsDynamicPropertyGet(callNode))
                return ProcessDynamicPropertyGet(callNode);

            // A spatial marker - SqlSpatial.Intersects(e.Shape, wkb), SqlSpatial.Area(e.Shape), ... - is
            // recognized here (before the generic argument-visit loop) because its first argument is a
            // geometry column whose full metadata (column.Geometry.Srid) is needed, not just the alias.
            if (callNode.Method.DeclaringType == typeof(SqlSpatial))
                return ProcessGeoCall(callNode);

            Result res = new Result();

            IReadOnlyCollection<Expression> argumentExpressions = callNode.Arguments;

            Result[] argumentResults = new Result[(argumentExpressions?.Count ?? 0) + (callNode.Object == null ? 0 : 1)];
            bool allParams = true;
            res.HasAggregates = false;
            if (argumentExpressions != null)
            {
                int i = 0;
                if (callNode.Object != null)
                {
                    argumentResults[i] = Visit(callNode.Object);
                    allParams &= argumentResults[i].IsParameterExpression;
                    res.HasAggregates |= argumentResults[i].HasAggregates;
                    i++;
                }

                foreach (Expression arg in argumentExpressions)
                {
                    argumentResults[i] = Visit(arg);
                    allParams &= argumentResults[i].IsParameterExpression;
                    res.HasAggregates |= argumentResults[i].HasAggregates;
                    i++;
                }
            }

            if (callNode.Method.DeclaringType == typeof(SqlFunction))
            {
                if (callNode.Method.Name == nameof(SqlFunction.Count))
                {
                    res.HasAggregates = true;
                    res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Count, null));
                    return res;
                }
                else if (callNode.Method.Name == nameof(SqlFunction.Value))
                {
                    if (!(argumentResults[0].Params[0].Value is Expression))
                    {
                        ThrowReferenceArgument();
                        return null;
                    }

                    if (typeof(ConditionEntityQueryBase.InQueryName).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        ConditionEntityQueryBase.InQueryName queryPath = value as ConditionEntityQueryBase.InQueryName;
                        res.Expression.Append(queryPath.Alias);
                        return res;
                    }
                    else if (typeof(SelectEntitiesQueryBase).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        SelectEntitiesQueryBase query = value as SelectEntitiesQueryBase;
                        query.PrepareQuery();
                        res.Expression.Append('(').Append(query.SelectEntityBuilder.Query).Append(')');
                        res.Params.Add(new ExpressionParameter() { Value = query });
                        return res;
                    }
                    else
                    {
                        ThrowReferenceArgument();
                        return null;
                    }
                }
                else if (callNode.Method.Name == nameof(SqlFunction.In))
                {
                    if (!(argumentResults[1].Params[0].Value is Expression))
                    {
                        ThrowQueryArgument();
                        return null;
                    }

                    if (typeof(SelectEntitiesQueryBase).IsAssignableFrom((argumentResults[1].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[1].Params[0].Value as Expression).Compile().DynamicInvoke();
                        SelectEntitiesQueryBase query = value as SelectEntitiesQueryBase;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(' ')
                            .Append(argumentResults[0].Expression)
                            .Append(" IN (")
                            .Append(query.SelectEntityBuilder.Query)
                            .Append(')');
                        res.Params.Add(new ExpressionParameter() { Value = query });
                        return res;
                    }
                    else if (typeof(AQueryBuilder).IsAssignableFrom((argumentResults[1].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[1].Params[0].Value as Expression).Compile().DynamicInvoke();
                        AQueryBuilder query = value as AQueryBuilder;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(' ')
                            .Append(argumentResults[0].Expression)
                            .Append(" IN (")
                            .Append(query.Query)
                            .Append(')');
                        return res;
                    }
                    else
                    {
                        ThrowQueryArgument();
                        return null;
                    }
                }
                else if (callNode.Method.Name == nameof(SqlFunction.NotIn))
                {
                    if (!(argumentResults[1].Params[0].Value is Expression))
                    {
                        ThrowQueryArgument();
                        return null;
                    }

                    if (typeof(SelectEntitiesQueryBase).IsAssignableFrom((argumentResults[1].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[1].Params[0].Value as Expression).Compile().DynamicInvoke();
                        SelectEntitiesQueryBase query = value as SelectEntitiesQueryBase;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(' ')
                            .Append(argumentResults[0].Expression)
                            .Append(" NOT IN (")
                            .Append(query.SelectEntityBuilder.Query)
                            .Append(')');
                        res.Params.Add(new ExpressionParameter() { Value = query });
                        return res;
                    }
                    else if (typeof(AQueryBuilder).IsAssignableFrom((argumentResults[1].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[1].Params[0].Value as Expression).Compile().DynamicInvoke();
                        AQueryBuilder query = value as AQueryBuilder;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(' ')
                            .Append(argumentResults[0].Expression)
                            .Append(" NOT IN (")
                            .Append(query.Query)
                            .Append(')');
                        return res;
                    }
                    else
                    {
                        ThrowQueryArgument();
                        return null;
                    }
                }
                else if (callNode.Method.Name == nameof(SqlFunction.Exists))
                {
                    if (!(argumentResults[0].Params[0].Value is Expression))
                    {
                        ThrowQueryArgument();
                        return null;
                    }

                    if (typeof(SelectEntitiesQueryBase).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        SelectEntitiesQueryBase query = value as SelectEntitiesQueryBase;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(" EXISTS (")
                            .Append(query.SelectEntityBuilder.Query)
                            .Append(')');
                        res.Params.Add(new ExpressionParameter() { Value = query });
                        return res;
                    }
                    else if (typeof(AQueryBuilder).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        AQueryBuilder query = value as AQueryBuilder;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(" EXISTS (")
                            .Append(query.Query)
                            .Append(')');
                        return res;
                    }
                    else
                    {
                        ThrowQueryArgument();
                        return null;
                    }
                }
                else if (callNode.Method.Name == nameof(SqlFunction.NotExists))
                {
                    if (!(argumentResults[0].Params[0].Value is Expression))
                    {
                        ThrowQueryArgument();
                        return null;
                    }

                    if (typeof(SelectEntitiesQueryBase).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        SelectEntitiesQueryBase query = value as SelectEntitiesQueryBase;
                        query.PrepareQuery();
                        res
                            .Expression
                            .Append(" NOT EXISTS (")
                            .Append(query.SelectEntityBuilder.Query)
                            .Append(')');
                        res.Params.Add(new ExpressionParameter() { Value = query });
                        return res;
                    }
                    else if (typeof(AQueryBuilder).IsAssignableFrom((argumentResults[0].Params[0].Value as Expression).Type))
                    {
                        object value = Expression.Lambda(argumentResults[0].Params[0].Value as Expression).Compile().DynamicInvoke();
                        AQueryBuilder query = value as AQueryBuilder;
                        query.PrepareQuery();
                        res.Expression.Append(" NOT EXISTS (").Append(query.Query).Append(')');
                        return res;
                    }
                    else
                    {
                        ThrowQueryArgument();
                        return null;
                    }
                }
            }

            bool isFunction = (callNode.Method.DeclaringType == typeof(SqlFunction));

            if (allParams && !isFunction)
                return new Result(mSpecifics, NextLeqParam, callNode);

            string[] stringResults = new string[argumentResults.Length + (callNode.Object == null ? 0 : 1)];

            for (int i = 0; i < argumentResults.Length; i++)
            {
                stringResults[i] = argumentResults[i].Expression.ToString();
                res.Params.AddRange(argumentResults[i].Params);
            }

            if (isFunction && callNode.Method.Name == nameof(SqlFunction.Sum))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Sum, stringResults));
                res.HasAggregates = true;
                res.DynamicPropertyType = argumentResults[0].DynamicPropertyType;
                res.JsonValueType = argumentResults[0].JsonValueType;
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Min))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Min, stringResults));
                res.HasAggregates = true;
                res.DynamicPropertyType = argumentResults[0].DynamicPropertyType;
                res.JsonValueType = argumentResults[0].JsonValueType;
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Max))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Max, stringResults));
                res.HasAggregates = true;
                res.DynamicPropertyType = argumentResults[0].DynamicPropertyType;
                res.JsonValueType = argumentResults[0].JsonValueType;
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Avg))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Avg, stringResults));
                res.HasAggregates = true;
                res.DynamicPropertyType = argumentResults[0].DynamicPropertyType;
                res.JsonValueType = argumentResults[0].JsonValueType;
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Like))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Like, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Lower))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Lower, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Upper))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Upper, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Trim))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Trim, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Concat))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Concat, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.TrimLeft))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.TrimLeft, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.TrimRight))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.TrimRight, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.ToString))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToString, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.ToDate))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToDate, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.ToDouble))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToDouble, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.ToInteger))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToInteger, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.ToTimestamp))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToTimestamp, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Abs))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Abs, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Round))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Round, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Left))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Left, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Year))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Year, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Month))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Month, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Day))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Day, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Hour))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Hour, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Minute))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Minute, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Second))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Second, stringResults));
            }
            else if (isFunction && callNode.Method.Name == nameof(SqlFunction.Length))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Length, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(Math) && callNode.Method.Name == nameof(Math.Abs))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Abs, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(Math) && callNode.Method.Name == nameof(Math.Round))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Round, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.StartsWith))
            {
                stringResults[1] = mSpecifics.GetSqlFunction(SqlFunctionId.Concat, new string[] { stringResults[1], "'%'" });
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Like, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.ToUpper))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Upper, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.ToLower))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Lower, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.Trim))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.Trim, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.TrimStart))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.TrimLeft, stringResults));
            }
            else if (callNode.Method.DeclaringType == typeof(string) && callNode.Method.Name == nameof(string.TrimEnd))
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.TrimRight, stringResults));
            }
            else if ((callNode.Method.DeclaringType == typeof(int) ||
                      callNode.Method.DeclaringType == typeof(object) ||
                      callNode.Method.DeclaringType == typeof(short) ||
                      callNode.Method.DeclaringType == typeof(double) ||
                      callNode.Method.DeclaringType == typeof(decimal) ||
                      callNode.Method.DeclaringType == typeof(bool) ||
                      callNode.Method.DeclaringType == typeof(DateTime)) &&
                      callNode.Method.Name == nameof(int.ToString) && (callNode.Arguments?.Count ?? 0) == 0)
            {
                res.Expression.Append(mSpecifics.GetSqlFunction(SqlFunctionId.ToString, stringResults));
            }
            else
                throw new ArgumentException($"Function {callNode.Method.DeclaringType.Name}.{callNode.Method.Name} is not supported", nameof(callNode));

            return res;
        }
    }
}