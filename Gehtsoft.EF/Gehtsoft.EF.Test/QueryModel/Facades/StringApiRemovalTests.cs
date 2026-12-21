using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 9 step 2 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md): without the string API the builders take only what
    /// they can make a node of; what they took as text before is refused when it is given.
    /// </summary>
    public class StringApiRemovalTests
    {
        [Fact]
        public void AParameter_NeedsAName()
        {
            using var connection = new DummySqlConnection();
            // a new query each time: a condition left without its side would throw when the next one is added
            ConditionBuilder Where() => connection.GetSelectQueryBuilder(Products).Where;
            ((Action)(() => Where().Property(Price).Eq().Parameter(""))).Should().Throw<ArgumentException>();
            ((Action)(() => Where().Property(Price).In().Parameters())).Should().Throw<ArgumentException>();
            ((Action)(() => Where().Property(Price).In().Parameters("a", ""))).Should().Throw<ArgumentException>();
            ((Action)(() => Where().Property(Price).In().Parameters(null))).Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public void ASubquery_IsABuilderWithAStatement()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            var delete = connection.GetDeleteQueryBuilder(Categories);
            ((Action)(() => select.Where.Property(ProductCategory).In().Query(delete))).Should().Throw<ArgumentException>();

            var update = connection.GetUpdateQueryBuilder(Products);
            ((Action)(() => update.AddUpdateColumnSubquery(ProductCategory, delete))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void AComparison_ThatMissesASide_Throws()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            select.Where.Property(Price).Eq();
            ((Action)(() => select.PrepareQuery())).Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void AColumn_OfATableNotInTheQuery_Throws()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            ((Action)(() => select.Where.Property(CategoryName).Eq().Parameter("n")))
                .Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.NoTableInQuery);

            var update = connection.GetUpdateQueryBuilder(Products);
            ((Action)(() => update.Where.Property(CategoryName).Eq().Parameter("n")))
                .Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.NoTableInQuery);
        }

        [Fact]
        public void AnAggregateWithoutAnArgument_IsOnlyCount()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            ((Action)(() => select.AddToResultset(AggFn.Sum, "s"))).Should().Throw<ArgumentException>();
            select.AddToResultset(AggFn.Count, "c");
            select.PrepareQuery();
            select.Query.Should().Contain("COUNT(*)");
        }

        [Fact]
        public void TheDescriptorOfAQuery_IsNotATable()
        {
            using var connection = new DummySqlConnection();
            var inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(Price);
            var outer = connection.GetSelectQueryBuilder(Categories);
            ((Action)(() => outer.AddTable(inner.QueryTableDescriptor, false))).Should().Throw<ArgumentException>();
            inner.QueryTableDescriptor.Name.Should().StartWith("(query result ");
        }

        [Fact]
        public void AReference_IsOneTheBuilderMade()
        {
            using var connection = new DummySqlConnection();
            ConditionBuilder Where() => connection.GetSelectQueryBuilder(Products).Where;
            ((Action)(() => Where().Property(Price).Eq().Reference(new ForeignReference())))
                .Should().Throw<ArgumentException>();
            ((Action)(() => Where().Property(Price).Eq().Reference(null)))
                .Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public void AColumnOfAnotherQuery_IsAReferenceToItsSource()
        {
            using var connection = new DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Categories);
            var inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(ProductName);
            inner.Where.Property(ProductCategory).Eq().Property(CategoryId, outer.Entities[0]);

            var binary = (SqlBinary)inner.BuildStatement(false).Where;
            binary.Right.Should().Be(outer.Column(CategoryId), "the correlated column refers to the source of the outer query");
        }

        private sealed class ForeignReference : IInQueryFieldReference
        {
        }
    }
}
