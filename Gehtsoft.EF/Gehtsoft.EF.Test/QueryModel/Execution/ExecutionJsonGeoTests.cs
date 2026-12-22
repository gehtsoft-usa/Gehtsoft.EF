using System;
using System.Data;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;
using Gehtsoft.EF.Test.Utils;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Execution.ExecutionSupport;

namespace Gehtsoft.EF.Test.QueryModel.Execution
{
    [Entity(Scope = "qm1_geo", Table = "qm1_geo")]
    public class Qm1Geo
    {
        [EntityProperty(Field = "id", AutoId = true)]
        public int Id { get; set; }

        [EntityProperty(Size = 16)]
        public string Name { get; set; }

        [GeometryEntityProperty(Field = "shape", Subtype = GeometrySubtype.Point)]
        public byte[] Shape { get; set; }
    }

    /// <summary>Phase 1, step 7: JSON and geometry expressions on the engines that support them.</summary>
    public sealed class ExecutionJsonGeoTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public ExecutionJsonGeoTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static readonly (int Age, string City)[] gPeople = { (25, "Boston"), (40, "Denver"), (33, "Austin") };

        [Theory]
        [MemberData(nameof(Connections))]
        public void JsonValues(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            if (!connection.GetLanguageSpecifics().SupportsJson)
                Assert.Skip("The engine has no JSON columns in the library.");
            Drop(connection);
            try
            {
                using (var q = connection.GetCreateEntityQuery<Qm1Json>())
                    q.Execute();
                foreach (var (age, city) in gPeople)
                    using (var insert = connection.GetInsertEntityQuery<Qm1Json>())
                        insert.Execute(new Qm1Json { Data = new Qm1Payload { Age = age, City = city } });

                TableDescriptor table = AllEntities.Get<Qm1Json>().TableDescriptor;
                var source = new SqlTableSource(table);
                SqlExpr data = SqlFactory.Column(source, table[nameof(Qm1Json.Data)]);
                var select = new SqlSelect(source) { Where = SqlFactory.Gt(new SqlJsonValue(data, "$.Age", DbType.Int32), SqlFactory.Value(30, DbType.Int32)) };
                select.Columns.Add(new SqlResultColumn(new SqlJsonValue(data, "$.City", DbType.String), "city"));
                select.OrderBy.Add(new SqlOrderItem(new SqlJsonValue(data, "$.City", DbType.String)));

                Rows(connection, select, new[] { typeof(string) }).Select(r => (string)r[0])
                    .Should().Equal(gPeople.Where(p => p.Age > 30).Select(p => p.City).OrderBy(c => c, StringComparer.Ordinal));
            }
            finally
            {
                Drop(connection);
            }
        }

        // Little-endian WKB of a 2-D point.
        private static byte[] Point(double x, double y)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write((byte)1);
            writer.Write(1u);
            writer.Write(x);
            writer.Write(y);
            writer.Flush();
            return stream.ToArray();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void GeometryFunctionsAndPredicates(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            string driver = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver;
            if (!connection.GetLanguageSpecifics().SupportsGeometry || driver == "sqlite")
                Assert.Skip("Geometry on SQLite needs SpatiaLite on its own connection; covered by the render tests.");
            if (driver == "npgsql")
            {
                using var check = connection.GetQuery("SELECT 1 FROM pg_type WHERE typname = 'geometry'", true);
                check.ExecuteReader();
                if (!check.ReadNext())
                    Assert.Skip("PostGIS is not installed in this database.");
            }

            DropGeo(connection);
            try
            {
                using (var q = connection.GetCreateEntityQuery<Qm1Geo>())
                    q.Execute();
                var points = new[] { ("p1", 1.0, 2.0), ("p2", 5.0, 5.0), ("p3", 1.0, 2.0) };
                foreach (var (name, x, y) in points)
                    using (var insert = connection.GetInsertEntityQuery<Qm1Geo>())
                        insert.Execute(new Qm1Geo { Name = name, Shape = Point(x, y) });

                TableDescriptor table = AllEntities.Get<Qm1Geo>().TableDescriptor;
                TableDescriptor.ColumnInfo shapeColumn = table[nameof(Qm1Geo.Shape)];
                var source = new SqlTableSource(table);
                SqlExpr shape = SqlFactory.Column(source, shapeColumn);
                SqlExpr probe = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: SqlFactory.Value(Point(1, 2), DbType.Binary), srid: shapeColumn.Geometry.Srid);

                var select = new SqlSelect(source) { Where = new SqlGeoPredicate(SqlGeoPredicateId.Intersects, shape, probe) };
                select.Columns.Add(new SqlResultColumn(SqlFactory.Column(source, table[nameof(Qm1Geo.Name)])));
                select.Columns.Add(new SqlResultColumn(new SqlGeoFunction(SqlGeoFunctionId.X, shape), "x"));
                select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(source, table[nameof(Qm1Geo.Name)])));

                var rows = Rows(connection, select, new[] { typeof(string), typeof(double) });
                rows.Select(r => ((string)r[0], (double)r[1])).Should().Equal(("p1", 1.0), ("p3", 1.0));
            }
            finally
            {
                DropGeo(connection);
            }
        }

        private static void DropGeo(SqlDbConnection connection)
        {
            if (connection.DoesObjectExist("qm1_geo", null, "table"))
                using (var q = connection.GetDropEntityQuery<Qm1Geo>())
                    q.Execute();
        }
    }
}
