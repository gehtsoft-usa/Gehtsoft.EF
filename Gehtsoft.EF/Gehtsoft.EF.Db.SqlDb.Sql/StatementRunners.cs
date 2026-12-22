using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using SqlStatement = Gehtsoft.EF.Db.SqlDb.Sql.CodeDom.SqlStatement;
using Gehtsoft.EF.Db.SqlDb.Sql.CodeDom;
using Gehtsoft.EF.Entities;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static Gehtsoft.EF.Db.SqlDb.Sql.CodeDom.SqlBaseExpression;

namespace Gehtsoft.EF.Db.SqlDb.Sql
{
    internal static class StatementRunner
    {
        internal static T CalculateExpression<T>(SqlBaseExpression expression, SqlCodeDomBuilder codeDomBuilder)
        {
            object value = CalculateExpression(expression, codeDomBuilder, codeDomBuilder.Connection).Value;
            return (T)Convert.ChangeType(value, typeof(T));
        }
        internal static SqlConstant CalculateExpression(SqlBaseExpression expression, SqlCodeDomBuilder codeDomBuilder, SqlDbConnection connection)
        {
            if (expression is SqlField)
            {
                return null;
            }
            else if (expression is SqlAggrFunc)
            {
                return null;
            }
            else if (expression is SqlBinaryExpression binaryExpression)
            {
                SqlBaseExpression leftOperand = CalculateExpression(binaryExpression.LeftOperand, codeDomBuilder, connection);
                SqlBaseExpression rightOperand = CalculateExpression(binaryExpression.RightOperand, codeDomBuilder, connection);

                if (leftOperand == null || rightOperand == null)
                    return null;

                return SqlBinaryExpression.TryGetConstant(leftOperand, binaryExpression.Operation, rightOperand);
            }
            else if (expression is SqlConstant constant)
            {
                return constant;
            }
            else if (expression is GlobalParameter globalParameter)
            {
                return CalculateExpression(globalParameter.InnerExpression, codeDomBuilder, connection);
            }
            else if (expression is GetLastResult)
            {
                return new SqlConstant(codeDomBuilder.LastStatementResult, ResultTypes.RowSet);
            }
            else if (expression is GetRowsCount getRowsCount)
            {
                SqlConstant param = CalculateExpression(getRowsCount.Parameter, codeDomBuilder, connection);
                if (param == null)
                    return null;

                List<object> array = param.Value as List<object>;
                return new SqlConstant(array.Count, ResultTypes.Integer);
            }
            else if (expression is GetRow getRow)
            {
                SqlConstant rowSetParam = CalculateExpression(getRow.RowSetParameter, codeDomBuilder, connection);
                if (rowSetParam == null)
                    return null;

                List<object> array = rowSetParam.Value as List<object>;

                SqlConstant indexParam = CalculateExpression(getRow.IndexParameter, codeDomBuilder, connection);
                if (indexParam == null)
                    return null;

                int index = (int)indexParam.Value;

                if (index < 0 || index >= array.Count)
                {
                    throw new SqlParserException(new SqlError(null, 0, 0, "Index out of range"));
                }

                return new SqlConstant(array[index], ResultTypes.Row);
            }
            else if (expression is GetField getField)
            {
                SqlConstant rowParam = CalculateExpression(getField.RowParameter, codeDomBuilder, connection);
                if (rowParam == null)
                    return null;

                dynamic dictionary = rowParam.Value;
                if (dictionary == null)
                {
                    throw new SqlParserException(new SqlError(null, 0, 0, "Runtime error in getting ROW"));
                }

                SqlConstant nameParam = CalculateExpression(getField.NameParameter, codeDomBuilder, connection);
                if (nameParam == null)
                    return null;

                string name = (string)nameParam.Value;

                if (!(dictionary as IDictionary<string, object>).ContainsKey(name))
                {
                    throw new SqlParserException(new SqlError(null, 0, 0, $"ROW doesn't contain field '{name}'"));
                }

                if (SqlBaseExpression.GetResultType((dictionary as IDictionary<string, object>)[name].GetType()) != getField.ResultType)
                {
                    throw new SqlParserException(new SqlError(null, 0, 0, $"Field '{name}' is not of type '{getField.ResultType}'"));
                }

                return new SqlConstant((dictionary as IDictionary<string, object>)[name], getField.ResultType);
            }
            else if (expression is NewRowSet)
            {
                return new SqlConstant(new List<object>(), ResultTypes.RowSet);
            }
            else if (expression is NewRow)
            {
                return new SqlConstant(new Dictionary<string, object>(), ResultTypes.Row);
            }
            else if (expression is Fetch fetch)
            {
                SqlConstant param = CalculateExpression(fetch.Parameter, codeDomBuilder, connection);
                if (param == null)
                    return null;
                Tuple<SqlSelectStatement, SelectRunner> pair = (Tuple<SqlSelectStatement, SelectRunner>)param.Value;
                if (pair == null)
                    throw new SqlParserException(new SqlError(null, 0, 0, "Possibly cursor is not opened"));

                SqlSelectStatement selectStatement = pair.Item1;
                SelectRunner selectRunner = pair.Item2;
                return new SqlConstant(selectRunner.ReadNext(selectStatement), ResultTypes.Row);
            }
            else if (expression is AssignExpression assignExpression)
            {
                SqlConstant param = CalculateExpression(assignExpression.RightOperand, codeDomBuilder, connection);
                codeDomBuilder.UpdateGlobalParameter(assignExpression.LeftOperand.Name, param);
                return param;
            }
            else if (expression is SqlUnaryExpression unar)
            {
                SqlBaseExpression operand = CalculateExpression(unar.Operand, codeDomBuilder, connection);

                if (!(operand is SqlConstant))
                    return null;

                return SqlUnaryExpression.TryGetConstant(operand, unar.Operation);
            }
            else if (expression is SqlCallFuncExpression callFunc)
            {
                List<SqlConstant> pars = new List<SqlConstant>();
                foreach (SqlBaseExpression expr in callFunc.Parameters)
                {
                    SqlBaseExpression curr = CalculateExpression(expr, codeDomBuilder, connection);
                    if (curr is SqlConstant cnst)
                    {
                        pars.Add(cnst);
                    }
                    else
                    {
                        return null;
                    }
                }

                ResultTypes resultType = ResultTypes.Unknown;
                object value = null;

                try
                {
                    switch (callFunc.Name)
                    {
                        case "TRIM":
                            resultType = ResultTypes.String;
                            value = ((string)pars[0].Value).Trim();
                            break;
                        case "LTRIM":
                            resultType = ResultTypes.String;
                            value = ((string)pars[0].Value).TrimStart();
                            break;
                        case "RTRIM":
                            resultType = ResultTypes.String;
                            value = ((string)pars[0].Value).TrimEnd();
                            break;
                        case "UPPER":
                            resultType = ResultTypes.String;
                            value = ((string)pars[0].Value).ToUpper();
                            break;
                        case "LOWER":
                            resultType = ResultTypes.String;
                            value = ((string)pars[0].Value).ToLower();
                            break;
                        case "TOSTRING":
                            resultType = ResultTypes.String;
                            value = pars[0].Value.ToString();
                            break;
                        case "TOINT":
                            int intRes;
                            if (int.TryParse((string)pars[0].Value, out intRes))
                            {
                                resultType = ResultTypes.Integer;
                                value = intRes;
                            }
                            break;
                        case "TODOUBLE":
                            double doubleRes;
                            if (double.TryParse((string)pars[0].Value, out doubleRes))
                            {
                                resultType = ResultTypes.Double;
                                value = doubleRes;
                            }
                            break;
                        case "TODATE":
                            DateTime? dtt = TryParseDateTime((string)pars[0].Value);
                            if (dtt.HasValue)
                            {
                                resultType = ResultTypes.DateTime;
                                value = dtt.Value;
                            }
                            break;
                        case "TOTIMESTAMP":
                            DateTime? dtt1 = TryParseDateTime((string)pars[0].Value);
                            if (dtt1.HasValue)
                            {
                                resultType = ResultTypes.Integer;
                                value = UnixTimeStampUTC(dtt1.Value);
                            }
                            break;
                        case "ABS":
                            if (pars[0].ResultType == ResultTypes.Integer)
                            {
                                resultType = ResultTypes.Integer;
                                value = Math.Abs((int)pars[0].Value);
                            }
                            else if (pars[0].ResultType == ResultTypes.Double)
                            {
                                resultType = ResultTypes.Double;
                                value = Math.Abs((double)pars[0].Value);
                            }
                            else
                            {
                                return null;
                            }
                            break;
                        case "LIKE":
                            resultType = ResultTypes.Boolean;
                            value = ((string)pars[0].Value).Like((string)pars[1].Value);
                            break;
                        case "NOTLIKE":
                            resultType = ResultTypes.Boolean;
                            value = !((string)pars[0].Value).Like((string)pars[1].Value);
                            break;
                        case "STARTSWITH":
                            resultType = ResultTypes.Boolean;
                            value = ((string)pars[0].Value).StartsWith((string)pars[1].Value);
                            break;
                        case "ENDSWITH":
                            resultType = ResultTypes.Boolean;
                            value = ((string)pars[0].Value).EndsWith((string)pars[1].Value);
                            break;
                        case "CONTAINS":
                            resultType = ResultTypes.Boolean;
                            value = ((string)pars[0].Value).Contains((string)pars[1].Value);
                            break;
                    }
                }
                catch
                {
                    return null;
                }
                return new SqlConstant(value, resultType);
            }
            else if (expression is SqlInExpression inExpression)
            {
                bool inExpressionResult = false;
                SqlBaseExpression leftOperand = CalculateExpression(inExpression.LeftOperand, codeDomBuilder, connection);
                if (leftOperand == null)
                    return null;

                SqlBaseExpression rightOperand;
                if (inExpression.RightOperandAsList != null)
                {
                    foreach (SqlBaseExpression expr in inExpression.RightOperandAsList)
                    {
                        rightOperand = CalculateExpression(expr, codeDomBuilder, connection);
                        if (rightOperand == null)
                            return null;
                        if (((SqlConstant)leftOperand).Value.Equals(((SqlConstant)rightOperand).Value))
                        {
                            inExpressionResult = true;
                            break;
                        }
                    }
                }
                else if (inExpression.RightOperandAsSelect != null)
                {
                    SelectRunner runner = new SelectRunner(codeDomBuilder, connection);
                    List<object> selectResult = runner.Run(inExpression.RightOperandAsSelect) as List<object>;
                    foreach (object recordObj in selectResult)
                    {
                        IDictionary<string, object> record = recordObj as IDictionary<string, object>;
                        if (((SqlConstant)leftOperand).Value.Equals(record[record.Keys.First()]))
                        {
                            inExpressionResult = true;
                            break;
                        }
                    }
                }
                if (inExpression.Operation == SqlInExpression.OperationType.NotIn)
                    inExpressionResult = !inExpressionResult;
                return new SqlConstant(inExpressionResult, ResultTypes.Boolean);
            }
            else if (expression is SqlSelectExpression selectExpression)
            {
                SelectRunner runner = new SelectRunner(codeDomBuilder, connection);
                List<object> selectResult = runner.Run(selectExpression.SelectStatement) as List<object>;
                if (selectResult.Count > 0)
                {
                    object recordObj = selectResult[0];
                    IDictionary<string, object> record = recordObj as IDictionary<string, object>;
                    return new SqlConstant(record[record.Keys.First()], selectExpression.ResultType);
                }
                else
                {
                    return new SqlConstant(null, selectExpression.ResultType);
                }
            }
            return null;
        }

        private static DateTime? TryParseDateTime(string strDateTime)
        {
            if (!DateTime.TryParseExact(strDateTime,
                "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dtt))
            {
                if (!DateTime.TryParseExact(strDateTime,
                    "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out dtt))
                {
                    if (!DateTime.TryParseExact(strDateTime,
                        "yyyy-MM-dd HH", CultureInfo.InvariantCulture, DateTimeStyles.None, out dtt))
                    {
                        if (!DateTime.TryParseExact(strDateTime,
                            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dtt))
                        {
                            return null;
                        }
                    }
                }
            }
            return dtt;
        }

        private static int UnixTimeStampUTC(DateTime currentTime)
        {
            DateTime zuluTime = currentTime.ToUniversalTime();
            DateTime unixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
            return (Int32)(zuluTime.Subtract(unixEpoch)).TotalSeconds;
        }

        internal static Expression CalculateExpressionValue<T>(SqlBaseExpression expression, SqlCodeDomBuilder builder)
        {
            Expression callExpr = Expression.Call(typeof(StatementRunner), "CalculateExpression", new Type[] { typeof(T) },
                    Expression.Constant(expression), Expression.Constant(builder)
            );
            return callExpr;
        }
    }

    internal abstract class SqlStatementRunner<T>
    {
        protected abstract SqlCodeDomBuilder CodeDomBuilder { get; }
        protected abstract SqlDbConnection Connection { get; }

        protected SqlConstant CalculateExpression(SqlBaseExpression expression)
        {
            return StatementRunner.CalculateExpression(expression, CodeDomBuilder, Connection);
        }

        internal abstract AQueryBuilder GetQueryBuilder(T statement);

        protected abstract SqlStatement SqlStatement { get; }

        protected abstract QueryWithWhereBuilder MainBuilder { get; }

        // the items of FROM and the entities of the builder they became (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md rule 2)
        private readonly Dictionary<Statement.EntityEntry, QueryBuilderEntity> mSources = new Dictionary<Statement.EntityEntry, QueryBuilderEntity>();

        // the nodes of the items of the select list by their aliases
        private readonly Dictionary<string, SqlExpr> mAliasNodes = new Dictionary<string, SqlExpr>(StringComparer.InvariantCultureIgnoreCase);

        /// <summary>Records the entity of the builder an item of FROM became.</summary>
        protected void MapSource(Statement.EntityEntry entry, QueryBuilderEntity entity)
        {
            if (entry != null)
                mSources[entry] = entity;
        }

        /// <summary>Records the node of an item of the select list, which a use of its alias is.</summary>
        protected void MapAlias(string alias, SqlExpr node)
        {
            if (alias != null)
                mAliasNodes[alias] = node;
        }

        /// <summary>
        /// Marks a builder of the runner: a boolean value where a condition is expected is value = true, a condition
        /// where a value is expected a CASE on the dialects without a boolean value (decision 2 of the plan).
        /// </summary>
        protected static TBuilder Normalizing<TBuilder>(TBuilder builder) where TBuilder : AQueryBuilder
        {
            builder.NormalizesBooleans = true;
            return builder;
        }

        /// <summary>
        /// A value of the statement, typed as the values were bound before the translation (rule 3 of the plan): <c>int</c>,
        /// <c>double</c>, <c>bool</c> and <c>DateTime</c> as they are, <c>DateTimeOffset</c> as its local time, a null as
        /// a null string, anything else as its text.
        /// </summary>
        internal static SqlExpr Value(object value)
        {
            switch (value)
            {
                case null:
                    return new SqlValue(null, DbType.String);
                case int intValue:
                    return new SqlValue(intValue, DbType.Int32);
                case double doubleValue:
                    return new SqlValue(doubleValue, DbType.Double);
                case bool boolValue:
                    return new SqlValue(boolValue, DbType.Boolean);
                case DateTime dateTimeValue:
                    return new SqlValue(dateTimeValue, DbType.DateTime);
                case DateTimeOffset dateTimeOffsetValue:
                    return new SqlValue(dateTimeOffsetValue.LocalDateTime, DbType.DateTime);
                default:
                    return new SqlValue(value.ToString(), DbType.String);
            }
        }

        /// <summary>A boolean value where a condition is expected is value = true (decision 2 of the plan).</summary>
        protected static SqlExpr AsCondition(SqlExpr expression)
        {
            if (expression != null && !expression.IsCondition && expression.DbType == DbType.Boolean)
                return new SqlBinary(SqlBinaryOp.Eq, expression, new SqlValue(true, DbType.Boolean));
            return expression;
        }

        /// <summary>The node of an expression that must make one: a global parameter with no value or anything else nothing is made of is reported.</summary>
        protected SqlExpr Required(SqlBaseExpression expression) => Translate(expression) ?? throw MissedOperand(expression, "Unknown expression");

        private static SqlParserException MissedOperand(SqlBaseExpression operand, string message)
        {
            if (operand is GlobalParameter globalParameter)
                return new SqlParserException(new SqlError(null, 0, 0, $"Not found global parameter {globalParameter.Name}, not declared in IMPORT, DECLARE or SET statement"));
            return new SqlParserException(new SqlError(null, 0, 0, message));
        }

        // the column of the source of an item of FROM; an item the runner has not mapped is found by its table
        private SqlExpr Column(Statement.EntityEntry entry, TableDescriptor.ColumnInfo column, AggFn aggFn = AggFn.None)
        {
            QueryBuilderEntity entity = null;
            if (entry != null)
                mSources.TryGetValue(entry, out entity);
            return MainBuilder.Where.ColumnExpression(aggFn, entity, column);
        }

        // the statement of a select of the statement, embedded with its values (rule 4 of the plan)
        private AQueryBuilder Subquery(SqlSelectStatement select)
        {
            SelectRunner runner = new SelectRunner(CodeDomBuilder, Connection);
            return runner.GetQueryBuilder(select);
        }

        /// <summary>
        /// Translates an expression of the statement into a node (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md step 4):
        /// a field is the column of the source it was resolved against, a constant or a global parameter a value. Null
        /// where nothing can be made of the expression (a global parameter with no value, an unknown function), for
        /// the caller to report.
        /// </summary>
        protected SqlExpr Translate(SqlBaseExpression expression)
        {
            if (expression is SqlField field)
                return TranslateField(field);
            else if (expression is SqlAggrFunc aggrFunc)
                return TranslateAggregate(aggrFunc);
            else if (expression is SqlBinaryExpression binaryExpression)
                return TranslateBinary(binaryExpression);
            else if (expression is SqlConstant constant)
                return Value(constant.Value);
            else if (expression is GlobalParameter globalParameter)
                return TranslateGlobalParameter(globalParameter);
            else if (expression is GetLastResult || expression is GetRowsCount || expression is GetRow || expression is GetField ||
                     expression is NewRowSet || expression is NewRow || expression is Fetch || expression is AssignExpression)
                return Translate(CalculateExpression(expression));
            else if (expression is SqlUnaryExpression unar)
                return TranslateUnary(unar);
            else if (expression is SqlCallFuncExpression callFunc)
                return TranslateCall(callFunc);
            else if (expression is SqlInExpression inExpression)
                return TranslateIn(inExpression);
            else if (expression is SqlSelectExpression selectExpression)
                return SqlExpr.Subquery(Subquery(selectExpression.SelectStatement));
            return null;
        }

        private SqlExpr TranslateField(SqlField field)
        {
            if (field.EntityDescriptor != null)
            {
                TableDescriptor.ColumnInfo column = null;
                try
                {
                    column = field.EntityDescriptor.TableDescriptor[field.FieldName];
                }
                catch { }
                if (column != null)
                    return Column(field.Entry, column);
            }
            if (SqlStatement.AliasEntrys.Exists(field.Name))
            {
                // the item of the select list the alias names (in Oracle, for example, an alias can not be used in WHERE)
                if (mAliasNodes.TryGetValue(field.Name, out SqlExpr node))
                    return node;
                return Translate(SqlStatement.AliasEntrys.Find(field.Name).Expression);
            }
            throw new SqlParserException(new SqlError(null, 0, 0, $"Unknown operand '{field.Name}'"));
        }

        private SqlExpr TranslateAggregate(SqlAggrFunc aggrFunc)
        {
            if (aggrFunc.Name == "COUNT" && aggrFunc.Field == null) // COUNT(*)
                return SqlExpr.Count();
            AggFn fn;
            switch (aggrFunc.Name)
            {
                case "COUNT":
                    fn = AggFn.Count;
                    break;
                case "MAX":
                    fn = AggFn.Max;
                    break;
                case "MIN":
                    fn = AggFn.Min;
                    break;
                case "AVG":
                    fn = AggFn.Avg;
                    break;
                case "SUM":
                    fn = AggFn.Sum;
                    break;
                default:
                    return null;
            }
            // COUNT of a field counts its distinct values, as before
            return Column(aggrFunc.Field.Entry, aggrFunc.Field.EntityDescriptor.TableDescriptor[aggrFunc.Field.Name], fn);
        }

        private SqlExpr TranslateBinary(SqlBinaryExpression binaryExpression)
        {
            SqlExpr left = Translate(binaryExpression.LeftOperand) ?? throw MissedOperand(binaryExpression.LeftOperand, "Left operand missed");
            SqlExpr right = Translate(binaryExpression.RightOperand) ?? throw MissedOperand(binaryExpression.RightOperand, "Right operand missed");
            if (binaryExpression.LeftOperand is GlobalParameter || binaryExpression.RightOperand is GlobalParameter)
                SqlBinaryExpression.CheckOperands(binaryExpression.LeftOperand, binaryExpression.Operation, binaryExpression.RightOperand, null, 0, 0, true);

            switch (binaryExpression.Operation)
            {
                case SqlBinaryExpression.OperationType.Eq:
                    return new SqlBinary(SqlBinaryOp.Eq, left, right);
                case SqlBinaryExpression.OperationType.Neq:
                    return new SqlBinary(SqlBinaryOp.Neq, left, right);
                case SqlBinaryExpression.OperationType.Gt:
                    return new SqlBinary(SqlBinaryOp.Gt, left, right);
                case SqlBinaryExpression.OperationType.Ge:
                    return new SqlBinary(SqlBinaryOp.Ge, left, right);
                case SqlBinaryExpression.OperationType.Ls:
                    return new SqlBinary(SqlBinaryOp.Ls, left, right);
                case SqlBinaryExpression.OperationType.Le:
                    return new SqlBinary(SqlBinaryOp.Le, left, right);
                case SqlBinaryExpression.OperationType.Or:
                    return SqlLogical.Combine(SqlLogicalOp.Or, AsCondition(left), AsCondition(right));
                case SqlBinaryExpression.OperationType.And:
                    return SqlLogical.Combine(SqlLogicalOp.And, AsCondition(left), AsCondition(right));
                case SqlBinaryExpression.OperationType.Plus:
                    return new SqlBinary(SqlBinaryOp.Add, left, right);
                case SqlBinaryExpression.OperationType.Minus:
                    return new SqlBinary(SqlBinaryOp.Subtract, left, right);
                case SqlBinaryExpression.OperationType.Div:
                    return new SqlBinary(SqlBinaryOp.Divide, left, right);
                case SqlBinaryExpression.OperationType.Mult:
                    return new SqlBinary(SqlBinaryOp.Multiply, left, right);
                case SqlBinaryExpression.OperationType.Concat:
                    return new SqlCall(SqlFunctionId.Concat, left, right);
                default:
                    throw new SqlParserException(new SqlError(null, 0, 0, "Unknown operation"));
            }
        }

        private SqlExpr TranslateGlobalParameter(GlobalParameter globalParameter)
        {
            SqlConstant cnst = globalParameter.InnerExpression;
            if (cnst == null)
            {
                IDictionary<string, object> dict = this.CodeDomBuilder.ParametersDictionary;
                if (dict != null)
                {
                    string name = globalParameter.Name.Substring(1);
                    if (dict.ContainsKey(name))
                    {
                        cnst = new SqlConstant(dict[name], SqlBaseExpression.GetResultType(dict[name].GetType()));
                        globalParameter.SetInnerExpression(cnst);
                    }
                }
            }
            return Translate(cnst);
        }

        private SqlExpr TranslateUnary(SqlUnaryExpression unar)
        {
            SqlExpr operand = Translate(unar.Operand) ?? throw MissedOperand(unar.Operand, "Operand missed");
            switch (unar.Operation)
            {
                case SqlUnaryExpression.OperationType.IsNull:
                    return new SqlIsNull(operand);
                case SqlUnaryExpression.OperationType.IsNotNull:
                    return new SqlIsNull(operand, true);
            }
            if (unar.Operand is GlobalParameter)
                SqlUnaryExpression.CheckOperationAndType(unar.Operation, unar.Operand, null, 0, 0, true);
            switch (unar.Operation)
            {
                case SqlUnaryExpression.OperationType.Minus:
                    return new SqlUnary(SqlUnaryOp.Negate, operand);
                case SqlUnaryExpression.OperationType.Plus:
                    return new SqlUnary(SqlUnaryOp.Plus, operand);
                case SqlUnaryExpression.OperationType.Not:
                    return new SqlNot(AsCondition(operand));
                default:
                    return operand;
            }
        }

        private SqlExpr TranslateCall(SqlCallFuncExpression callFunc)
        {
            SqlFunctionId funcId;
            bool isNot = false;
            switch (callFunc.Name)
            {
                case "TRIM":
                    funcId = SqlFunctionId.Trim;
                    break;
                case "LTRIM":
                    funcId = SqlFunctionId.TrimLeft;
                    break;
                case "RTRIM":
                    funcId = SqlFunctionId.TrimRight;
                    break;
                case "UPPER":
                    funcId = SqlFunctionId.Upper;
                    break;
                case "LOWER":
                    funcId = SqlFunctionId.Lower;
                    break;
                case "TOSTRING":
                    funcId = SqlFunctionId.ToString;
                    break;
                case "TOINT":
                    funcId = SqlFunctionId.ToInteger;
                    break;
                case "TODOUBLE":
                    funcId = SqlFunctionId.ToDouble;
                    break;
                case "TODATE":
                    funcId = SqlFunctionId.ToDate;
                    break;
                case "TOTIMESTAMP":
                    funcId = SqlFunctionId.ToTimestamp;
                    break;
                case "ABS":
                    funcId = SqlFunctionId.Abs;
                    break;
                case "LIKE":
                case "STARTSWITH":
                case "ENDSWITH":
                case "CONTAINS":
                    funcId = SqlFunctionId.Like;
                    break;
                case "NOTLIKE":
                    funcId = SqlFunctionId.Like;
                    isNot = true;
                    break;
                default:
                    return null;
            }

            // the mask of STARTSWITH, ENDSWITH and CONTAINS is concatenated to the value by an expression of the Code DOM,
            // translated as any other: its checks of the operands and its errors are the ones of a concatenation, as before
            SqlBaseExpressionCollection parameters = callFunc.Parameters;
            SqlConstant Mask() => new SqlConstant("%", SqlBaseExpression.ResultTypes.String);
            switch (callFunc.Name)
            {
                case "STARTSWITH":
                    parameters = new SqlBaseExpressionCollection { callFunc.Parameters[0], new SqlBinaryExpression(callFunc.Parameters[1], SqlBinaryExpression.OperationType.Concat, Mask()) };
                    break;
                case "ENDSWITH":
                    parameters = new SqlBaseExpressionCollection { callFunc.Parameters[0], new SqlBinaryExpression(Mask(), SqlBinaryExpression.OperationType.Concat, callFunc.Parameters[1]) };
                    break;
                case "CONTAINS":
                    parameters = new SqlBaseExpressionCollection
                    {
                        callFunc.Parameters[0],
                        new SqlBinaryExpression(Mask(), SqlBinaryExpression.OperationType.Concat,
                            new SqlBinaryExpression(callFunc.Parameters[1], SqlBinaryExpression.OperationType.Concat, Mask())),
                    };
                    break;
            }

            var args = new List<SqlExpr>();
            foreach (SqlBaseExpression parameter in parameters)
                args.Add(Translate(parameter) ?? throw MissedOperand(parameter, "Unknown expression"));

            if (funcId != SqlFunctionId.Like)
                return new SqlCall(funcId, args.ToArray());

            SqlExpr like = new SqlBinary(SqlBinaryOp.Like, args[0], args[1]);
            return isNot ? new SqlNot(like) : like;
        }

        private SqlExpr TranslateIn(SqlInExpression inExpression)
        {
            SqlExpr left = Translate(inExpression.LeftOperand) ?? throw MissedOperand(inExpression.LeftOperand, "Left operand missed");
            bool negated = inExpression.Operation == SqlInExpression.OperationType.NotIn;
            if (inExpression.RightOperandAsList != null)
            {
                var items = new List<SqlExpr>();
                foreach (SqlBaseExpression expr in inExpression.RightOperandAsList)
                    items.Add(Translate(expr) ?? throw MissedOperand(expr, "Unknown expression"));
                return new SqlIn(left, new SqlValueList(items), negated);
            }
            if (inExpression.RightOperandAsSelect != null)
            {
                AQueryBuilder subquery = Subquery(inExpression.RightOperandAsSelect);
                return negated ? SqlExpr.NotIn(left, subquery) : SqlExpr.In(left, subquery);
            }
            throw new SqlParserException(new SqlError(null, 0, 0, "Right operand missed"));
        }

        protected TableDescriptor FindTableDescriptor(string entityName)
        {
            Type entityType = CodeDomBuilder.EntityByName(entityName);
            if (entityType == null)
                throw new SqlParserException(new SqlError(null, 0, 0, $"Not found entity with name '{entityName}'"));
            return AllEntities.Inst[entityType].TableDescriptor;
        }

        protected DbType GetDbType(Type propType)
        {
            if (propType == typeof(string))
                return DbType.String;
            else if (propType == typeof(Guid))
                return DbType.Guid;
            else if (propType == typeof(bool))
                return DbType.Boolean;
            else if (propType == typeof(int))
                return DbType.Int32;
            else if (propType == typeof(double))
                return DbType.Double;
            else if (propType == typeof(DateTime))
                return DbType.DateTime;
            else
                return DbType.String;
        }
    }
    internal static class MyStringExtensions
    {
        internal static bool Like(this string toSearch, string toFind)
        {
            return new Regex(@"\A" + new Regex(@"\.|\$|\^|\{|\[|\(|\||\)|\*|\+|\?|\\", RegexOptions.None, TimeSpan.FromSeconds(1)).Replace(toFind, ch => @"\" + ch).Replace('_', '.').Replace("%", ".*") + @"\z", RegexOptions.Singleline, TimeSpan.FromSeconds(1)).IsMatch(toSearch);
        }
    }
}
