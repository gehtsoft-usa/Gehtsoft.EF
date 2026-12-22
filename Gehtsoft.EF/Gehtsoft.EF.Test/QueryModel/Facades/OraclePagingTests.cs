using AwesomeAssertions;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>Phase 2, step 6 (behaviour change): Oracle pages with OFFSET / FETCH.</summary>
    public class OraclePagingTests
    {
        private static string Paged(int skip, int limit)
        {
            var builder = new SelectQueryBuilder(new OracleDbLanguageSpecifics(), Products);
            builder.AddToResultset(ProductName);
            builder.AddOrderBy(ProductName);
            builder.Skip = skip;
            builder.Limit = limit;
            builder.PrepareQuery();
            return builder.Query;
        }

        [Fact]
        public void SkipAndLimit() => Paged(10, 5).Should().EndWith(" OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY").And.NotContain("rownum");

        [Fact]
        public void LimitOnly() => Paged(0, 5).Should().EndWith($".{ProductName.Name} FETCH NEXT 5 ROWS ONLY");

        [Fact]
        public void SkipOnly() => Paged(3, 0).Should().EndWith($".{ProductName.Name} OFFSET 3 ROWS");

        [Fact]
        public void NoPaging() => Paged(0, 0).Should().EndWith($".{ProductName.Name}");
    }
}
