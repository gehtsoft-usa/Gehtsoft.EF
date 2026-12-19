using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Test.QueryModel.DynamicProps;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>
    /// Phase 6 step 3 (decision 3): a statement that holds a LINQ expression is marked, and the generator normalises its
    /// booleans: a condition where a value is expected is a CASE on a dialect without a boolean value (the dummy
    /// connection speaks the standard dialect, which has none). A statement without a LINQ expression pays nothing.
    /// </summary>
    public sealed class LinqBooleanNormalisationTests
    {
        private static SelectEntitiesQueryBase Items(SqlDbConnection connection)
        {
            var query = connection.GetSelectEntitiesQueryBase<QmlItem>();
            query.AddToResultset(nameof(QmlItem.Id));
            return query;
        }

        private static string Text(EntityQuery query)
        {
            query.PrepareQuery();
            return query.Query.CommandText;
        }

        [Fact]
        public void AConditionInTheResultset_IsACase()
        {
            using var connection = new DummySqlConnection();
            using var query = Items(connection);
            query.SelectBuilder.NormalizesBooleans.Should().BeFalse();

            query.AddToResultset<QmlItem, bool>(e => e.Amount > 5, "big");

            query.SelectBuilder.NormalizesBooleans.Should().BeTrue();
            Text(query).Should().MatchRegex(@"CASE WHEN \S+\.amount > @\S+ THEN @\S+ ELSE @\S+ END AS big");
        }

        [Fact]
        public void TheMark_IsWhatNormalises()
        {
            using var connection = new DummySqlConnection();
            using var query = Items(connection);
            query.AddToResultset<QmlItem, bool>(e => e.Amount > 5, "big");

            query.SelectBuilder.NormalizesBooleans = false;

            string text = Text(query);
            text.Should().MatchRegex(@"\.amount > @\S+ AS big").And.NotContain("CASE");
        }

        [Fact]
        public void AStatementWithoutALinqExpression_IsNotMarked()
        {
            using var connection = new DummySqlConnection();
            using var query = Items(connection);
            query.Where.Property(nameof(QmlItem.Amount)).Gt(5);
            query.AddOrderBy(nameof(QmlItem.Name));

            Text(query);

            query.SelectBuilder.NormalizesBooleans.Should().BeFalse();
        }

        [Fact]
        public void TheMark_OutlivesTheLoweringOfADynamicProperty()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(nameof(QmdpOwner.Id));

            query.AddToResultset<QmdpOwner, bool>(o => o.DynamicProperties.Get<int>("size") > 3, "big");

            string text = Text(query);
            text.Should().Contain("LEFT JOIN").And.Contain("CASE WHEN");
        }

        [Fact]
        public void AConditionAsTheNewValueOfAColumn_IsACase()
        {
            using var connection = new DummySqlConnection();
            using var update = connection.GetMultiUpdateEntityQuery<QmlItem>();
            update.AddUpdateColumn<QmlItem, bool>(nameof(QmlItem.Active), e => e.Amount > 5);

            Text(update).Should().Contain("CASE WHEN");
        }

        [Fact]
        public void ACondition_StaysACondition()
        {
            using var connection = new DummySqlConnection();
            using var query = Items(connection);
            query.Where.Expression<QmlItem>(e => e.Active && e.Amount > 5);

            string text = Text(query);
            text.Should().MatchRegex(@"WHERE \S+\.active = @\S+ AND \S+\.amount > @\S+$").And.NotContain("CASE");
        }
    }
}
