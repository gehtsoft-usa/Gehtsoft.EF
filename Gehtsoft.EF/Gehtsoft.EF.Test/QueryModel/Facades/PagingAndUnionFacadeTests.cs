using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 2, step 5: the paging of MSSQL is the dialect generator's, and the union builder builds a union of the parts'
    /// statements.
    /// </summary>
    public class PagingAndUnionFacadeTests
    {
        [Fact]
        public void Mssql_PagingWithoutAnOrder_IsOrderedByTheKey_AndTheBuilderIsNotChanged()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products);
            builder.AddToResultset(ProductName);
            builder.Skip = 10;
            builder.Limit = 5;
            builder.PrepareQuery();

            string alias = builder.SourceName(0);
            builder.Query.Should().EndWith($" ORDER BY {alias}.{Products.PrimaryKey.Name} OFFSET 10 ROW FETCH NEXT 5 ROWS ONLY");
            builder.HasOrderBy.Should().BeFalse("the builder's own ORDER BY is not changed any more");
            builder.Limit.Should().Be(5);
        }

        [Fact]
        public void Mssql_PagingOfGroups_IsOrderedByTheFirstGroup()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products);
            builder.AddToResultset(ProductCategory);
            builder.AddToResultset(AggFn.Sum, Price, "s");
            builder.AddGroupBy(ProductCategory);
            builder.Skip = 3;
            builder.PrepareQuery();
            builder.Query.Should().EndWith($" ORDER BY {builder.SourceName(0)}.{ProductCategory.Name} OFFSET 3 ROW");
        }

        [Fact]
        public void Mssql_AggregatesOnly_AreNotPaged()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products);
            builder.AddToResultset(AggFn.Count);
            builder.Limit = 1;
            builder.PrepareQuery();
            builder.Query.Should().NotContain("OFFSET").And.NotContain("ORDER BY");
            builder.Limit.Should().Be(1, "the builder is not changed any more");
        }

        [Fact]
        public void Mssql_AnExplicitOrder_IsKept()
        {
            var builder = new SelectQueryBuilder(new MssqlDbLanguageSpecifics(), Products);
            builder.AddToResultset(ProductName);
            builder.AddOrderBy(ProductName, SortDir.Desc);
            builder.Limit = 2;
            builder.PrepareQuery();
            builder.Query.Should().EndWith($" ORDER BY {builder.SourceName(0)}.{ProductName.Name} DESC OFFSET 0 ROW FETCH NEXT 2 ROWS ONLY");
        }

        [Fact]
        public void Union_OfTheParts_OrderedByAColumnOfTheFirst()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder a = connection.GetSelectQueryBuilder(Products);
            a.AddToResultset(ProductName, "n");
            SelectQueryBuilder b = connection.GetSelectQueryBuilder(Categories);
            b.AddToResultset(CategoryName, "n");

            UnionQueryBuilder union = connection.GetUnionQueryBuilder(a);
            union.AddQuery(b, false);
            union.AddOrderBy(union.QueryTableDescriptor[0], SortDir.Desc);
            union.PrepareQuery();
            a.PrepareQuery();
            b.PrepareQuery();
            union.Query.Should().Be($"{a.Query} UNION ALL {b.Query.Replace("entity0", "entity1")} ORDER BY n DESC",
                "the parts are one command: the table of the second part takes the next name (Phase 9 step 3)");
        }

        [Fact]
        public void Union_OfOneQuery_Throws()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder a = connection.GetSelectQueryBuilder(Products);
            a.AddToResultset(ProductName, "n");
            UnionQueryBuilder union = connection.GetUnionQueryBuilder(a);
            Action prepare = () => union.PrepareQuery();
            prepare.Should().Throw<InvalidOperationException>();
        }
    }
}
