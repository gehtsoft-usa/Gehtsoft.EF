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
    /// are taken by table today instead of by correlation name (§2.1 item 1), and a qualified join left of an AUTO JOIN
    /// (KNOWN_BUGS.md item 4: the runner adds the ON of a qualified join only when the join is not under an AUTO JOIN,
    /// <c>SelectRunner.ReDiveTableSpecification</c>, so the join has no ON). The expected rows are read through the
    /// entity queries. Skipped until step 4, which fixes both. The tests run alone (a collection without parallelization),
    /// because <see cref="MultiDriverRunnerRun"/> creates the same Northwind tables on the same connections.
    /// </summary>
    [Collection(nameof(ParserRowsDbTests))]
    public sealed class ParserRowsDbTests
    {
        public static IEnumerable<object[]> Connections() => MultiDriverRunnerRun.Connections();

        private const string Step4 = "Phase 7 step 4: the runners of the parser translate the Code DOM into nodes";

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

        [Theory(Skip = Step4)]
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

        [Theory(Skip = Step4)]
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
    }
}
