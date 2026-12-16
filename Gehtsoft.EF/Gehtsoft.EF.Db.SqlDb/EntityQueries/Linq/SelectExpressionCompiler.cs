using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq
{
    internal class SelectExpressionCompiler
    {
        public Type EntityType { get; private set; }

        public LambdaExpression Select { get; private set; }

        private List<Expression> mWhere;
        public bool HasWhere => mWhere?.Count > 0;
        public IList<Expression> Where => mWhere ?? (mWhere = new List<Expression>());

        // The sort keys, the primary one first.
        private readonly List<(Expression Key, SortDir Direction)> mOrderBy = new List<(Expression Key, SortDir Direction)>();

        // The ThenBy keys met since the last OrderBy, the innermost first.
        private readonly List<(Expression Key, SortDir Direction)> mThenBy = new List<(Expression Key, SortDir Direction)>();

        public bool HasOrderBy => mOrderBy.Count > 0;

        public IEnumerable<(Expression Key, SortDir Direction)> OrderBy => mOrderBy;

        private static List<Expression> SortKeys(Expression argument)
        {
            if (argument.NodeType == ExpressionType.Quote)
                argument = ((UnaryExpression)argument).Operand;

            if (argument.NodeType != ExpressionType.Lambda)
                throw new ArgumentException("Only lambda functions are supported in order by", nameof(argument));

            // Every key goes to the ExpressionCompiler, which throws on what it cannot translate:
            // an anonymous type gives one key per member, any other body is one key.
            var body = ((LambdaExpression)argument).Body;
            if (body.NodeType == ExpressionType.New)
                return new List<Expression>(((NewExpression)body).Arguments);
            return new List<Expression> { body };
        }

        // Skip and Take (First is a Take of 1) from the innermost to the outermost.
        private readonly List<(bool IsSkip, int Count)> mLimits = new List<(bool IsSkip, int Count)>();

        // The first operation met above a Skip or a Take that SQL would apply before the limit instead of after it.
        private string mRowOperation;

        public int? Skip
        {
            get
            {
                ComposeLimits(out int? skip, out _);
                return skip;
            }
        }

        public int? Take
        {
            get
            {
                ComposeLimits(out _, out int? take);
                return take;
            }
        }

        private void ComposeLimits(out int? skip, out int? take)
        {
            skip = null;
            take = null;
            foreach (var (isSkip, count) in mLimits)
            {
                if (isSkip)
                {
                    skip = (skip ?? 0) + count;
                    if (take != null)
                        take = Math.Max(take.Value - count, 0);
                }
                else
                    take = take == null ? count : Math.Min(take.Value, count);
            }
        }

        // An operation that filters, sorts, groups or aggregates the rows: the query compiles from the outermost
        // operation inward, so a Skip or Take met later is applied before it.
        private void RowOperation(string name) => mRowOperation = mRowOperation ?? name;

        private void AddLimit(bool isSkip, int count)
        {
            if (mRowOperation != null)
                throw new NotSupportedException($"{mRowOperation} after Skip, Take or First is not supported: SQL would apply it before the limit");
            mLimits.Insert(0, (isSkip, count));
        }
        public bool First { get; private set; }
        public bool FirstOrDefault { get; private set; }

        private List<Tuple<string, Expression>> mGroupByKey;
        private Type mGroupByKeyType;
        private Type mGroupingType;

        public IReadOnlyCollection<Tuple<string, Expression>> GroupByKey => mGroupByKey;
        public Type GroupByKeyType => mGroupByKeyType;
        public Type GroupingType => mGroupingType;
        public bool HasGroupBy => mGroupByKey?.Count > 0;

        public SelectExpressionCompiler()
        {
        }

        public void Compile(Expression expression)
        {
            if ((expression.NodeType == ExpressionType.Constant || expression.NodeType == ExpressionType.Parameter) &&
                 expression.Type.IsConstructedGenericType)
            {
                Type candidate = EntityType = expression.Type.GenericTypeArguments[0];
                Type iface = typeof(QueryableEntity<>).MakeGenericType(candidate);
                if (iface.IsAssignableFrom(expression.Type))
                {
                    EntityType = candidate;
                    if (mGroupByKeyType != null)
                        mGroupingType = typeof(IGrouping<,>).MakeGenericType(mGroupByKeyType, EntityType);
                }
            }
            else if (expression.NodeType == ExpressionType.Call)
            {
                MethodCallExpression callExpression = (MethodCallExpression)expression;
                if (callExpression.Method.Name == "Where")
                {
                    RowOperation("Where");
                    if (mWhere == null)
                        mWhere = new List<Expression>();
                    mWhere.Add(callExpression.Arguments[1]);
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "OrderBy" || callExpression.Method.Name == "OrderByDescending")
                {
                    // The query compiles from the outermost operation inward. An OrderBy and the ThenBy keys after it
                    // make one group; a group met earlier comes from a later OrderBy, which LINQ makes the primary
                    // order, and the earlier ordering only breaks its ties.
                    RowOperation(callExpression.Method.Name);
                    SortDir direction = callExpression.Method.Name == "OrderBy" ? SortDir.Asc : SortDir.Desc;
                    foreach (Expression key in SortKeys(callExpression.Arguments[1]))
                        mOrderBy.Add((key, direction));
                    mOrderBy.AddRange(mThenBy);
                    mThenBy.Clear();
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "ThenBy" || callExpression.Method.Name == "ThenByDescending")
                {
                    RowOperation(callExpression.Method.Name);
                    SortDir direction = callExpression.Method.Name == "ThenBy" ? SortDir.Asc : SortDir.Desc;
                    var keys = SortKeys(callExpression.Arguments[1]);
                    for (int i = keys.Count - 1; i >= 0; i--)
                        mThenBy.Insert(0, (keys[i], direction));
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "GroupBy")
                {
                    RowOperation("GroupBy");
                    if (mGroupByKey == null)
                        mGroupByKey = new List<Tuple<string, Expression>>();

                    Expression groupByExpression = callExpression.Arguments[1];
                    LambdaExpression groupByLambda;

                    if (groupByExpression.NodeType == ExpressionType.Quote)
                        groupByExpression = ((UnaryExpression)groupByExpression).Operand;

                    if (groupByExpression.NodeType == ExpressionType.Lambda)
                        groupByLambda = (LambdaExpression)groupByExpression;
                    else
                        throw new ArgumentException("Only lambda functions are supported in group by", nameof(expression));

                    mGroupByKeyType = groupByLambda.ReturnType;

                    // A Call key is a compiled expression (e.g. a dynamic property
                    // e.DynamicProperties.Get<T>(...)); accept it alongside a member access.
                    if (groupByLambda.Body.NodeType == ExpressionType.MemberAccess ||
                        groupByLambda.Body.NodeType == ExpressionType.Call)
                    {
                        mGroupByKey.Add(new Tuple<string, Expression>("Key", groupByLambda.Body));
                    }
                    else if (groupByLambda.Body.NodeType == ExpressionType.New)
                    {
                        NewExpression newExpression = (NewExpression)groupByLambda.Body;
                        for (int i = 0; i < newExpression.Members.Count; i++)
                        {
                            if (newExpression.Arguments[i].NodeType == ExpressionType.MemberAccess ||
                                newExpression.Arguments[i].NodeType == ExpressionType.Call)
                                mGroupByKey.Add(new Tuple<string, Expression>(newExpression.Members[i].Name, newExpression.Arguments[i]));
                            else
                                throw new ArgumentException("Only member access is supported in group by key");
                        }
                    }
                    else if (groupByLambda.Body.NodeType == ExpressionType.Constant)
                    {
                        //omit group by
                    }
                    else
                        throw new ArgumentException("Only member access is supported in group by key");

                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "Select")
                {
                    Expression selectExpression = callExpression.Arguments[1];
                    if (selectExpression.NodeType == ExpressionType.Quote)
                        selectExpression = ((UnaryExpression)selectExpression).Operand;
                    if (selectExpression.NodeType == ExpressionType.Lambda)
                        Select = (LambdaExpression)selectExpression;
                    else
                        throw new ArgumentException("Only lambda functions are supported in select", nameof(expression));
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "Count")
                {
                    RowOperation("Count");
                    Select = Expression.Lambda(Expression.Call(typeof(SqlFunction).GetMethod("Count")));
                    if (callExpression.Arguments.Count > 1)
                    {
                        if (mWhere == null)
                            mWhere = new List<Expression>();
                        mWhere.Add(callExpression.Arguments[1]);
                    }
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "Max" ||
                    callExpression.Method.Name == "Min" ||
                    callExpression.Method.Name == "Average" ||
                    callExpression.Method.Name == "Avg" ||
                    callExpression.Method.Name == "Sum")
                {
                    string name = callExpression.Method.Name;
                    RowOperation(name);
                    if (name == "Average")
                        name = "Avg";

                    MethodInfo methodInfo = typeof(SqlFunction).GetMethod(name);
                    if (methodInfo.IsGenericMethodDefinition)
                        methodInfo = methodInfo.MakeGenericMethod(callExpression.Method.ReturnType);
                    if (callExpression.Arguments.Count == 2)
                    {
                        Expression argument = callExpression.Arguments[1];
                        if (argument.NodeType == ExpressionType.Quote)
                            argument = (argument as UnaryExpression).Operand;
                        if (argument.NodeType != ExpressionType.Lambda)
                            throw new ArgumentException("Only lambda is supported as argument for max function", nameof(expression));
                        LambdaExpression lambdaArgument = argument as LambdaExpression;

                        Select = Expression.Lambda(Expression.Call(methodInfo, lambdaArgument.Body));
                        Compile(callExpression.Arguments[0]);
                    }
                    else
                    {
                        Compile(callExpression.Arguments[0]);
                        if (Select.Body.NodeType == ExpressionType.New)
                            throw new InvalidOperationException("Only one field select can be aggregated using parameterless aggregation function");
                        Select = Expression.Lambda(Expression.Call(methodInfo, Select.Body));
                    }
                }
                else if (callExpression.Method.Name == "Skip")
                {
                    Expression valueExpression = callExpression.Arguments[1];
                    AddLimit(true, (int)(Expression.Lambda(valueExpression).Compile().DynamicInvoke()));
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "Take")
                {
                    Expression valueExpression = callExpression.Arguments[1];
                    AddLimit(false, (int)(Expression.Lambda(valueExpression).Compile().DynamicInvoke()));
                    Compile(callExpression.Arguments[0]);
                }
                else if (callExpression.Method.Name == "First" || callExpression.Method.Name == "FirstOrDefault")
                {
                    AddLimit(false, 1);
                    if (callExpression.Method.Name == "First")
                        First = true;
                    else
                        FirstOrDefault = true;
                    // First(predicate) / FirstOrDefault(predicate): the predicate is a where condition
                    if (callExpression.Arguments.Count > 1)
                    {
                        RowOperation(callExpression.Method.Name);
                        Where.Add(callExpression.Arguments[1]);
                    }
                    Compile(callExpression.Arguments[0]);
                }
                else
                {
                    throw new ArgumentException($"The method {callExpression.Method.Name} isn't supported", nameof(expression));
                }
            }
        }
    }
}