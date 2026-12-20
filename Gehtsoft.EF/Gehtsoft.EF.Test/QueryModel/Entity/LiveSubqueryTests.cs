using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>
    /// Phase 4 step 4 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): a subquery is the statement of the inner query,
    /// built when it is embedded, not its text; its values travel inside it.
    /// </summary>
    public class LiveSubqueryShapeTests
    {
        private static TableDescriptor Owner => AllEntities.Get<QmmvOwner>().TableDescriptor;

        [Fact]
        public void AConditionOverASelect_NestsItsStatement()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder outer = connection.GetSelectQueryBuilder(Owner);
            SelectQueryBuilder inner = connection.GetSelectQueryBuilder(Owner);
            inner.AddToResultset(Owner.PrimaryKey);
            outer.Where.Property(Owner.PrimaryKey).In().Query(inner);

            var predicate = outer.Where.Expression.Should().BeOfType<SqlIn>().Subject;
            predicate.Right.Should().BeOfType<SqlSubquery>().Which.Query.Should().BeOfType<SqlSelect>();
        }

        [Fact]
        public void ExistsOverASelect_IsAnExistsNode()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder outer = connection.GetSelectQueryBuilder(Owner);
            SelectQueryBuilder inner = connection.GetSelectQueryBuilder(Owner);
            inner.AddToResultset(Owner.PrimaryKey);
            outer.Where.NotExists().Query(inner);

            outer.Where.Expression.Should().BeOfType<SqlExists>().Which.Negated.Should().BeTrue();
            outer.PrepareQuery();
            outer.Query.Should().Contain("WHERE NOT EXISTS (SELECT ");
        }

        [Fact]
        public void ASelectInTheResultset_IsASubqueryColumn()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder outer = connection.GetSelectQueryBuilder(Owner);
            SelectQueryBuilder inner = connection.GetSelectQueryBuilder(Owner);
            inner.AddToResultset(AggFn.Count);
            outer.AddToResultset(inner, System.Data.DbType.Int32, "cnt");

            outer.ResultColumn(0).Node.Should().BeOfType<SqlSubquery>();
            connection.GetLanguageSpecifics().Generator.ExpressionText(outer.ResultColumn(0).Node).Should().StartWith("(SELECT COUNT(*) AS ").And.EndWith(")");
            outer.PrepareQuery();
            outer.Query.Should().StartWith("SELECT (SELECT COUNT(*) AS ");
        }

        [Fact]
        public void Mysql8_ASetSubqueryOverTheTarget_ReadsItThroughADerivedTable()
        {
            foreach ((SqlDbLanguageSpecifics specifics, bool wrapped) in new (SqlDbLanguageSpecifics, bool)[] { (new MySql8LanguageSpecifics(), true), (new MariaDbLanguageSpecifics(), false) })
            {
                var inner = new SelectQueryBuilder(specifics, Owner);
                inner.AddToResultset(AggFn.Max, Owner[nameof(QmmvOwner.Name)]);
                var update = new UpdateQueryBuilder(specifics, Owner);
                update.AddUpdateColumnSubquery(Owner[nameof(QmmvOwner.Name)], inner);
                update.PrepareQuery();

                update.Query.Contains("FROM (SELECT * FROM qmmv_owner) AS ").Should().Be(wrapped, specifics.GetType().Name);
            }
        }

        [Fact]
        public void AnEntitySubquery_CarriesItsValues_IntoTheOuterCommand()
        {
            using var connection = new DummySqlConnection();
            using var outer = connection.GetSelectEntitiesQuery<QmmvOwner>();
            using var inner = connection.GetSelectEntitiesQueryBase<QmmvOwner>();
            inner.AddToResultset(nameof(QmmvOwner.Id));
            inner.Where.Property(nameof(QmmvOwner.Name)).Eq("x");
            outer.Where.Property(nameof(QmmvOwner.Id)).In(inner);
            outer.PrepareQuery();

            CompiledCommand command = outer.EntityQueryBuilder.QueryBuilder.Compiled;
            CompiledParameter value = command.Parameters.Single(p => p.HasValue);
            value.Value.Should().Be("x");
            command.Text.Should().Contain(value.Name);
            outer.GetParamValue<string>(value.Name).Should().Be("x");
        }
    }

    /// <summary>
    /// Phase 4 step 4: an entity subquery whose condition reads a dynamic property (parameters bound on the inner query by
    /// name until Phase 5) and a regular value (a value of the statement) runs on every connection.
    /// </summary>
    public sealed class LiveSubqueryDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public LiveSubqueryDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static void Insert(SqlDbConnection connection, string name, string color)
        {
            var owner = new QmmvOwner { Name = name };
            owner.InitializeDynamicProperties().Set("color", color);
            using (var query = connection.GetInsertEntityQuery<QmmvOwner>())
                query.Execute(owner);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntitySubquery_WithADynamicPropertyCondition(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmmvOwner>())
                query.Execute();
            try
            {
                Insert(connection, "a", "red");
                Insert(connection, "b", "red");
                Insert(connection, "c", "blue");

                using (var inner = connection.GetSelectEntitiesQueryBase<QmmvOwner>())
                using (var outer = connection.GetSelectEntitiesQuery<QmmvOwner>())
                {
                    inner.AddToResultset(nameof(QmmvOwner.Id));
                    inner.Where.DynamicPropertyOf<QmmvOwner>("color").Eq("red");
                    inner.Where.And().Property(nameof(QmmvOwner.Name)).Neq("b");

                    outer.Where.Property(nameof(QmmvOwner.Id)).In(inner);
                    outer.ReadAll<QmmvOwner>().Select(o => o.Name).Should().BeEquivalentTo(new[] { "a" });
                }
            }
            finally
            {
                using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                    query.Execute();
            }
        }
    }
}
