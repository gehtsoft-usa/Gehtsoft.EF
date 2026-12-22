using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Xunit;

#pragma warning disable xUnit1042 // object[]-based MemberData source (connection rows) is intentional

namespace Gehtsoft.EF.Db.SqlDb.Sql.Test.QueryModel.Rows
{
    [CollectionDefinition(nameof(ParserRowsDbTests), DisableParallelization = true)]
    public sealed class ParserRowsDbTestsCollection
    {
    }

    /// <summary>
    /// The safety net of Phase 7 step 0 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md): the rows of what the phase changes
    /// in the SQL parser, on every enabled connection (as <see cref="MultiDriverRunnerRun"/>): a self-join, whose fields
    /// were taken by table instead of by correlation name before step 4 (§2.1 item 1), and a qualified join left of an
    /// AUTO JOIN (KNOWN_BUGS.md item 4: the runner added the ON of a qualified join only when the join was not under an
    /// AUTO JOIN, so the join had no ON; step 4 translates FROM in one pass). The expected rows are read through the
    /// entity queries. The tests run alone (a collection without parallelization),
    /// because <see cref="MultiDriverRunnerRun"/> creates the same Northwind tables on the same connections.
    /// </summary>
    [Collection(nameof(ParserRowsDbTests))]
    public sealed class ParserRowsDbTests
    {
        public static IEnumerable<object[]> Connections() => MultiDriverRunnerRun.Connections();

        private static async Task<(SqlDbConnection Connection, ISqlDbConnectionFactory Factory)> Open(string name, string driver, string connectionString)
        {
            ISqlDbConnectionFactory factory;
            SqlDbConnection connection;
            try
            {
                factory = new SqlDbUniversalConnectionFactory(driver, connectionString);
                connection = factory.GetConnection();
            }
            catch (Exception e)
            {
                Assert.Skip($"connection '{name}' ({driver}) is not reachable: {e.Message}");
                return default;
            }
            await new Snapshot().CreateAsync(connection, 3);
            return (connection, factory);
        }

        private static SqlCodeDomEnvironment Environment(SqlDbConnection connection)
        {
            EntityFinder.EntityTypeInfo[] entities = EntityFinder.FindEntities(new[] { typeof(Snapshot).Assembly }, "northwind", false);
            var domBuilder = new SqlCodeDomBuilder();
            domBuilder.Build(entities, "entities");
            return domBuilder.NewEnvironment(connection);
        }

        private static List<T> All<T>(SqlDbConnection connection) where T : class
        {
            using var query = connection.GetSelectEntitiesQuery<T>();
            return query.ReadAll<List<T>, T>();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task ASelfJoin_ReadsEachSideByItsCorrelationName(string name, string driver, string connectionString)
        {
            var (connection, factory) = await Open(name, driver, connectionString);
            try
            {
                var employees = All<Employee>(connection);
                var byId = employees.ToDictionary(e => e.EmployeeID);
                var expected = employees
                    .Where(e => e.ReportsTo != null)
                    .Select(e => e.LastName + " > " + byId[e.ReportsTo.EmployeeID].LastName)
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToList();
                expected.Should().NotBeEmpty();

                dynamic result = Environment(connection).Parse("test",
                    "SELECT e.LastName, m.LastName AS Manager FROM Employee AS e INNER JOIN Employee AS m ON e.ReportsTo = m.EmployeeID")(null);
                var actual = new List<string>();
                foreach (dynamic row in result)
                {
                    var record = (IDictionary<string, object>)row;
                    actual.Add((string)record["LastName"] + " > " + (string)record["Manager"]);
                }
                actual.OrderBy(s => s, StringComparer.Ordinal).Should().Equal(expected);
            }
            finally
            {
                if (factory.NeedDispose)
                    connection.Dispose();
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task AQualifiedJoinLeftOfAnAutoJoin_Runs(string name, string driver, string connectionString)
        {
            var (connection, factory) = await Open(name, driver, connectionString);
            try
            {
                var orders = All<Order>(connection).ToDictionary(o => o.OrderID);
                int expected = All<OrderDetail>(connection).Count(d => orders[d.Order.OrderID].Customer != null);
                expected.Should().BePositive();

                dynamic result = Environment(connection).Parse("test",
                    "SELECT OrderDetail.Quantity FROM OrderDetail INNER JOIN Order ON OrderDetail.Order = Order.OrderID AUTO JOIN Customer")(null);
                ((int)result.Count).Should().Be(expected);
            }
            finally
            {
                if (factory.NeedDispose)
                    connection.Dispose();
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task ABareBooleanField_IsACondition(string name, string driver, string connectionString)
        {
            // a boolean field alone where a condition is expected is field = true (decision 2 of the plan): SQL Server
            // and Oracle take no bare column as a condition
            var (connection, factory) = await Open(name, driver, connectionString);
            try
            {
                var products = All<Product>(connection);
                int discontinued = products.Count(p => p.Discontinued);

                dynamic result = Environment(connection).Parse("test", "SELECT ProductName FROM Product WHERE Discontinued")(null);
                ((int)result.Count).Should().Be(discontinued);
                result = Environment(connection).Parse("test", "SELECT ProductName FROM Product WHERE NOT Discontinued AND ProductID > 0")(null);
                ((int)result.Count).Should().Be(products.Count - discontinued);
            }
            finally
            {
                if (factory.NeedDispose)
                    connection.Dispose();
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task AConditionAsAValue_IsCompared(string name, string driver, string connectionString)
        {
            // a condition where a value is expected is a CASE on SQL Server and Oracle, which have no boolean value
            // (decision 2 of the plan: the statements of the parser normalize booleans)
            var (connection, factory) = await Open(name, driver, connectionString);
            try
            {
                var products = All<Product>(connection);
                int same = products.Count(p => p.Discontinued == (p.UnitPrice > 10.0));

                dynamic result = Environment(connection).Parse("test", "SELECT ProductName FROM Product WHERE Discontinued = (UnitPrice > 10.0)")(null);
                ((int)result.Count).Should().Be(same);

                result = Environment(connection).Parse("test", "SELECT COUNT(*) AS Cnt FROM Product WHERE (UnitPrice > 10.0) = TRUE")(null);
                Convert.ToInt32(((IDictionary<string, object>)result[0])["Cnt"]).Should().Be(products.Count(p => p.UnitPrice > 10.0));
            }
            finally
            {
                if (factory.NeedDispose)
                    connection.Dispose();
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task AnAliasOfAnExpressionWithAValue_IsUsedInWhere(string name, string driver, string connectionString)
        {
            // an alias of the select list is the node of its item, so the value in it is bound once and referred to
            // twice (step 4; the old text translated the alias again into a second value)
            var (connection, factory) = await Open(name, driver, connectionString);
            try
            {
                var products = All<Product>(connection);
                var expected = products.Where(p => p.UnitPrice + 7 > 50.0).Select(p => p.UnitPrice + 7).OrderBy(q => q).ToList();

                dynamic result = Environment(connection).Parse("test", "SELECT UnitPrice + 7 AS Q FROM Product WHERE Q > 50.0 ORDER BY UnitPrice")(null);
                var read = new List<double>();
                foreach (IDictionary<string, object> row in result)
                    read.Add(Convert.ToDouble(row["Q"]));
                read.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering().Using<double>(c => c.Subject.Should().BeApproximately(c.Expectation, 1e-6)).WhenTypeIs<double>());
                expected.Should().NotBeEmpty();
            }
            finally
            {
                if (factory.NeedDispose)
                    connection.Dispose();
            }
        }
    }
}
