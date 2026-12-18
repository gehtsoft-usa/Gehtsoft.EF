using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.PublicApi
{
    /// <summary>
    /// Phase 4 step 7 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): a reference to a table that is neither in the query
    /// nor in a query that encloses it throws when the query is compiled, instead of reaching the server as an unknown
    /// alias.
    /// </summary>
    public class OutOfScopeReferenceTests
    {
        private static TableDescriptor Row => AllEntities.Get(typeof(QmxaRow)).TableDescriptor;
        private static TableDescriptor Other => AllEntities.Get(typeof(QmxaOther)).TableDescriptor;

        [Fact]
        public void AReferenceToATableOfAnotherQuery_Throws()
        {
            using var connection = new DummySqlConnection();
            var stranger = connection.GetSelectQueryBuilder(Other);
            var select = connection.GetSelectQueryBuilder(Row);
            select.Where.Add(LogOp.And, SqlExpressions.Eq(select.Column(Row[nameof(QmxaRow.Id)]), stranger.Column(Other[nameof(QmxaOther.Id)])));

            Action prepare = () => select.PrepareQuery();
            prepare.Should().Throw<InvalidOperationException>().WithMessage("*qmxa_other*");
        }

        [Fact]
        public void AReferenceToATableOfAnotherQuery_InTheResultset_Throws()
        {
            using var connection = new DummySqlConnection();
            var stranger = connection.GetSelectQueryBuilder(Other);
            var select = connection.GetSelectQueryBuilder(Row);
            select.AddToResultset(stranger.Column(Other[nameof(QmxaOther.Id)]), "x");

            ((Action)(() => select.PrepareQuery())).Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void ACorrelatedSubquery_CompiledAlone_Throws_AndInItsQuery_DoesNot()
        {
            using var connection = new DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Row);
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.Where.Add(LogOp.And, SqlExpressions.Eq(inner.Column(Other[nameof(QmxaOther.Id)]), outer.Column(Row[nameof(QmxaRow.Id)])));

            ((Action)(() => inner.PrepareQuery())).Should().Throw<InvalidOperationException>("the subquery refers to the row of a query it is not in");

            outer.Where.Add(LogOp.And, SqlExpressions.Exists(inner));
            outer.PrepareQuery();
            outer.Query.Should().Contain("EXISTS (SELECT ");
        }

        [Fact]
        public void ACorrelatedSubquery_EmbeddedInAQueryThatIsNotItsOuter_Throws()
        {
            using var connection = new DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Row);
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.Where.Add(LogOp.And, SqlExpressions.Eq(inner.Column(Other[nameof(QmxaOther.Id)]), outer.Column(Row[nameof(QmxaRow.Id)])));

            var third = connection.GetSelectQueryBuilder(Row);      // the same table, another occurrence
            third.Where.Add(LogOp.And, SqlExpressions.Exists(inner));
            ((Action)(() => third.PrepareQuery())).Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void ACorrelatedSubquery_ByTheStringHelpers_StillChecksItsText()
        {
            using var connection = new DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Row);
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.AddToResultset(Other[nameof(QmxaOther.Id)]);
            inner.Where.Property(Other[nameof(QmxaOther.Id)]).Is(CmpOp.Eq).Expression(outer.Column(Row[nameof(QmxaRow.Id)]));

            // the condition and the resultset embed the statement and check its text without compiling it alone
            outer.Where.Property(Row[nameof(QmxaRow.Id)]).Is(CmpOp.In).Query(inner);
            outer.AddToResultset(inner, System.Data.DbType.Int32, "sub");
            outer.PrepareQuery();
            outer.Query.Should().Contain(" IN (SELECT ");
        }

        [Fact]
        public void ACorrelatedSubquery_AsTheTextOfTheStringHelper_DoesNotThrow()
        {
            using var connection = new DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Row);
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.AddToResultset(Other[nameof(QmxaOther.Id)]);
            inner.Where.Add(LogOp.And, SqlExpressions.Eq(inner.Column(Other[nameof(QmxaOther.Id)]), outer.Column(Row[nameof(QmxaRow.Id)])));

            string text = outer.Where.Query(inner);
            text.Should().StartWith("(SELECT ").And.EndWith(")");
        }

        [Fact]
        public void AnEntitySubquery_CorrelatedToItsOuterQuery_ThrowsWhenRunAlone()
        {
            using var connection = new DummySqlConnection();
            using var outer = connection.GetSelectEntitiesQuery<QmxaRow>();
            using var inner = connection.GetSelectEntitiesQueryBase<QmxaOther>();
            inner.AddToResultset(nameof(QmxaOther.Id));
            inner.Where.Add(LogOp.And, SqlExpressions.Eq(inner.GetReference(nameof(QmxaOther.Id)).Expression, outer.GetReference(nameof(QmxaRow.Id)).Expression));

            ((Action)(() => inner.PrepareQuery())).Should().Throw<InvalidOperationException>();
        }
    }

    [Entity(Table = "qmxs_row")]
    public class QmxsRow
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }

    /// <summary>Phase 4 step 7: what compiles in its query still runs (all connections).</summary>
    public sealed class OutOfScopeReferenceDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public OutOfScopeReferenceDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static TableDescriptor Row => AllEntities.Get(typeof(QmxsRow)).TableDescriptor;

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACorrelatedSubqueryAsAColumn_AndInAnUpdate(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            using (var query = connection.GetDropEntityQuery<QmxsRow>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmxsRow>())
                query.Execute();
            try
            {
                foreach (string name in new[] { "a", "b", "a" })
                    using (var query = connection.GetInsertEntityQuery<QmxsRow>())
                        query.Execute(new QmxsRow { Name = name });

                // the number of rows with the same name, as a column
                var outer = connection.GetSelectQueryBuilder(Row);
                outer.AddToResultset(Row[nameof(QmxsRow.Id)]);
                var inner = connection.GetSelectQueryBuilder(Row);
                inner.AddToResultset(SqlExpressions.Count(), "cnt");
                inner.Where.Add(LogOp.And, SqlExpressions.Eq(inner.Column(Row[nameof(QmxsRow.Name)]), outer.Column(Row[nameof(QmxsRow.Name)])));
                outer.AddToResultset(inner, System.Data.DbType.Int32, "same");
                outer.AddOrderBy(outer.Column(Row[nameof(QmxsRow.Id)]));

                var counts = new List<int>();
                using (var query = connection.GetQuery(outer))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        counts.Add(query.GetValue<int>(1));
                }
                counts.Should().Equal(2, 1, 2);
            }
            finally
            {
                using (var query = connection.GetDropEntityQuery<QmxsRow>())
                    query.Execute();
            }
        }
    }
}
