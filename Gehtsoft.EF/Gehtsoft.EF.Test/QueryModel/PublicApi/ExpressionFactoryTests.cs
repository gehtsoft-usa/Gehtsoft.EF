using System;
using System.Collections.Generic;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.PublicApi
{
    /// <summary>
    /// Phase 4 gate (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): every member of <see cref="SqlExpressions"/> writes
    /// what it names, and every argument check of the factory throws. Text on the dummy dialect.
    /// </summary>
    public class ExpressionFactoryTests
    {
        private static TableDescriptor Owner => AllEntities.Get<QmxaRow>().TableDescriptor;
        private static TableDescriptor Other => AllEntities.Get<QmxaOther>().TableDescriptor;

        private static string Where(Func<SqlExpr, SqlExpr, SqlExpr> condition)
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
            SqlExpr name = select.Column(Owner[nameof(QmxaRow.Name)]);
            select.Where.Add(LogOp.And, condition(id, name));
            select.PrepareQuery();
            return select.Query;
        }

        private static string Column(Func<SqlExpr, SqlExpr, SqlExpr> expression)
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
            SqlExpr name = select.Column(Owner[nameof(QmxaRow.Name)]);
            select.AddToResultset(expression(id, name), "x");
            select.PrepareQuery();
            return select.Query;
        }

        private static SelectQueryBuilder Inner(DummySqlConnection connection)
        {
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.AddToResultset(Other[nameof(QmxaOther.Id)]);
            return inner;
        }

        [Fact]
        public void TheComparisons_WriteTheirOperator()
        {
            Where((id, _) => SqlExpressions.Ls(id, SqlExpressions.Number(1))).Should().Contain(".id < 1");
            Where((id, _) => SqlExpressions.Le(id, SqlExpressions.Number(1))).Should().Contain(".id <= 1");
            Where((_, name) => SqlExpressions.Like(name, SqlExpressions.Parameter("p"))).Should().Contain(".name LIKE @p");
            Where((_, name) => SqlExpressions.IsNull(name)).Should().Contain(".name IS NULL");
            Where((_, name) => SqlExpressions.Eq(name, SqlExpressions.Null)).Should().Contain(".name = NULL");
        }

        [Fact]
        public void TheNumbers_AreWrittenAsLiterals()
        {
            Column((_, _) => SqlExpressions.Number(5000000000L)).Should().Contain("5000000000 AS x");
            Column((_, _) => SqlExpressions.Number(1.5)).Should().Contain("1.5 AS x");
            Column((_, _) => SqlExpressions.Number(2.25m)).Should().Contain("2.25 AS x");
        }

        [Fact]
        public void TheArithmetic_AndTheFunctions_WriteTheirOperator()
        {
            Column((id, _) => SqlExpressions.Divide(id, SqlExpressions.Number(2))).Should().Contain(".id / 2 AS x");
            Column((id, _) => SqlExpressions.Subtract(id, SqlExpressions.Number(2))).Should().Contain(".id - 2 AS x");
            Column((id, _) => SqlExpressions.Multiply(id, SqlExpressions.Number(2))).Should().Contain(".id * 2 AS x");
            Column((_, name) => SqlExpressions.Concat(name, name)).Should().MatchRegex(@"\.name \|\| \S+\.name AS x");
            Column((_, name) => SqlExpressions.Function(SqlFunctionId.Upper, name)).Should().Contain("UPPER(");
            Column((id, _) => SqlExpressions.Aggregate(AggFn.Max, id, true)).Should().Contain("MAX(DISTINCT ");
            Column((_, _) => SqlExpressions.Count()).Should().Contain("COUNT(*) AS x");
        }

        [Fact]
        public void TheLogic_CombinesConditions()
        {
            Where((id, name) => SqlExpressions.Or(SqlExpressions.IsNull(name), SqlExpressions.Gt(id, SqlExpressions.Number(3))))
                .Should().Contain(" OR ");
            Where((id, _) => SqlExpressions.NotIn(id, SqlExpressions.Number(1), SqlExpressions.Number(2)))
                .Should().Contain(".id NOT IN (1, 2)");
            Column((id, name) => SqlExpressions.Case(new[] { (SqlExpressions.IsNull(name), id) }, SqlExpressions.Number(0)))
                .Should().Contain("CASE WHEN ").And.Contain(" ELSE 0 END AS x");
        }

        [Fact]
        public void TheSubqueries_EmbedTheBuilder()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
            select.Where.Add(LogOp.And, SqlExpressions.NotIn(id, Inner(connection)));
            select.Where.Add(LogOp.And, SqlExpressions.NotExists(Inner(connection)));
            select.AddToResultset(SqlExpressions.Subquery(Inner(connection)), "s");
            select.PrepareQuery();

            select.Query.Should().Contain(".id NOT IN (SELECT ");
            select.Query.Should().Contain("NOT EXISTS (SELECT ");
            select.Query.Should().MatchRegex(@"\(SELECT [^()]*qmxa_other[^()]*\) AS s");
        }

        [Fact]
        public void TheChecks_RejectMissingArguments()
        {
            using var connection = new DummySqlConnection();
            SqlExpr one = SqlExpressions.Number(1);
            ((Action)(() => SqlExpressions.Parameter(null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.Function(SqlFunctionId.Upper, null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.Case((IEnumerable<(SqlExpr, SqlExpr)>)null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.In(one, (SqlExpr[])null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.And(null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.Or())).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.Exists(null))).Should().Throw<ArgumentNullException>();
        }
    }
}
