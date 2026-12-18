using System;
using System.Collections.Generic;
using System.Data;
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
    /// Phase 4 step 8 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md, decision 3): a change that would be lost throws. An
    /// entity query sets its command once, so its builders are frozen when it is compiled; a builder embedded in another
    /// query is frozen when it is embedded. A low-level builder used alone recompiles after a change, as before.
    /// </summary>
    public class FreezeTests
    {
        private static TableDescriptor Row => AllEntities.Get(typeof(QmxaRow)).TableDescriptor;
        private static TableDescriptor Other => AllEntities.Get(typeof(QmxaOther)).TableDescriptor;

        private static void ShouldBeLost(Action change) =>
            change.Should().Throw<InvalidOperationException>().WithMessage("*the change would be lost*");

        // ---- entity queries ---------------------------------------------------------------------------------

        [Fact]
        public void AnEntitySelect_AfterItIsCompiled_RejectsAChange()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            query.Where.Property(nameof(QmxaRow.Id)).Gt(0);
            query.PrepareQuery();

            ShouldBeLost(() => query.AddOrderBy(nameof(QmxaRow.Id)));
            ShouldBeLost(() => query.Skip = 5);
            ShouldBeLost(() => query.Limit = 5);
            ShouldBeLost(() => query.Where.Add(LogOp.And, SqlExpressions.IsNull(query.GetReference(nameof(QmxaRow.Name)).Expression)));
        }

        [Fact]
        public void AnEntitySelect_ANewConditionAfterItIsCompiled_ThrowsWhenItStarts()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            query.PrepareQuery();
            // the condition would be pushed only when the query is prepared again; it throws as it starts
            ShouldBeLost(() => query.Where.Property(nameof(QmxaRow.Id)));
            ShouldBeLost(() => query.Where.And());
        }

        [Fact]
        public void AnEntitySelect_PreparedAgainWithoutAChange_DoesNotThrow()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            query.Where.Property(nameof(QmxaRow.Id)).Gt(0);
            query.PrepareQuery();
            string text = query.Builder.Query;
            query.PrepareQuery();
            query.Builder.Query.Should().Be(text);
        }

        [Fact]
        public void AnEntityUpdateAndDelete_AfterTheyAreCompiled_RejectAChange()
        {
            using var connection = new DummySqlConnection();
            using (var update = connection.GetMultiUpdateEntityQuery<QmxaRow>())
            {
                update.AddUpdateColumn(nameof(QmxaRow.Name), SqlExpressions.Value("x", DbType.String));
                update.Where.Property(nameof(QmxaRow.Id)).Eq(1);
                update.PrepareQuery();
                ShouldBeLost(() => update.Where.Add(LogOp.And, SqlExpressions.IsNull(update.GetReference(nameof(QmxaRow.Name)).Expression)));
            }
            using (var delete = connection.GetMultiDeleteEntityQuery<QmxaRow>())
            {
                delete.Where.Property(nameof(QmxaRow.Id)).Eq(1);
                delete.PrepareQuery();
                ShouldBeLost(() => delete.Where.Add(LogOp.And, SqlExpressions.IsNull(delete.GetReference(nameof(QmxaRow.Name)).Expression)));
            }
        }

        [Fact]
        public void AnEntitySubquery_AfterItIsEmbedded_RejectsAChange()
        {
            using var connection = new DummySqlConnection();
            using var outer = connection.GetSelectEntitiesQuery<QmxaRow>();
            using var inner = connection.GetSelectEntitiesQueryBase<QmxaRow>();
            inner.AddToResultset(nameof(QmxaRow.Id));
            outer.Where.Property(nameof(QmxaRow.Id)).In(inner);
            ShouldBeLost(() => inner.Where.Add(LogOp.And, SqlExpressions.IsNull(inner.GetReference(nameof(QmxaRow.Name)).Expression)));
        }

        // ---- low-level builders -------------------------------------------------------------------------------

        [Fact]
        public void ALowLevelBuilderUsedAlone_RecompilesAfterAChange()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Row);
            select.PrepareQuery();
            string before = select.Query;
            select.Where.Property(Row[nameof(QmxaRow.Id)]).Gt().Parameter("p");
            select.Limit = 3;
            select.PrepareQuery();
            select.Query.Should().NotBe(before).And.Contain("@p");
        }

        [Fact]
        public void ABuilderEmbeddedAsACondition_RejectsAChange()
        {
            using var connection = new DummySqlConnection();
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.AddToResultset(Other[nameof(QmxaOther.Id)]);
            var outer = connection.GetSelectQueryBuilder(Row);
            outer.Where.Property(Row[nameof(QmxaRow.Id)]).In().Query(inner);

            ShouldBeLost(() => inner.Where.Property(Other[nameof(QmxaOther.Id)]).Gt().Parameter("p"));
            ShouldBeLost(() => inner.AddToResultset(Other[nameof(QmxaOther.Id)], "again"));
            ShouldBeLost(() => inner.AddOrderBy(Other[nameof(QmxaOther.Id)]));
            ShouldBeLost(() => inner.Limit = 1);
            ShouldBeLost(() => inner.AddTable(Row, false));
        }

        [Fact]
        public void ABuilderEmbeddedByTheFactory_AsAColumn_OrInAnUpdate_RejectsAChange()
        {
            using var connection = new DummySqlConnection();
            var a = connection.GetSelectQueryBuilder(Other);
            a.AddToResultset(Other[nameof(QmxaOther.Id)]);
            SqlExpressions.Exists(a);
            ShouldBeLost(() => a.Where.Add(LogOp.And, SqlExpressions.Gt(a.Column(Other[nameof(QmxaOther.Id)]), SqlExpressions.Number(0))));

            var b = connection.GetSelectQueryBuilder(Other);
            b.AddToResultset(SqlExpressions.Count(), "cnt");
            connection.GetSelectQueryBuilder(Row).AddToResultset(b, DbType.Int32, "sub");
            ShouldBeLost(() => b.AddGroupBy(b.Column(Other[nameof(QmxaOther.Id)])));

            var c = connection.GetSelectQueryBuilder(Other);
            c.AddToResultset(SqlExpressions.Count(), "cnt");
            connection.GetUpdateQueryBuilder(Row).AddUpdateColumnSubquery(Row[nameof(QmxaRow.Name)], c);
            ShouldBeLost(() => c.Distinct = true);
        }

        [Fact]
        public void TheSourceOfAnInsertSelect_AndTheBodyOfAView_RejectAChange_OnceCompiled()
        {
            using var connection = new DummySqlConnection();
            var source = connection.GetSelectQueryBuilder(Row);
            source.AddToResultset(Row[nameof(QmxaRow.Name)]);
            var insert = connection.GetInsertSelectQueryBuilder(Row, source, true);
            source.AddOrderBy(Row[nameof(QmxaRow.Name)]);       // before the insert is compiled: still taken
            insert.PrepareQuery();
            ShouldBeLost(() => source.Where.Property(Row[nameof(QmxaRow.Id)]).Gt().Parameter("p"));

            var body = connection.GetSelectQueryBuilder(Row);
            body.AddToResultset(Row[nameof(QmxaRow.Name)]);
            var view = connection.GetCreateViewBuilder("qmxa_view", body);
            view.PrepareQuery();
            ShouldBeLost(() => body.AddToResultset(Row[nameof(QmxaRow.Id)]));
        }

        [Fact]
        public void AnEmbeddedBuilder_CanBeEmbeddedAgain()
        {
            using var connection = new DummySqlConnection();
            var inner = connection.GetSelectQueryBuilder(Other);
            inner.AddToResultset(Other[nameof(QmxaOther.Id)]);
            var first = connection.GetSelectQueryBuilder(Row);
            first.Where.Property(Row[nameof(QmxaRow.Id)]).In().Query(inner);
            var second = connection.GetSelectQueryBuilder(Row);
            second.Where.Property(Row[nameof(QmxaRow.Id)]).NotIn().Query(inner);
            first.PrepareQuery();
            second.PrepareQuery();
            second.Query.Should().Contain("NOT IN (SELECT ");
        }
    }

    /// <summary>Phase 4 step 8: what is not a change still works after the first run (all connections).</summary>
    public sealed class FreezeDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public FreezeDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntityQuery_RunAgainWithOtherValuesOfItsParameters(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            using (var query = connection.GetDropEntityQuery<QmxfRow>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmxfRow>())
                query.Execute();
            try
            {
                using (var insert = connection.GetInsertEntityQuery<QmxfRow>())
                    foreach (string name in new[] { "a", "b", "c" })
                        insert.Execute(new QmxfRow { Name = name });

                using var select = connection.GetSelectEntitiesQuery<QmxfRow>();
                select.Where.Property(nameof(QmxfRow.Id)).Gt().Parameter("min");
                var counts = new List<int>();
                foreach (int min in new[] { 0, 1, 2 })
                {
                    select.BindParam("min", min);
                    select.Execute();
                    counts.Add(select.ReadAll<QmxfRow>().Count);
                }
                counts.Should().Equal(3, 2, 1);
            }
            finally
            {
                using (var query = connection.GetDropEntityQuery<QmxfRow>())
                    query.Execute();
            }
        }
    }

    [Entity(Table = "qmxf_row")]
    public class QmxfRow
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }
}
