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
    /// Phase 4 gate (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): every member of <see cref="SqlExpr"/> writes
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
            Where((id, _) => SqlExpr.Ls(id, SqlExpr.Number(1))).Should().Contain(".id < 1");
            Where((id, _) => SqlExpr.Le(id, SqlExpr.Number(1))).Should().Contain(".id <= 1");
            Where((_, name) => SqlExpr.Like(name, SqlExpr.Parameter("p"))).Should().Contain(".name LIKE @p");
            Where((_, name) => SqlExpr.IsNull(name)).Should().Contain(".name IS NULL");
            Where((_, name) => SqlExpr.Eq(name, SqlExpr.Null)).Should().Contain(".name = NULL");
        }

        [Fact]
        public void TheNumbers_AreWrittenAsLiterals()
        {
            Column((_, _) => SqlExpr.Number(5000000000L)).Should().Contain("5000000000 AS x");
            Column((_, _) => SqlExpr.Number(1.5)).Should().Contain("1.5 AS x");
            Column((_, _) => SqlExpr.Number(2.25m)).Should().Contain("2.25 AS x");
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void ANumberSqlCannotWrite_IsRejected(double value)
        {
            ((Action)(() => SqlExpr.Number(value))).Should().Throw<ArgumentException>().WithParameterName("value");
        }

        [Fact]
        public void AViewOverASelectWithAParameter_IsRejected()
        {
            using var connection = new DummySqlConnection();

            var withValue = Inner(connection);
            withValue.Where.Add(LogOp.And, SqlExpr.Eq(withValue.Column(Other[nameof(QmxaOther.Id)]), SqlExpr.Value(1, DbType.Int32)));
            ((Action)(() => connection.GetCreateViewBuilder("v", withValue).PrepareQuery()))
                .Should().Throw<InvalidOperationException>().WithMessage("*view v*parameter*");

            var withName = Inner(connection);
            withName.Where.Property(Other[nameof(QmxaOther.Id)]).Eq().Parameter("mine");
            ((Action)(() => connection.GetCreateViewBuilder("v", withName).PrepareQuery()))
                .Should().Throw<InvalidOperationException>().WithMessage("*view v*mine*");

            var withNumber = Inner(connection);
            withNumber.Where.Add(LogOp.And, SqlExpr.Eq(withNumber.Column(Other[nameof(QmxaOther.Id)]), SqlExpr.Number(1)));
            var view = connection.GetCreateViewBuilder("v", withNumber);
            view.PrepareQuery();
            view.Query.Should().StartWith("CREATE VIEW v AS SELECT ").And.EndWith(".id = 1");
        }

        [Fact]
        public void TheArithmetic_AndTheFunctions_WriteTheirOperator()
        {
            Column((id, _) => SqlExpr.Divide(id, SqlExpr.Number(2))).Should().Contain(".id / 2 AS x");
            Column((id, _) => SqlExpr.Subtract(id, SqlExpr.Number(2))).Should().Contain(".id - 2 AS x");
            Column((id, _) => SqlExpr.Multiply(id, SqlExpr.Number(2))).Should().Contain(".id * 2 AS x");
            Column((_, name) => SqlExpr.Concat(name, name)).Should().MatchRegex(@"\.name \|\| \S+\.name AS x");
            Column((_, name) => SqlExpr.Function(SqlFunctionId.Upper, name)).Should().Contain("UPPER(");
            Column((id, _) => SqlExpr.Aggregate(AggFn.Max, id, true)).Should().Contain("MAX(DISTINCT ");
            Column((_, _) => SqlExpr.Count()).Should().Contain("COUNT(*) AS x");
        }

        [Fact]
        public void TheLogic_CombinesConditions()
        {
            Where((id, name) => SqlExpr.Or(SqlExpr.IsNull(name), SqlExpr.Gt(id, SqlExpr.Number(3))))
                .Should().Contain(" OR ");
            Where((id, _) => SqlExpr.NotIn(id, SqlExpr.Number(1), SqlExpr.Number(2)))
                .Should().Contain(".id NOT IN (1, 2)");
            Column((id, name) => SqlExpr.Case(new[] { (SqlExpr.IsNull(name), id) }, SqlExpr.Number(0)))
                .Should().Contain("CASE WHEN ").And.Contain(" ELSE 0 END AS x");
        }

        [Fact]
        public void TheSubqueries_EmbedTheBuilder()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
            select.Where.Add(LogOp.And, SqlExpr.NotIn(id, Inner(connection)));
            select.Where.Add(LogOp.And, SqlExpr.NotExists(Inner(connection)));
            select.AddToResultset(SqlExpr.Subquery(Inner(connection)), "s");
            select.PrepareQuery();

            select.Query.Should().Contain(".id NOT IN (SELECT ");
            select.Query.Should().Contain("NOT EXISTS (SELECT ");
            select.Query.Should().MatchRegex(@"\(SELECT [^()]*qmxa_other[^()]*\) AS s");
        }

        [Fact]
        public void TheChecks_RejectMissingArguments()
        {
            using var connection = new DummySqlConnection();
            SqlExpr one = SqlExpr.Number(1);
            ((Action)(() => SqlExpr.Parameter(null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpr.Function(SqlFunctionId.Upper, null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpr.Case((IEnumerable<(SqlExpr, SqlExpr)>)null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpr.In(one, (SqlExpr[])null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpr.And(null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpr.Or())).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Exists(null))).Should().Throw<ArgumentNullException>();
        }
    }
}
