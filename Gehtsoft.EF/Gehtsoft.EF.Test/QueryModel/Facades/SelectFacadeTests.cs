using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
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
    /// Phase 2, step 2: the select builder builds a statement of the model that shares its sources, and the text API
    /// (GetAlias, Resultset[i].Expression) names them as before.
    /// </summary>
    public class SelectFacadeTests
    {
        private static SelectQueryBuilder NewSelect(TableDescriptor table)
        {
            using var connection = new DummySqlConnection();
            return connection.GetSelectQueryBuilder(table);
        }

        [Fact]
        public void TheStatement_SharesTheSources_NamedByTheAliases()
        {
            var builder = NewSelect(Products);
            QueryBuilderEntity categories = builder.AddTable(Categories);
            builder.AddToResultset(ProductName);
            builder.AddToResultset(CategoryName, categories, "cn");
            builder.Where.Property(Price).Gt().Parameter("min");

            SqlSelect select = builder.BuildStatement(true);
            select.From.Should().HaveCount(2);
            select.From[0].Source.TransitionalName.Should().Be(builder.Entities[0].Alias);
            select.From[1].Source.Should().BeSameAs(categories.Source);
            select.From[1].JoinType.Should().Be(categories.JoinType);

            select.Columns[0].Expression.Should().BeOfType<SqlColumnRef>().Which.Source.Should().BeSameAs(builder.Entities[0].Source);
            builder.Resultset[0].Expression.Should().Be(builder.GetAlias(ProductName, null), "the text API is unchanged");
            builder.Resultset[1].Expression.Should().Be(builder.GetAlias(CategoryName, categories));

            var where = select.Where.Should().BeOfType<SqlBinary>().Subject;
            where.Left.Should().BeOfType<SqlColumnRef>().Which.Source.Should().BeSameAs(builder.Entities[0].Source);

            builder.PrepareQuery();
            builder.Query.Should().Be(Standard.Compile(builder.BuildStatement(true), SqlCompileOptions.Facade).Text);
            builder.Where.ToString().Should().Be($"{builder.Entities[0].Alias}.{Price.Name} > @min");
        }

        [Fact]
        public void AColumnOfAnotherQuery_StaysText()
        {
            var outer = NewSelect(Categories);
            var inner = NewSelect(Products);
            inner.AddToResultset(ProductName);
            inner.Where.Property(ProductCategory).Eq().Property(CategoryId, outer.Entities[0]);

            var binary = (SqlBinary)inner.BuildStatement(false).Where;
            binary.Left.Should().BeOfType<SqlColumnRef>();
            binary.Right.Should().BeOfType<SqlTransitionalText>().Which.Text.Should().Be($"{outer.Entities[0].Alias}.{CategoryId.Name}");
        }

        [Fact]
        public void Aggregates_AndTheirGeneratedAliases()
        {
            var builder = NewSelect(Products);
            builder.AddToResultset(AggFn.Sum, Price);
            builder.AddToResultset(AggFn.Count);
            builder.AddToResultset(AggFn.Count, ProductName, "n");

            SqlSelect select = builder.BuildStatement(false);
            select.Columns.Select(c => c.Name).Should().Equal("column1", "column2", "n");
            select.Columns[1].Expression.Should().Be(new SqlAggregate(AggFn.Count, null, false));
            select.Columns[2].Expression.Should().BeOfType<SqlAggregate>().Which.Distinct.Should().BeTrue("COUNT of a column counts distinct values, as GetAggFn does");
            builder.Resultset[2].Expression.Should().Be($"COUNT(DISTINCT {builder.Entities[0].Alias}.{ProductName.Name})");
        }

        [Fact]
        public void Distinct_WithoutAResultset_IsDropped_AsBefore()
        {
            var builder = NewSelect(Products);
            builder.Distinct = true;
            builder.BuildStatement(false).Distinct.Should().BeFalse();
            builder.AddToResultset(ProductName);
            builder.BuildStatement(false).Distinct.Should().BeTrue();
        }

        [Fact]
        public void Paging_IsOnlyInTheFullStatement()
        {
            var builder = NewSelect(Products);
            builder.Skip = 10;
            builder.Limit = 5;
            builder.BuildStatement(true).Limit.Should().Be(5);
            builder.BuildStatement(false).Limit.Should().Be(0);
            builder.PrepareSelectQueryCore().ToString().Should().NotContain("LIMIT");
        }

        [Fact]
        public void GroupBy_IsCompletedOnce_WhenTheBuilderIsPreparedAgain()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products);
            builder.AddToResultset(ProductCategory);
            builder.AddToResultset(ProductName);
            builder.AddToResultset(AggFn.Sum, Price, "s");
            builder.AddGroupBy(ProductCategory);

            string alias = builder.Entities[0].Alias;
            builder.PrepareSelectQueryCore().ToString().Should().EndWith($"GROUP BY {alias}.{ProductCategory.Name}, {alias}.{ProductName.Name}");
            builder.PrepareSelectQueryCore().ToString().Should().EndWith($"GROUP BY {alias}.{ProductCategory.Name}, {alias}.{ProductName.Name}");
        }

        [Fact]
        public void TextExpressions_KeepTheirAggregateFlag()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products) { SuppressScalarProtection = true };
            builder.AddToResultset(ProductCategory);
            builder.AddExpressionToResultset("COUNT(*)", DbType.Int32, true, "c");
            builder.AddGroupBy(ProductCategory);
            builder.PrepareSelectQueryCore().ToString().Should().EndWith($"GROUP BY {builder.Entities[0].Alias}.{ProductCategory.Name}");
        }
    }
}
