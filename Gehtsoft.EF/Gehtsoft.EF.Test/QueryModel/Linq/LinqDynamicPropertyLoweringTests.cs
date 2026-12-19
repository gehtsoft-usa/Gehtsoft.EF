using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Test.QueryModel.DynamicProps;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

using Vt = Gehtsoft.EF.Db.SqlDb.EntityQueries.DynamicPropertyValueType;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>
    /// Phase 6 step 2 (decision 4): a dynamic property read by a LINQ expression is the reference the fluent API makes,
    /// lowered by the generator in the same way: a comparison with a value in the WHERE is a subquery, any other read is
    /// a join, and an update or a delete takes the subquery.
    /// </summary>
    public sealed class LinqDynamicPropertyLoweringTests
    {
        private static SelectEntitiesQueryBase Owners(SqlDbConnection connection)
        {
            var query = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(nameof(QmdpOwner.Id));
            return query;
        }

        private static string Text(SelectEntitiesQueryBase query)
        {
            query.PrepareQuery();
            return QueryNames.Resolve(query.Query.CommandText);
        }

        [Fact]
        public void TheLinqCompiler_MakesTheReferenceOfTheFluentApi()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);

            SqlExpr node = new ExpressionCompiler(query).Value<QmdpOwner, string>(o => o.DynamicProperties.Get<string>("color"));

            var reference = node.Should().BeOfType<SqlDynamicPropertyRef>().Subject;
            reference.NameValue.Value.Should().Be("color");
            reference.ValueType.Should().Be(Vt.String);
            query.SelectBuilder.NeedsLowering.Should().BeTrue();
        }

        [Fact]
        public void AComparisonInTheWhere_IsLowered_AsTheFluentOne()
        {
            using var connection = new DummySqlConnection();
            using var linq = Owners(connection);
            linq.Where.Expression<QmdpOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
            linq.AddOrderBy<QmdpOwner>(o => o.DynamicProperties.Get<int>("size"));

            using var fluent = Owners(connection);
            fluent.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            fluent.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);

            string text = Text(linq);
            text.Should().Be(Text(fluent));
            text.Should().Contain("IN (SELECT").And.Contain("LEFT JOIN");
        }

        [Fact]
        public void ABoolProperty_AsACondition_IsComparedWithTrue_StoredAsItsNumber()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);

            SqlExpr condition = new ExpressionCompiler(query).Condition((System.Linq.Expressions.Expression<System.Func<QmdpOwner, bool>>)(o => o.DynamicProperties.Get<bool>("active")));

            var comparison = condition.Should().BeOfType<SqlBinary>().Subject;
            comparison.Op.Should().Be(SqlBinaryOp.Eq);
            comparison.Left.Should().BeOfType<SqlDynamicPropertyRef>();
            comparison.Right.Should().BeOfType<SqlValue>().Which.Value.Should().Be(DynamicPropertiesValueMapper.Encode(true).Value);
        }

        [Fact]
        public void InAMultiUpdateAndAMultiDelete_AComparison_IsASubqueryOnTheTarget()
        {
            using var connection = new DummySqlConnection();

            using var update = connection.GetMultiUpdateEntityQuery<QmdpOwner>();
            update.AddUpdateColumn(nameof(QmdpOwner.Name), "z");
            update.Where.Expression<QmdpOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
            update.PrepareQuery();
            update.Query.CommandText.Should().Contain("IN (SELECT");

            using var delete = connection.GetMultiDeleteEntityQuery<QmdpOwner>();
            delete.Where.Expression<QmdpOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
            delete.PrepareQuery();
            delete.Query.CommandText.Should().Contain("IN (SELECT");
        }

        [Fact]
        public void TheValuesOfAComparison_AreTakenWhenTheExpressionIsCompiled()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            int size = 3;

            SqlExpr condition = new ExpressionCompiler(query).Condition((System.Linq.Expressions.Expression<System.Func<QmdpOwner, bool>>)(o => o.DynamicProperties.Get<int>("size") > size));
            size = 10;

            SqlWalk.Expressions(condition).OfType<SqlValue>().Single().Value.Should().Be(3);
            size.Should().Be(10);
        }
    }
}
