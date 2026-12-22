using System.Collections.Generic;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// Short ways to build the nodes of the model in the tests and the benchmark, with the type of the node as the result
    /// (CLAUDE/QUERY_MODEL/REVIEW.md, section 3, item 5). The library builds an expression with [c]SqlExpr[/c] or makes the
    /// node itself. The namespace is the one of the model, which these files import anyway.
    /// </summary>
    internal static class SqlFactory
    {
        public static SqlExpr Null => SqlLiteral.Null;
        public static SqlExpr True => SqlLiteral.True;
        public static SqlExpr False => SqlLiteral.False;

        public static SqlColumnRef Column(SqlTableSource source, TableDescriptor.ColumnInfo column) => new SqlColumnRef(source, column);
        public static SqlColumnRef Column(SqlTableSource source, string columnId) => new SqlColumnRef(source, source.Table[columnId]);
        public static SqlOutputRef Output(SqlSource source, SqlResultColumn column) => new SqlOutputRef(source, column);
        public static SqlValue Value(object value, DbType dbType) => new SqlValue(value, dbType);
        public static SqlParam Param(string name, DbType? dbType = null) => new SqlParam(name, dbType);
        public static SqlLiteral Number(object value) => new SqlLiteral(value);
        public static SqlValueList List(IEnumerable<SqlExpr> items) => new SqlValueList(items);
        public static SqlValueList List(params SqlExpr[] items) => new SqlValueList(items);

        public static SqlBinary Compare(SqlExpr left, CmpOp op, SqlExpr right) => SqlBinary.Compare(left, op, right);

        public static SqlBinary Eq(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Eq, left, right);
        public static SqlBinary Neq(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Neq, left, right);
        public static SqlBinary Gt(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Gt, left, right);
        public static SqlBinary Ge(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Ge, left, right);
        public static SqlBinary Ls(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Ls, left, right);
        public static SqlBinary Le(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Le, left, right);
        public static SqlBinary Like(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Like, left, right);
        public static SqlBinary Add(SqlExpr left, SqlExpr right) => new SqlBinary(SqlBinaryOp.Add, left, right);

        public static SqlExpr And(params SqlExpr[] operands) => SqlLogical.Combine(SqlLogicalOp.And, operands);
        public static SqlExpr Or(params SqlExpr[] operands) => SqlLogical.Combine(SqlLogicalOp.Or, operands);
        public static SqlNot Not(SqlExpr operand) => new SqlNot(operand);
        public static SqlIsNull IsNull(SqlExpr operand) => new SqlIsNull(operand);
        public static SqlIsNull NotNull(SqlExpr operand) => new SqlIsNull(operand, true);
        public static SqlIn In(SqlExpr operand, SqlValueList list) => new SqlIn(operand, list);
        public static SqlIn In(SqlExpr operand, SqlQueryStatement query) => new SqlIn(operand, new SqlSubquery(query));
        public static SqlIn NotIn(SqlExpr operand, SqlQueryStatement query) => new SqlIn(operand, new SqlSubquery(query), true);
        public static SqlExists Exists(SqlQueryStatement query) => new SqlExists(new SqlSubquery(query));
        public static SqlSubquery Subquery(SqlQueryStatement query) => new SqlSubquery(query);

        public static SqlAggregate Aggregate(AggFn function, SqlExpr argument = null, bool distinct = false) => new SqlAggregate(function, argument, distinct);
        public static SqlCall Call(SqlFunctionId function, params SqlExpr[] arguments) => new SqlCall(function, arguments);

        public static SqlCase Case(SqlExpr when, SqlExpr then, SqlExpr otherwise) => new SqlCase(new[] { (when, then) }, otherwise);
    }
}
