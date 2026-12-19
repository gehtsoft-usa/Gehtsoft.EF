using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq
{
    /// <summary>
    /// Translates a LINQ expression into a node of the query model (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md step 2):
    /// it decides what the expression means in SQL and never writes text; the generator renders the node.
    /// </summary>
    /// <remarks>
    /// A part of the expression that does not depend on the rows (a constant, a captured or static value, an operation
    /// or a call on such values) is evaluated when it is compiled and becomes one <see cref="SqlValue"/>; a value
    /// compared with a bool / date dynamic property or with a JSON value is encoded to the form of the other side then.
    /// </remarks>
    internal sealed class ExpressionCompiler
    {
        /// <summary>
        /// The translation of a part of the expression: a node, or an expression that does not depend on the rows and
        /// is not evaluated yet (its node is a value, made when the part is used, so the use can choose its encoding).
        /// </summary>
        internal sealed class Result
        {
            private Result(SqlExpr node, Expression local)
            {
                Node = node;
                Local = local;
            }

            public static Result Of(SqlExpr node) => new Result(node, null);

            public static Result LocalValue(Expression expression) => new Result(null, expression);

            /// <summary>The node; null for a local value not made into a node yet.</summary>
            public SqlExpr Node { get; }

            /// <summary>The expression of a local value; null for a node.</summary>
            public Expression Local { get; }

            public bool IsLocal => Local != null;

            /// <summary>The value type of a dynamic property read, which a compared value is encoded for and a projection decoded from.</summary>
            public DynamicPropertyValueType? DynamicPropertyType { get; set; }

            /// <summary>The type of a JSON value extraction, which a compared value is encoded for and a projection decoded from.</summary>
            public DbType? JsonValueType { get; set; }
        }

        private readonly ConditionEntityQueryBase mQuery;

        public ExpressionCompiler(ConditionEntityQueryBase query)
        {
            mQuery = query;
            // the statements of the query hold LINQ expressions: the generator normalises their booleans (decision 3)
            query.EntityQueryBuilder.QueryBuilder.NormalizesBooleans = true;
        }

        [ExcludeFromCodeCoverage]
        private static Exception ExpressionTypeNotSupported(Type type, string parameterName) => new ArgumentException($"Unsupported LINQ expression class {type.Name}", parameterName);

        private static Exception OperationNotSupported(ExpressionType type, string parameterName) => new ArgumentException($"Unsupported LINQ expression type {type}", parameterName);

#pragma warning disable S3928 // Parameter names used into ArgumentException constructors should match an existing one
        private static Exception QueryArgumentExpected() => new ArgumentException("The operation requires a sub query as an argument", "subquery");

        private static Exception ReferenceArgumentExpected() => new ArgumentException("The operation requires a reference as an argument", "reference");
#pragma warning restore S3928

        // ---- the entry points -------------------------------------------------------------------------------

        /// <summary>The node of an expression used as a value.</summary>
        public SqlExpr Value(Expression expression) => NodeOf(Visit(expression));

        /// <summary>The node of an expression used as a value, with the type a projection of it decodes from.</summary>
        public Result Projection(Expression expression)
        {
            Result result = Visit(expression);
            return Result.Of(NodeOf(result)).With(result);
        }

        /// <summary>The node of an expression used as a condition.</summary>
        public SqlExpr Condition(Expression expression) => VisitCondition(expression);

        /// <summary>The node of a lambda's body used as a value.</summary>
        public SqlExpr Value<T, TR>(Expression<Func<T, TR>> expression) => Value(expression.Body);

        /// <summary>The node of a lambda's body used as a value.</summary>
        public SqlExpr Value<T, T1, TR>(Expression<Func<T, T1, TR>> expression) => Value(expression.Body);

        // ---- values -----------------------------------------------------------------------------------------

        /// <summary>The value of an expression that does not depend on the rows, now.</summary>
        internal static object Evaluate(Expression expression)
        {
            switch (expression)
            {
                case ConstantExpression constant:
                    return constant.Value;
                case MemberExpression member when member.Expression == null || member.Expression is ConstantExpression:
                {
                    object target = member.Expression == null ? null : ((ConstantExpression)member.Expression).Value;
                    if (member.Member is System.Reflection.FieldInfo field)
                        return field.GetValue(target);
                    if (member.Member is PropertyInfo property && property.GetIndexParameters().Length == 0)
                        return property.GetValue(target);
                    break;
                }
            }
            return Expression.Lambda(expression).Compile().DynamicInvoke();
        }

        // The value of a condition that does not depend on the rows, decided before the query is sent.
        private static bool Decide(Expression condition) => Evaluate(condition) is bool b && b;

        private DbType ValueType(Type type)
        {
            if (!mQuery.TryValueDbType(type, out DbType dbType))
                return DbType.Object;
            return dbType;
        }

        // The node of a result: a local value is evaluated now, encoded for the other side of a comparison.
        private SqlExpr NodeOf(Result result, DynamicPropertyValueType? encodeAs = null, DbType? jsonEncoding = null)
        {
            if (!result.IsLocal)
                return result.Node;
            object value = Evaluate(result.Local);
            if (value is SqlExpr)
                throw new ArgumentException("A query expression cannot be a value of a LINQ expression", nameof(result));
            if (value != null && (encodeAs == DynamicPropertyValueType.Boolean || encodeAs == DynamicPropertyValueType.DateTime))
            {
                object encoded = DynamicPropertiesValueMapper.Encode(value).Value;
                return new SqlValue(encoded, ValueType(encoded.GetType()));
            }
            if (value != null && jsonEncoding != null && !IsJsonEncoded(jsonEncoding.Value))
                jsonEncoding = null;
            return new SqlValue(value, ValueType(result.Local.Type), jsonEncoding);
        }

        // only a bool and a date have a JSON form of their own (SqlDbLanguageSpecifics.JsonEncodeValue)
        private static bool IsJsonEncoded(DbType type) =>
            type == DbType.Boolean || type == DbType.DateTime || type == DbType.DateTime2 || type == DbType.Date;

        // Whether the result is a value that is null now: a null constant, or a captured or static value that is null.
        private static bool IsNullValue(Result result)
        {
            if (!result.IsLocal)
                return false;
            Type type = result.Local.Type;
            if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                return false;
            return Evaluate(result.Local) == null;
        }

        // ---- the expression ---------------------------------------------------------------------------------

        public Result Visit(Expression node)
        {
            switch (node)
            {
                case ConstantExpression _:
                    return Result.LocalValue(node);
                case UnaryExpression unary:
                    return VisitUnary(unary);
                case MemberExpression member:
                    return VisitMember(member);
                case BinaryExpression binary:
                    return VisitBinary(binary);
                case MethodCallExpression call:
                    return ProcessCall(call);
                case ConditionalExpression conditional:
                    return ProcessConditional(conditional);
                case ParameterExpression parameter:
                {
                    // the entity itself: its primary key
                    Type parameterType = parameter.Type;
                    EntityQueryWithWhereBuilder.EntityQueryItem item = mQuery.GetItem(parameterType, AllEntities.Inst[parameterType].PrimaryKey.ID, 0);
                    if (item == null)
                        throw ExpressionTypeNotSupported(node.Type, nameof(node));
                    return Result.Of(ConditionEntityQueryBase.ColumnOf(item));
                }
                default:
                    throw ExpressionTypeNotSupported(node.Type, nameof(node));
            }
        }

        private Result VisitUnary(UnaryExpression unary)
        {
            if (unary.NodeType == ExpressionType.Quote)
                return Visit(((LambdaExpression)unary.Operand).Body);

            if (unary.NodeType == ExpressionType.Not)
            {
                RejectBitwise(unary.NodeType, unary.Operand.Type);
                return Result.Of(new SqlNot(VisitCondition(unary.Operand)));
            }

            Result operand = Visit(unary.Operand);
            if (operand.IsLocal)
                return Result.LocalValue(unary);

            switch (unary.NodeType)
            {
                case ExpressionType.Convert:
                case ExpressionType.ConvertChecked:
                    return Convert(unary, operand);
                case ExpressionType.Negate:
                case ExpressionType.NegateChecked:
                    return Result.Of(new SqlUnary(SqlUnaryOp.Negate, operand.Node));
                case ExpressionType.UnaryPlus:
                    return Result.Of(new SqlUnary(SqlUnaryOp.Plus, operand.Node));
                default:
                    throw OperationNotSupported(unary.NodeType, nameof(unary));
            }
        }

        // A conversion between the same types (an enumeration is its number) is no conversion; one to a number, a date
        // or a string is the function of the dialect; any other is the value as it is.
        private static Result Convert(UnaryExpression unary, Result operand)
        {
            Type source = Nullable.GetUnderlyingType(unary.Operand.Type) ?? unary.Operand.Type;
            Type target = Nullable.GetUnderlyingType(unary.Type) ?? unary.Type;
            if (source.IsEnum)
                source = Enum.GetUnderlyingType(source);
            if (target.IsEnum)
                target = Enum.GetUnderlyingType(target);
            if (source == target)
                return operand;

            SqlFunctionId function;
            if (unary.Type == typeof(int) || unary.Type == typeof(short) || unary.Type == typeof(long))
                function = SqlFunctionId.ToInteger;
            else if (unary.Type == typeof(double) || unary.Type == typeof(float))
                function = SqlFunctionId.ToDouble;
            else if (unary.Type == typeof(DateTime))
                function = SqlFunctionId.ToDate;
            else if (unary.Type == typeof(string))
                function = SqlFunctionId.ToString;
            else
                return operand;
            return Result.Of(new SqlCall(function, operand.Node));
        }

        // &, | and ~ on integers are bitwise; SQL AND, OR and NOT are logical, so only bool operands are translated.
        private static void RejectBitwise(ExpressionType operation, Type operandType)
        {
            if ((operation == ExpressionType.And || operation == ExpressionType.Or || operation == ExpressionType.Not) &&
                (Nullable.GetUnderlyingType(operandType) ?? operandType) != typeof(bool))
                throw new NotSupportedException($"The bitwise operation {operation} on {operandType.Name} is not supported");
        }

        private Result VisitMember(MemberExpression member)
        {
            // a static member (e.g. DateTime.Now) is a value evaluated now, like a captured variable
            if (member.Expression == null)
                return Result.LocalValue(member);

            if (member.Expression.Type == typeof(DateTime))
            {
                SqlFunctionId function;
                switch (member.Member.Name)
                {
                    case nameof(DateTime.Year): function = SqlFunctionId.Year; break;
                    case nameof(DateTime.Month): function = SqlFunctionId.Month; break;
                    case nameof(DateTime.Day): function = SqlFunctionId.Day; break;
                    case nameof(DateTime.Hour): function = SqlFunctionId.Hour; break;
                    case nameof(DateTime.Minute): function = SqlFunctionId.Minute; break;
                    case nameof(DateTime.Second): function = SqlFunctionId.Second; break;
                    default:
                        throw new ArgumentException($"The property {member.Member.Name} of DateTime type is not supported", nameof(member));
                }
                return Result.Of(new SqlCall(function, Value(member.Expression)));
            }

            if (member.Expression.Type == typeof(string))
            {
                if (member.Member.Name == nameof(string.Length))
                    return Result.Of(new SqlCall(SqlFunctionId.Length, Value(member.Expression)));
                throw new ArgumentException($"The property {member.Member.Name} of string type is not supported", nameof(member));
            }

            // a member chain into a JSON property (e.Profile.Address.State) is a JSON value, not a mapped column
            if (TryResolveJson(member, out SqlExpr jsonColumn, out string jsonPath, out Type jsonLeaf))
            {
                DbType jsonType = JsonDbType(jsonLeaf, nameof(member));
                return Result.Of(new SqlJsonValue(jsonColumn, jsonPath, jsonType)).WithJson(jsonType);
            }

            EntityQueryWithWhereBuilder.EntityQueryItem item = QueryPath(member);
            if (item != null)
                return Result.Of(ConditionEntityQueryBase.ColumnOf(item));
            return Result.LocalValue(member);
        }

        private Result VisitBinary(BinaryExpression binary)
        {
            // an element of an array in a JSON property (e.Profile.Scores[0]) is a JSON value with an [index] step
            if (binary.NodeType == ExpressionType.ArrayIndex)
            {
                Result element = TryResolveJsonArray(binary);
                if (element != null)
                    return element;
            }

            bool logical = binary.NodeType == ExpressionType.AndAlso || binary.NodeType == ExpressionType.OrElse ||
                           binary.NodeType == ExpressionType.And || binary.NodeType == ExpressionType.Or;
            if (logical)
            {
                RejectBitwise(binary.NodeType, binary.Left.Type);
                // each side is a condition: a local side is decided now
                SqlExpr left = VisitCondition(binary.Left), right = VisitCondition(binary.Right);
                SqlLogicalOp op = binary.NodeType == ExpressionType.AndAlso || binary.NodeType == ExpressionType.And ? SqlLogicalOp.And : SqlLogicalOp.Or;
                return Result.Of(new SqlLogical(op, left, right));
            }

            Result l = Visit(binary.Left), r = Visit(binary.Right);
            if (l.IsLocal && r.IsLocal)
                return Result.LocalValue(binary);
            return ProcessBinary(binary, l, r);
        }

        private Result ProcessBinary(BinaryExpression node, Result left, Result right)
        {
            RejectBitwise(node.NodeType, node.Left.Type);

            // a comparison with null (a constant or a captured value that is null now) is IS [NOT] NULL
            if (node.NodeType == ExpressionType.Equal || node.NodeType == ExpressionType.NotEqual)
            {
                Result other = null;
                if (IsNullValue(right))
                    other = left;
                else if (IsNullValue(left))
                    other = right;
                if (other != null)
                    return Result.Of(new SqlIsNull(NodeOf(other), node.NodeType == ExpressionType.NotEqual));
            }

            // a value compared with a bool / date dynamic property or a JSON value is encoded to the form of that side
            DynamicPropertyValueType? dynamicType = left.DynamicPropertyType ?? right.DynamicPropertyType;
            DbType? jsonType = left.JsonValueType ?? right.JsonValueType;
            SqlExpr l = NodeOf(left, dynamicType, jsonType), r = NodeOf(right, dynamicType, jsonType);

            // the dialect's concatenation, as SqlFunction.Concat
            if (node.NodeType == ExpressionType.Add && node.Left.Type == typeof(string) && node.Right.Type == typeof(string))
                return Result.Of(new SqlCall(SqlFunctionId.Concat, l, r));

            SqlBinaryOp op;
            switch (node.NodeType)
            {
                case ExpressionType.Add: op = SqlBinaryOp.Add; break;
                case ExpressionType.Subtract: op = SqlBinaryOp.Subtract; break;
                case ExpressionType.Multiply: op = SqlBinaryOp.Multiply; break;
                case ExpressionType.Divide: op = SqlBinaryOp.Divide; break;
                case ExpressionType.Equal: op = SqlBinaryOp.Eq; break;
                case ExpressionType.NotEqual: op = SqlBinaryOp.Neq; break;
                case ExpressionType.GreaterThan: op = SqlBinaryOp.Gt; break;
                case ExpressionType.GreaterThanOrEqual: op = SqlBinaryOp.Ge; break;
                case ExpressionType.LessThan: op = SqlBinaryOp.Ls; break;
                case ExpressionType.LessThanOrEqual: op = SqlBinaryOp.Le; break;
                default:
                    throw OperationNotSupported(node.NodeType, nameof(node));
            }
            return Result.Of(new SqlBinary(op, l, r));
        }

        // ---- conditions -------------------------------------------------------------------------------------

        /// <summary>
        /// Translates an expression used as a condition: a where or join condition, an operand of a logical operation,
        /// the condition of a conditional expression.
        /// </summary>
        internal SqlExpr VisitCondition(Expression node)
        {
            // a where condition comes as a quoted lambda
            if (node.NodeType == ExpressionType.Quote)
                node = ((UnaryExpression)node).Operand;
            if (node is LambdaExpression lambda)
                node = lambda.Body;

            // A bool condition ? a : b as a condition: (condition AND a) OR (NOT condition AND b). A CASE would return
            // a and b as values, and a condition is not a value in SQL Server and Oracle. The condition is translated
            // for each place it takes.
            if (node is ConditionalExpression conditional && IsBool(node.Type))
            {
                Result testValue = Visit(conditional.Test);
                if (testValue.IsLocal)
                    return VisitCondition(Decide(conditional.Test) ? conditional.IfTrue : conditional.IfFalse);
                SqlExpr test = AsCondition(conditional.Test, testValue);
                SqlExpr notTest = new SqlNot(VisitCondition(conditional.Test));
                SqlExpr whenTrue = VisitCondition(conditional.IfTrue), whenFalse = VisitCondition(conditional.IfFalse);
                return new SqlLogical(SqlLogicalOp.Or, new SqlLogical(SqlLogicalOp.And, test, whenTrue), new SqlLogical(SqlLogicalOp.And, notTest, whenFalse));
            }

            return AsCondition(node, Visit(node));
        }

        private static bool IsBool(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(bool);

        // A bool value is not a condition in SQL Server and Oracle: a bool value of the rows becomes value = true, and a
        // local value is decided now. Comparisons, logical operations and predicates are conditions already.
        private SqlExpr AsCondition(Expression node, Result value)
        {
            if (!IsBool(node.Type))
                return NodeOf(value);
            if (value.IsLocal)
                return Decide(node) ? SqlLiteral.True : SqlLiteral.False;
            if (value.Node.IsCondition)
                return value.Node;
            SqlExpr truth = NodeOf(Result.LocalValue(Expression.Constant(true)), value.DynamicPropertyType, value.JsonValueType);
            return new SqlBinary(SqlBinaryOp.Eq, value.Node, truth);
        }

        // condition ? a : b is CASE WHEN condition THEN a ELSE b END. A condition that does not depend on the rows is
        // decided now, and only the chosen branch is translated.
        private Result ProcessConditional(ConditionalExpression node)
        {
            SqlExpr test;
            if (node.Test is ConditionalExpression)
                test = VisitCondition(node.Test);
            else
            {
                Result testResult = Visit(node.Test);
                if (testResult.IsLocal)
                    return Visit(Decide(node.Test) ? node.IfTrue : node.IfFalse);
                test = AsCondition(node.Test, testResult);
            }
            SqlExpr whenTrue = Value(node.IfTrue), whenFalse = Value(node.IfFalse);
            return Result.Of(new SqlCase(new[] { (test, whenTrue) }, whenFalse));
        }

        // ---- columns ----------------------------------------------------------------------------------------

        private EntityQueryWithWhereBuilder.EntityQueryItem QueryPath(MemberExpression node)
        {
            if (node.Expression == null || node.NodeType != ExpressionType.MemberAccess || node.Member.MemberType != MemberTypes.Property)
                return null;

            switch (node.Expression.NodeType)
            {
                case ExpressionType.Parameter:
                    return mQuery.GetItem(node.Expression.Type, node.Member.Name);

                case ExpressionType.MemberAccess:
                {
                    EntityQueryWithWhereBuilder.EntityQueryItem left = QueryPath((MemberExpression)node.Expression);
                    if (node.Member.Name == "Value" &&
                        node.Expression.Type.IsGenericType && node.Expression.Type.GetGenericTypeDefinition() == typeof(Nullable<>))
                        return left;
                    if (left == null)
                        return null;
                    EntityQueryWithWhereBuilder.EntityQueryItem item = mQuery.GetItem($"{left.Path}.{node.Member.Name}");
                    if (item == null)
                        throw new ArgumentException("The property does not exists. Check whether the related type is added to the query", nameof(node));
                    return item;
                }

                case ExpressionType.ArrayIndex:
                {
                    var array = (BinaryExpression)node.Expression;
                    if (array.Left.NodeType != ExpressionType.Parameter)
                        return null;
                    int occurrence = (int)Evaluate(array.Right);
                    return mQuery.GetItem(array.Left.Type.GetElementType(), node.Member.Name, occurrence);
                }

                case ExpressionType.Call:
                {
                    var call = (MethodCallExpression)node.Expression;
                    if (call.Object is ParameterExpression array && array.Type.IsArray &&
                        call.Method.Name == "Get" && call.Arguments.Count == 1 && call.Arguments[0].Type == typeof(int))
                        return mQuery.GetItem(array.Type.GetElementType(), node.Member.Name, (int)Evaluate(call.Arguments[0]));
                    return null;
                }

                default:
                    if (node.Expression.Type == typeof(ConditionEntityQueryBase.InQueryName))
                        return ((ConditionEntityQueryBase.InQueryName)Evaluate(node)).Item;
                    return null;
            }
        }

        // ---- JSON -------------------------------------------------------------------------------------------

        // Resolves a member chain that descends into a JSON property (e.Profile.Address.State): the innermost member is
        // a column with JSON metadata (occurrence 0), and at least one member above it makes the path.
        private bool TryResolveJson(MemberExpression node, out SqlExpr column, out string jsonPath, out Type leafType)
        {
            column = null;
            jsonPath = null;
            leafType = null;

            var members = new List<MemberExpression>();
            Expression current = node;
            while (current is MemberExpression m)
            {
                members.Add(m);
                current = m.Expression;
            }
            if (current == null || current.NodeType != ExpressionType.Parameter || members.Count < 2)
                return false;

            MemberExpression inner = members[members.Count - 1];
            EntityQueryWithWhereBuilder.EntityQueryItem item = mQuery.GetItem(current.Type, inner.Member.Name, 0);
            if (item?.Column?.Json == null)
                return false;

            column = ConditionEntityQueryBase.ColumnOf(item);
            // the path from the outermost member below the column to the leaf: $.a.b
            jsonPath = "$." + string.Join(".", members.Take(members.Count - 1).Reverse().Select(m => m.Member.Name));
            leafType = members[0].Type;
            return true;
        }

        // e.JsonProperty.Array[index]: a JSON value with an [index] step
        private Result TryResolveJsonArray(BinaryExpression node)
        {
            if (!(node.Left is MemberExpression arrayMember) || !(node.Right is ConstantExpression indexConstant) || !(indexConstant.Value is int index))
                return null;
            if (!TryResolveJson(arrayMember, out SqlExpr column, out string jsonPath, out Type _))
                return null;

            DbType type = JsonDbType(node.Type, nameof(node));
            return Result.Of(new SqlJsonValue(column, jsonPath + "[" + index.ToString(CultureInfo.InvariantCulture) + "]", type)).WithJson(type);
        }

        // The type a JSON value is extracted and compared as: bool and DateTime have their own (the dialect handles
        // their form), the rest the type map.
        private DbType JsonDbType(Type leafType, string parameterName)
        {
            Type underlying = Nullable.GetUnderlyingType(leafType) ?? leafType;
            if (underlying == typeof(bool))
                return DbType.Boolean;
            if (underlying == typeof(DateTime))
                return DbType.DateTime;
            if (!mQuery.TryValueDbType(underlying, out DbType dbType))
                throw new ArgumentException($"The JSON value type {underlying.Name} is not supported", parameterName);
            return dbType;
        }

        // ---- geometry ---------------------------------------------------------------------------------------

        // SqlSpatial.* is a geometry predicate (a condition) or a geometry scalar of a geometry column; the other
        // geometry is a WKB value made a geometry of the column's SRID.
        private Result ProcessGeoCall(MethodCallExpression call)
        {
            if ((call.Arguments?.Count ?? 0) < 1 || !(call.Arguments[0] is MemberExpression columnMember))
                throw new ArgumentException("A spatial function requires a geometry property as its first argument", nameof(call));

            EntityQueryWithWhereBuilder.EntityQueryItem item = QueryPath(columnMember);
            if (item?.Column?.Geometry == null)
                throw new ArgumentException("A spatial function requires a geometry property as its first argument", nameof(call));

            SqlExpr column = ConditionEntityQueryBase.ColumnOf(item);
            int srid = item.Column.Geometry.Srid;
            string name = call.Method.Name;

            if (TryGeoPredicate(name, out SqlGeoPredicateId predicate))
            {
                SqlExpr wkb = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: Value(call.Arguments[1]), srid: srid);
                double distance = predicate == SqlGeoPredicateId.DWithin
                    ? System.Convert.ToDouble(Evaluate(call.Arguments[2]), CultureInfo.InvariantCulture)
                    : 0;
                return Result.Of(new SqlGeoPredicate(predicate, column, wkb, distance));
            }

            if (TryGeoScalar(name, out SqlGeoFunctionId scalar))
            {
                SqlExpr wkb = scalar == SqlGeoFunctionId.Distance
                    ? new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: Value(call.Arguments[1]), srid: srid)
                    : null;
                return Result.Of(new SqlGeoFunction(scalar, a: column, b: wkb, resultType: DbType.Double));
            }

            throw new ArgumentException($"Spatial function {name} is not supported", nameof(call));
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

        // ---- dynamic properties -----------------------------------------------------------------------------

        // A dynamic property read is <entity>.DynamicProperties.Get<T>("name"): the generic Get<T> on the bag.
        private static bool IsDynamicPropertyGet(MethodCallExpression call)
            => call.Method.DeclaringType == typeof(DynamicPropertyBag) &&
               call.Method.Name == nameof(DynamicPropertyBag.Get) &&
               call.Method.IsGenericMethod;

        // e.DynamicProperties.Get<T>("name") is a reference to the property, of T's value type; the lowering makes it a
        // join or a subquery when the statement is compiled, as for the fluent API.
        private Result ProcessDynamicPropertyGet(MethodCallExpression call)
        {
            if (!(call.Object is MemberExpression bag) ||
                bag.Member.Name != nameof(IDynamicPropertiesOwner.DynamicProperties) ||
                !(bag.Expression is ParameterExpression owner))
                throw new ArgumentException("A dynamic property must be read as '<entity>.DynamicProperties.Get<T>(name)'", nameof(call));

            Type declared = call.Method.GetGenericArguments()[0];
            DynamicPropertyValueType valueType = MapDynamicPropertyType(Nullable.GetUnderlyingType(declared) ?? declared);
            if (!(Evaluate(call.Arguments[0]) is string name))
                throw new ArgumentException("The dynamic property name must not be null", nameof(call));

            SqlDynamicPropertyRef reference = DynamicPropertyReferences.Of(mQuery.Where, owner.Type, name, 0, valueType);
            return Result.Of(reference).WithDynamicProperty(valueType);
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

        // ---- calls ------------------------------------------------------------------------------------------

        private Result ProcessCall(MethodCallExpression call)
        {
            // recognised before the arguments are visited: a dynamic property (the bag is null when evaluated) and a
            // spatial marker (its first argument is the geometry column, with its SRID)
            if (IsDynamicPropertyGet(call))
                return ProcessDynamicPropertyGet(call);
            if (call.Method.DeclaringType == typeof(SqlSpatial))
                return ProcessGeoCall(call);
            if (call.Method.DeclaringType == typeof(SqlFunction))
                return ProcessSqlFunction(call);

            var arguments = new List<Result>();
            if (call.Object != null)
                arguments.Add(Visit(call.Object));
            foreach (Expression argument in call.Arguments)
                arguments.Add(Visit(argument));
            if (arguments.TrueForAll(a => a.IsLocal))
                return Result.LocalValue(call);

            Type declaring = call.Method.DeclaringType;
            string method = call.Method.Name;
            if (declaring == typeof(Math) && method == nameof(Math.Abs))
                return Call(SqlFunctionId.Abs, arguments);
            if (declaring == typeof(Math) && method == nameof(Math.Round))
                return Call(SqlFunctionId.Round, arguments);
            if (declaring == typeof(string))
            {
                switch (method)
                {
                    case nameof(string.StartsWith):
                        // text LIKE prefix || '%'
                        return Result.Of(new SqlCall(SqlFunctionId.Like, NodeOf(arguments[0]),
                            new SqlCall(SqlFunctionId.Concat, NodeOf(arguments[1]), SqlLiteral.LibraryString("%"))));
                    case nameof(string.ToUpper): return Call(SqlFunctionId.Upper, arguments);
                    case nameof(string.ToLower): return Call(SqlFunctionId.Lower, arguments);
                    case nameof(string.Trim): return Call(SqlFunctionId.Trim, arguments);
                    case nameof(string.TrimStart): return Call(SqlFunctionId.TrimLeft, arguments);
                    case nameof(string.TrimEnd): return Call(SqlFunctionId.TrimRight, arguments);
                }
            }
            if ((declaring == typeof(int) || declaring == typeof(object) || declaring == typeof(short) || declaring == typeof(double) ||
                 declaring == typeof(decimal) || declaring == typeof(bool) || declaring == typeof(DateTime)) &&
                method == nameof(int.ToString) && call.Arguments.Count == 0)
                return Call(SqlFunctionId.ToString, arguments);
            throw new ArgumentException($"Function {declaring.Name}.{method} is not supported", nameof(call));
        }

        private Result Call(SqlFunctionId function, List<Result> arguments)
        {
            var nodes = new SqlExpr[arguments.Count];
            for (int i = 0; i < nodes.Length; i++)
                nodes[i] = NodeOf(arguments[i]);
            return Result.Of(new SqlCall(function, nodes));
        }

        private Result ProcessSqlFunction(MethodCallExpression call)
        {
            switch (call.Method.Name)
            {
                case nameof(SqlFunction.Count):
                    return Result.Of(new SqlCall(SqlFunctionId.Count));
                case nameof(SqlFunction.Value):
                    return Result.Of(QueryValue(call.Arguments[0]));
                case nameof(SqlFunction.In):
                case nameof(SqlFunction.NotIn):
                    return Result.Of(In(Value(call.Arguments[0]), call.Arguments[1], call.Method.Name == nameof(SqlFunction.NotIn)));
                case nameof(SqlFunction.Exists):
                case nameof(SqlFunction.NotExists):
                    return Result.Of(Exists(call.Arguments[0], call.Method.Name == nameof(SqlFunction.NotExists)));
            }

            var arguments = new List<Result>();
            foreach (Expression argument in call.Arguments)
                arguments.Add(Visit(argument));

            switch (call.Method.Name)
            {
                // an aggregate reads as its argument: a dynamic property or a JSON value is decoded as it
                case nameof(SqlFunction.Sum): return Call(SqlFunctionId.Sum, arguments).With(arguments[0]);
                case nameof(SqlFunction.Min): return Call(SqlFunctionId.Min, arguments).With(arguments[0]);
                case nameof(SqlFunction.Max): return Call(SqlFunctionId.Max, arguments).With(arguments[0]);
                case nameof(SqlFunction.Avg): return Call(SqlFunctionId.Avg, arguments).With(arguments[0]);
                case nameof(SqlFunction.Like): return Call(SqlFunctionId.Like, arguments);
                case nameof(SqlFunction.Lower): return Call(SqlFunctionId.Lower, arguments);
                case nameof(SqlFunction.Upper): return Call(SqlFunctionId.Upper, arguments);
                case nameof(SqlFunction.Trim): return Call(SqlFunctionId.Trim, arguments);
                case nameof(SqlFunction.Concat): return Call(SqlFunctionId.Concat, arguments);
                case nameof(SqlFunction.TrimLeft): return Call(SqlFunctionId.TrimLeft, arguments);
                case nameof(SqlFunction.TrimRight): return Call(SqlFunctionId.TrimRight, arguments);
                case nameof(SqlFunction.ToString): return Call(SqlFunctionId.ToString, arguments);
                case nameof(SqlFunction.ToDate): return Call(SqlFunctionId.ToDate, arguments);
                case nameof(SqlFunction.ToDouble): return Call(SqlFunctionId.ToDouble, arguments);
                case nameof(SqlFunction.ToInteger): return Call(SqlFunctionId.ToInteger, arguments);
                case nameof(SqlFunction.ToTimestamp): return Call(SqlFunctionId.ToTimestamp, arguments);
                case nameof(SqlFunction.Abs): return Call(SqlFunctionId.Abs, arguments);
                case nameof(SqlFunction.Round): return Call(SqlFunctionId.Round, arguments);
                case nameof(SqlFunction.Left): return Call(SqlFunctionId.Left, arguments);
                case nameof(SqlFunction.Year): return Call(SqlFunctionId.Year, arguments);
                case nameof(SqlFunction.Month): return Call(SqlFunctionId.Month, arguments);
                case nameof(SqlFunction.Day): return Call(SqlFunctionId.Day, arguments);
                case nameof(SqlFunction.Hour): return Call(SqlFunctionId.Hour, arguments);
                case nameof(SqlFunction.Minute): return Call(SqlFunctionId.Minute, arguments);
                case nameof(SqlFunction.Second): return Call(SqlFunctionId.Second, arguments);
                case nameof(SqlFunction.Length): return Call(SqlFunctionId.Length, arguments);
                default:
                    throw new ArgumentException($"Function {nameof(SqlFunction)}.{call.Method.Name} is not supported", nameof(call));
            }
        }

        // The query (or the reference) an argument of SqlFunction holds: an object of the caller, taken now.
        private object QueryArgument(Expression argument) => Visit(argument).IsLocal ? Evaluate(argument) : null;

        // SqlFunction.Value(x): a column of this or an enclosing query by its reference, or the value of a subquery
        private SqlExpr QueryValue(Expression argument)
        {
            switch (QueryArgument(argument))
            {
                case ConditionEntityQueryBase.InQueryName reference:
                    return ConditionEntityQueryBase.ColumnOf(reference.Item);
                case SelectEntitiesQueryBase query:
                    return new SqlSubquery(mQuery.Embed(query, out _));
                default:
                    throw ReferenceArgumentExpected();
            }
        }

        // a subquery of an argument: an entity query or a query builder, embedded
        private SqlExpr Subquery(Expression argument)
        {
            switch (QueryArgument(argument))
            {
                case SelectEntitiesQueryBase query:
                    return new SqlSubquery(mQuery.Embed(query, out _));
                case AQueryBuilder builder:
                    return mQuery.SubqueryOf(builder);
                default:
                    throw QueryArgumentExpected();
            }
        }

        private SqlExpr In(SqlExpr operand, Expression argument, bool negated)
        {
            SqlExpr subquery = Subquery(argument);
            if (subquery is SqlSubquery statement)
                return new SqlIn(operand, statement, negated);
            return new SqlIn(operand, (SqlTransitionalText)subquery, negated);
        }

        private SqlExpr Exists(Expression argument, bool negated)
        {
            SqlExpr subquery = Subquery(argument);
            if (subquery is SqlSubquery statement)
                return new SqlExists(statement, negated);
            // a builder of text: its text after the keyword, as it was
            return ConditionBuilder.Text((negated ? "NOT EXISTS " : "EXISTS ") + ((SqlTransitionalText)subquery).Text, true);
        }
    }

    internal static class ExpressionCompilerResultExtension
    {
        // carries the type a projection of the argument decodes from (an aggregate of a dynamic property or a JSON value)
        public static ExpressionCompiler.Result With(this ExpressionCompiler.Result result, ExpressionCompiler.Result argument)
        {
            result.DynamicPropertyType = argument.DynamicPropertyType;
            result.JsonValueType = argument.JsonValueType;
            return result;
        }

        public static ExpressionCompiler.Result WithJson(this ExpressionCompiler.Result result, DbType type)
        {
            result.JsonValueType = type;
            return result;
        }

        public static ExpressionCompiler.Result WithDynamicProperty(this ExpressionCompiler.Result result, DynamicPropertyValueType type)
        {
            result.DynamicPropertyType = type;
            return result;
        }
    }
}
