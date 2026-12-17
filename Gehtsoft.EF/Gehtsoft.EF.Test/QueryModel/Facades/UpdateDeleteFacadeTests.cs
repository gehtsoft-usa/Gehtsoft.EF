using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>Phase 2, step 3: the update and delete builders build statements of the model.</summary>
    public class UpdateDeleteFacadeTests
    {
        [Fact]
        public void Update_SetsParameters_AndQualifiesTheTargetByItsName()
        {
            using var connection = new DummySqlConnection();
            UpdateQueryBuilder builder = connection.GetUpdateQueryBuilder(Products);
            builder.IsFieldsetEmpty.Should().BeTrue();
            builder.AddUpdateColumn(ProductName);
            builder.AddUpdateColumn(Price, "newPrice");
            builder.UpdateById();
            builder.IsFieldsetEmpty.Should().BeFalse();

            builder.PrepareQuery();
            builder.Query.Should().Be($"UPDATE nw_prod SET productName=@productName, unitPrice=@newPrice WHERE nw_prod.{Products.PrimaryKey.Name} = @{Products.PrimaryKey.Name}");
        }

        [Fact]
        public void Update_TextAndSubquery_AreSplicedAsIs()
        {
            using var connection = new DummySqlConnection();
            UpdateQueryBuilder builder = connection.GetUpdateQueryBuilder(Products);
            builder.AddUpdateColumnExpression(Price, "unitPrice * 2");
            SelectQueryBuilder max = connection.GetSelectQueryBuilder(Categories);
            max.AddToResultset(Entities.AggFn.Max, CategoryId);
            builder.AddUpdateColumnSubquery(ProductCategory, max);

            builder.PrepareQuery();
            max.PrepareQuery();
            builder.Query.Should().Be($"UPDATE nw_prod SET unitPrice=unitPrice * 2, categoryID=({max.Query})");
        }

        [Fact]
        public void Delete_WithAndWithoutACondition()
        {
            using var connection = new DummySqlConnection();
            DeleteQueryBuilder all = connection.GetDeleteQueryBuilder(Products);
            all.PrepareQuery();
            all.Query.Should().Be("DELETE FROM nw_prod");

            DeleteQueryBuilder one = connection.GetDeleteQueryBuilder(Products);
            one.DeleteById();
            one.PrepareQuery();
            one.Query.Should().Be($"DELETE FROM nw_prod WHERE nw_prod.{Products.PrimaryKey.Name} = @{Products.PrimaryKey.Name}");
        }
    }
}
