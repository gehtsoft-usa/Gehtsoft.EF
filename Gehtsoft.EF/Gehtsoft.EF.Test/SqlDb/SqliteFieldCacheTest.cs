using AwesomeAssertions;
using Gehtsoft.EF.Db.SqliteDb;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// The field lookup caches (case-sensitive and case-insensitive) must follow the current resultset.
    /// The case-insensitive cache used to survive the switch to the next resultset, so the binders read
    /// the columns of the previous resultset when the new one had the same number of columns.
    /// </summary>
    public class SqliteFieldCacheTest
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Field_FollowsNextResultset(bool ignoreCase)
        {
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            using var query = connection.GetQuery("select 1 as a, 2 as b; select 3 as b, 4 as c");
            query.ExecuteReader();

            query.Field("a", ignoreCase).Index.Should().Be(0);
            query.Field("b", ignoreCase).Index.Should().Be(1);

            query.NextReaderResult().Should().BeTrue();

            query.Field("a", ignoreCase).Should().BeNull();
            query.Field("b", ignoreCase).Index.Should().Be(0);
            query.Field("c", ignoreCase).Index.Should().Be(1);
        }
    }
}
