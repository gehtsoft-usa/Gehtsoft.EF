using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqliteDb;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// SQLite stores decimals as REAL, so a decimal reads back as a double and must be converted.
    /// The double-to-decimal cast is runtime-dependent (exact binary value on .NET 11+, e.g. 4.56 becomes
    /// 4.5599999999999996092014953319), so these tests pin the round trip: a decimal of up to
    /// 15 significant digits must read back exactly as written. Run them on the newest runtime too
    /// (test-net11.bat) - on .NET 10 the plain cast happens to pass them.
    /// </summary>
    public class SqliteDecimalTest
    {
        public static IEnumerable<object[]> Values() => new[]
        {
            new object[] { 4.56m },
            new object[] { 0.1m },
            new object[] { -4.56m },
            new object[] { 0m },
            new object[] { 1234567890123.45m },
            new object[] { 123456789012345m },
            new object[] { 0.00000000000660938m },
            new object[] { -0.0000042423m },
            new object[] { 99999999999999.9m },
        };

        private static SqlDbConnection Memory()
        {
            var connection = SqliteDbConnectionFactory.CreateMemory();
            using (var q = connection.GetQuery("create table dec(v real)"))
                q.ExecuteNoData();
            return connection;
        }

        private static void Insert(SqlDbConnection connection, decimal? value)
        {
            using var q = connection.GetQuery("insert into dec(v) values(@v)");
            q.BindParam("v", value);
            q.ExecuteNoData();
        }

        [Theory]
        [MemberData(nameof(Values))]
        public void RoundTrip(decimal value)
        {
            using var connection = Memory();
            Insert(connection, value);

            using var q = connection.GetQuery("select v from dec");
            q.ExecuteReader();
            q.ReadNext().Should().BeTrue();

            var read = q.GetValue<decimal>(0);
            read.Should().Be(value);
            // no trailing-zero or long tail artefacts in the text form either
            read.ToString(System.Globalization.CultureInfo.InvariantCulture)
                .Should().Be(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

            q.GetValue<decimal?>(0).Should().Be(value);
        }

        [Fact]
        public void RoundTrip_Null()
        {
            using var connection = Memory();
            Insert(connection, null);

            using var q = connection.GetQuery("select v from dec");
            q.ExecuteReader();
            q.ReadNext().Should().BeTrue();
            q.GetValue<decimal?>(0).Should().BeNull();
            q.GetValue<decimal>(0).Should().Be(0m);
        }

        [Fact]
        public void Aggregate()
        {
            using var connection = Memory();
            Insert(connection, 0.1m);
            Insert(connection, 0.2m);

            // REAL arithmetic gives 0.30000000000000004 and 0.15000000000000002
            using var q = connection.GetQuery("select sum(v), avg(v) from dec");
            q.ExecuteReader();
            q.ReadNext().Should().BeTrue();
            q.GetValue<decimal>(0).Should().Be(0.3m);
            q.GetValue<decimal>(1).Should().Be(0.15m);
        }
    }
}
