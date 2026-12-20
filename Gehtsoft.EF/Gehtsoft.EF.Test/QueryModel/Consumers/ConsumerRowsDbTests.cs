using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityGenericAccessor;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.OData;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.FTS;
using Gehtsoft.EF.Test.Legacy;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// The safety net of Phase 7 step 0 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md): the rows of OData, FTS and the
    /// generic accessor on every connection, for what the phase moves (§2.1). The tests skipped here are enabled by the
    /// step their reason names.
    ///
    /// Goods: a (price 1.5, active, made 2020-01-02, kind x), b'c (price 2.5, not active, made 2021-03-04, kind y),
    /// c (price 10, active, made 2022-05-06, no kind), a good with no name (price 0.5, not active, made 2023-01-01).
    /// Codes: X1 (one), X2 (two).
    /// </summary>
    public sealed class ConsumerRowsDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private const string Step3 = "Phase 7 step 3: OData translates into nodes";

        private readonly SqlConnectionFixtureBase mFixture;

        public ConsumerRowsDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static readonly Lazy<EdmModelBuilder> gModel = new(() =>
        {
            EntityFinder.EntityTypeInfo[] entities = EntityFinder.FindEntities(new Assembly[] { typeof(Qm7Good).Assembly }, "qm7", false);
            var builder = new EdmModelBuilder();
            builder.Build(entities, "qm7");
            return builder;
        });

        private sealed class Seeded : IDisposable
        {
            public SqlDbConnection Connection { get; }
            public List<Qm7Good> Goods { get; } = new();

            public Seeded(SqlDbConnection connection)
            {
                Connection = connection;
                Drop(connection);
                using (var query = connection.GetCreateEntityQuery<Qm7Kind>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<Qm7Good>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<Qm7Code>())
                    query.Execute();

                var x = Insert(new Qm7Kind { Title = "x" });
                var y = Insert(new Qm7Kind { Title = "y" });
                Goods.Add(Insert(new Qm7Good { Name = "a", Price = 1.5, Active = true, Made = new DateTime(2020, 1, 2), Kind = x }));
                Goods.Add(Insert(new Qm7Good { Name = "b'c", Price = 2.5, Active = false, Made = new DateTime(2021, 3, 4), Kind = y }));
                Goods.Add(Insert(new Qm7Good { Name = "c", Price = 10, Active = true, Made = new DateTime(2022, 5, 6) }));
                Goods.Add(Insert(new Qm7Good { Name = null, Price = 0.5, Active = false, Made = new DateTime(2023, 1, 1) }));
                Insert(new Qm7Code { Code = "X1", Title = "one" });
                Insert(new Qm7Code { Code = "X2", Title = "two" });
            }

            private T Insert<T>(T entity)
            {
                using (var query = Connection.GetInsertEntityQuery<T>())
                    query.Execute(entity);
                return entity;
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<Qm7Code>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<Qm7Good>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<Qm7Kind>())
                    query.Execute();
            }

            public void Dispose() => Drop(Connection);
        }

        private static object Select(SqlDbConnection connection, string uri)
        {
            object result = new ODataProcessor(new ExistingConnectionFactory(connection), gModel.Value, "").SelectData(new Uri(uri, UriKind.Relative));
            if (result is IDictionary<string, object> dictionary && dictionary.TryGetValue("odata.error", out object error))
                throw new InvalidOperationException("OData returned an error: " + System.Text.Json.JsonSerializer.Serialize(error));
            return result;
        }

        // on Oracle OData names a property by the column as the server returns it (NAME) and leaves a null a DBNull, a
        // defect of its own found at step 0 (reported to NG), not what these tests check; elsewhere the name is exact
        private static object Property(SqlDbConnection connection, IDictionary<string, object> record, string name)
        {
            object value = connection.ConnectionType == UniversalSqlDbFactory.ORACLE
                ? record.First(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value
                : record[name];
            return value is DBNull ? null : value;
        }

        private static List<string> Names(SqlDbConnection connection, string filter)
        {
            var result = (IDictionary<string, object>)Select(connection, "/Qm7Good?$filter=" + filter);
            return ((IEnumerable<object>)result["value"])
                .Select(row => Property(connection, (IDictionary<string, object>)row, "Name") as string ?? "(null)")
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
        }

        // ---- OData ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void ODataInOfStrings_SelectsTheRowsOfTheList(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            Names(s.Connection, "Name in ('a','b''c')").Should().Equal("a", "b'c");
        }

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void ODataInOfDates_SelectsTheRowsOfTheList(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            Names(s.Connection, "Made in (2020-01-02,2021-03-04)").Should().Equal("a", "b'c");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ODataBareBoolean_IsACondition(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            // the column is pasted as the condition today, which SQL Server and Oracle refuse
            if (connection.ConnectionType == UniversalSqlDbFactory.MSSQL || connection.ConnectionType == UniversalSqlDbFactory.ORACLE)
                Assert.Skip(Step3);
            using var s = new Seeded(connection);
            Names(s.Connection, "Active").Should().Equal("a", "c");
            Names(s.Connection, "not Active").Should().Equal("(null)", "b'c");
        }

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void ODataNullConstant_IsANullCheck(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            Names(s.Connection, "Name eq null").Should().Equal("(null)");
            Names(s.Connection, "Name ne null").Should().Equal("a", "b'c", "c");
        }

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void ODataStringKey_SelectsTheRecord(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var record = (IDictionary<string, object>)Select(s.Connection, "/Qm7Code('X2')");
            Property(s.Connection, record, "Title").Should().Be("two");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ODataCountTrue_CountsTheFilteredRowsOfAllPages(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            // ODataProcessor runs the count while the reader of the page is still open, which only SQLite allows, and casts
            // the count to long, which fails for the decimal of Oracle: found at step 0, fixed by step 3 (decision 9)
            if (s.Connection.ConnectionType != UniversalSqlDbFactory.SQLITE)
                Assert.Skip(Step3);
            var result = (IDictionary<string, object>)Select(s.Connection, "/Qm7Good?$filter=Price gt 1&$orderby=Id&$top=1&$skip=1&$count=true");
            Convert.ToInt64(result["odata.count"]).Should().Be(3);
            ((IEnumerable<object>)result["value"]).Should().HaveCount(1);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ODataRemoveRecord_RemovesTheRecordOfTheKey(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            new ODataProcessor(new ExistingConnectionFactory(s.Connection), gModel.Value, "").RemoveRecord("Qm7Good", s.Goods[1].Id);
            Names(s.Connection, "Price gt 0").Should().Equal("(null)", "a", "c");
        }

        // ---- FTS ----

        private sealed class Indexed : IDisposable
        {
            public Seeded Data { get; }

            public Indexed(SqlDbConnection connection)
            {
                Data = new Seeded(connection);
                connection.FtsDropTables();
                connection.FtsCreateTables();
                connection.FtsSetObjectText("good", Data.Goods[0].Id.ToString(), "alpha beta");
                connection.FtsSetObjectText("good", Data.Goods[1].Id.ToString(), "beta gamma");
                connection.FtsSetObjectText("good", Data.Goods[2].Id.ToString(), "gamma");
                connection.FtsSetObjectText("code", "X1", "alpha");
                connection.FtsSetObjectText("code", "X2", "beta");
            }

            public void Dispose()
            {
                Data.Connection.FtsDropTables();
                Data.Dispose();
            }
        }

        private static List<string> SearchGoods(SqlDbConnection connection, string text, FtsQueryExtension.QueryType type)
        {
            using var query = connection.GetSelectEntitiesQuery<Qm7Good>();
            query.Where.AddFtsSearch(text, type, "good");
            return query.ReadAll<List<Qm7Good>, Qm7Good>().Select(g => g.Name ?? "(null)").OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void FtsSearch_FindsTheObjectsOfTheWords(string connectionName)
        {
            using var s = new Indexed(mFixture.GetInstance(connectionName));
            var c = s.Data.Connection;

            c.FtsCountObjects("beta").Should().Be(3);
            c.FtsCountObjects("beta", false, new[] { "good" }).Should().Be(2);
            c.FtsCountObjects("alpha beta", true, new[] { "good", "code" }).Should().Be(1);
            c.FtsCountObjects("gam%", false, null).Should().Be(2);
            c.FtsGetObjects("gamma", false, new[] { "good" }).Select(o => o.ObjectID).OrderBy(i => i, StringComparer.Ordinal)
                .Should().Equal(new[] { s.Data.Goods[1].Id.ToString(), s.Data.Goods[2].Id.ToString() }.OrderBy(i => i, StringComparer.Ordinal));

            SearchGoods(c, "alpha gamma", FtsQueryExtension.QueryType.AnyWordInclude).Should().Equal("a", "b'c", "c");
            SearchGoods(c, "beta gamma", FtsQueryExtension.QueryType.AllWordsInclude).Should().Equal("b'c");
            SearchGoods(c, "alpha", FtsQueryExtension.QueryType.AnyWordExclude).Should().Equal("(null)", "b'c", "c");
            SearchGoods(c, "beta gamma", FtsQueryExtension.QueryType.AllWordsExclude).Should().Equal("(null)", "a", "c");

            using var codes = c.GetSelectEntitiesQuery<Qm7Code>();
            codes.Where.AddFtsSearch("alpha", FtsQueryExtension.QueryType.AnyWordInclude, "code");
            codes.ReadAll<List<Qm7Code>, Qm7Code>().Select(code => code.Code).Should().Equal("X1");
        }

        private static List<string> Words(SqlDbConnection connection) =>
            connection.FtsGetWords(null, 0, 0).Select(w => w.Word.ToUpperInvariant()).OrderBy(w => w, StringComparer.Ordinal).ToList();

        [Theory]
        [MemberData(nameof(Connections))]
        public void FtsCleanup_DeletesTheWordsNoObjectRefersTo(string connectionName)
        {
            // Phase 7 step 2: one DELETE ... WHERE NOT EXISTS on every dialect (MySQL had a delete per word)
            using var s = new Indexed(mFixture.GetInstance(connectionName));
            var c = s.Data.Connection;
            Words(c).Should().Equal("ALPHA", "BETA", "GAMMA");

            c.FtsCleanupWords();
            Words(c).Should().Equal("ALPHA", "BETA", "GAMMA");

            c.FtsDeleteObject("good", s.Data.Goods[0].Id.ToString());
            c.FtsDeleteObject("code", "X1");
            c.FtsCleanupWords();
            Words(c).Should().Equal("BETA", "GAMMA");

            c.FtsDeleteObject("good", s.Data.Goods[1].Id.ToString());
            c.FtsDeleteObject("good", s.Data.Goods[2].Id.ToString());
            c.FtsDeleteObject("code", "X2");
            c.FtsCleanupWords();
            Words(c).Should().BeEmpty();
        }

        // ---- the generic accessor ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void AccessorDeleteMultiple_DeletesTheAggregatesOfTheFilteredRecords(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            var controller = new CreateEntityControllerInternal(typeof(AggregatesTests), "legacyAggregatesTest");
            controller.DropTables(connection);
            controller.CreateTables(connection);
            try
            {
                var accessor = new GenericEntityAccessorWithAggregates<AggregatesTests.AggregatingEntity, int>(connection, new[] { typeof(AggregatesTests.AggregatedEntity1), typeof(AggregatesTests.AggregatedEntity2) });
                foreach (string name in new[] { "agg1", "agg2", "agg3" })
                {
                    var container = new AggregatesTests.AggregatingEntity { Name = name };
                    accessor.Save(container);
                    using (var query = connection.GetInsertEntityQuery<AggregatesTests.AggregatedEntity1>())
                        query.Execute(new AggregatesTests.AggregatedEntity1 { Container = container, Name = name + "-1" });
                    using (var query = connection.GetInsertEntityQuery<AggregatesTests.AggregatedEntity2>())
                        query.Execute(new AggregatesTests.AggregatedEntity2 { Container = container, Name = name + "-2" });
                }

                accessor.DeleteMultiple(new AggregatesTests.AggregatingEntityFilter { Name = "agg2" }).Should().Be(1);
                accessor.DeleteMultiple(new AggregatesTests.AggregatingEntityFilter { NotName = "agg1" }).Should().Be(1);

                List<string> Names<T>(Func<T, string> name) where T : class
                {
                    using var query = connection.GetSelectEntitiesQuery<T>();
                    return query.ReadAll<List<T>, T>().Select(name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                }

                Names<AggregatesTests.AggregatingEntity>(e => e.Name).Should().Equal("agg1");
                Names<AggregatesTests.AggregatedEntity1>(e => e.Name).Should().Equal("agg1-1");
                Names<AggregatesTests.AggregatedEntity2>(e => e.Name).Should().Equal("agg1-2");
            }
            finally
            {
                controller.DropTables(connection);
            }
        }
    }
}
