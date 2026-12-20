using System.Data;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Catalog;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;
using Gehtsoft.EF.Geo.NetTopologySuite;
using Gehtsoft.EF.Test.Catalog;
using Gehtsoft.EF.Test.Geo;
using Gehtsoft.EF.Test.Utils;
using NetTopologySuite.Geometries;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 8 step 1 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md, decision 5 a): the rows of the geometry expressions of
    /// <see cref="SqlExpressions"/>: a geometry inserted and updated by an expression, and found back by a predicate and
    /// by a distance, on every server engine. SQLite has no geometry without SpatiaLite and is left out, as in the other
    /// geometry acceptance tests.
    /// </summary>
    public class GeometryExpressionRowsDbTests : IClassFixture<GeometryExpressionRowsDbTests.Fixture>
    {
        private static readonly Assembly Asm = typeof(GeometryExpressionRowsDbTests).Assembly;

        public class Fixture : SqlConnectionFixtureBase
        {
        }

        private readonly Fixture mFixture;

        public GeometryExpressionRowsDbTests(Fixture fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Engines() => SqlConnectionSources.SqlConnectionNames("-sqlite");

        [Entity(Scope = "qm8geo", Table = "qm8_geo")]
        public class Qm8Geo
        {
            [EntityProperty(Field = "id", AutoId = true)]
            public int ID { get; set; }

            [GeometryEntityProperty(Field = "shape", Subtype = GeometrySubtype.Point)]
            public byte[] Shape { get; set; }
        }

        private static void DropTable(SqlDbConnection connection)
        {
            if (connection.DoesObjectExist("qm8_geo", null, "table"))
                using (var q = connection.GetDropEntityQuery<Qm8Geo>())
                    q.Execute();
        }

        private static void SkipIfGeometryUnsupported(SqlDbConnection connection, string connectionName)
        {
            string driver = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver;
            if (driver == "npgsql")
            {
                using var q = connection.GetQuery(
                    "SELECT COALESCE((SELECT 'yes' FROM pg_type WHERE typname = 'geometry' LIMIT 1), 'no')", true);
                q.ExecuteReader();
                string present = q.ReadNext() ? q.GetValue<object>(0)?.ToString() : null;
                if (present != "yes")
                    Assert.Skip("PostGIS is not installed in this database (run 'CREATE EXTENSION postgis;').");
            }
        }

        private static SqlExpr FromWkb(string parameter, int srid)
            => SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter(parameter), srid: srid);

        private static void Insert(SqlDbConnection connection, TableDescriptor table, TableDescriptor.ColumnInfo shape, Geometry value)
        {
            var builder = connection.GetInsertQueryBuilder(table);
            builder.ReturnAutoincrement = false;
            builder.SetColumnValue(shape.Name, FromWkb("shape", shape.Geometry.Srid));
            using var query = connection.GetQuery(builder);
            query.BindGeometryParam("shape", value);
            query.ExecuteNoData();
        }

        private static int CountIntersecting(SqlDbConnection connection, TableDescriptor table, TableDescriptor.ColumnInfo shape, Geometry other)
        {
            var builder = connection.GetSelectQueryBuilder(table);
            builder.AddToResultset(AggFn.Count);
            builder.Where.And().Expression(SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Intersects,
                builder.Column(shape), FromWkb("p", shape.Geometry.Srid)));
            using var query = connection.GetQuery(builder);
            query.BindGeometryParam("p", other);
            query.ExecuteReader();
            return query.ReadNext() ? query.GetValue<int>(0) : 0;
        }

        // the rows at no distance from the geometry; a distance of zero is zero whether the engine measures planar or geodetic
        private static int CountAtNoDistance(SqlDbConnection connection, TableDescriptor table, TableDescriptor.ColumnInfo shape, Geometry other)
        {
            var builder = connection.GetSelectQueryBuilder(table);
            builder.AddToResultset(AggFn.Count);
            builder.Where.And().Expression(SqlExpressions.Geometry(SqlGeoFunctionId.Distance,
                builder.Column(shape), FromWkb("p", shape.Geometry.Srid))).Le().Value(0.0, DbType.Double);
            using var query = connection.GetQuery(builder);
            query.BindGeometryParam("p", other);
            query.ExecuteReader();
            return query.ReadNext() ? query.GetValue<int>(0) : 0;
        }

        [Theory]
        [MemberData(nameof(Engines))]
        public void AGeometry_InsertedAndUpdatedByAnExpression_IsFoundByAPredicateAndADistance(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            SkipIfGeometryUnsupported(connection, connectionName);
            DropTable(connection);
            CatalogTestSupport.ResetCatalog(connection, Asm);
            try
            {
                new CatalogEntityController(typeof(Qm8Geo), "qm8geo").CreateTables(connection, "1.0.0");
                TableDescriptor table = AllEntities.Inst[typeof(Qm8Geo)].TableDescriptor;
                TableDescriptor.ColumnInfo shape = GeometryRoundTripSupport.ColumnByName(table, "shape");

                // valid latitude and longitude: MySQL 8 checks them for SRID 4326
                int srid = shape.Geometry.Srid;
                var a = new Point(0, 0) { SRID = srid };
                var b = new Point(10, 20) { SRID = srid };
                var c = new Point(30, 40) { SRID = srid };
                var d = new Point(50, 60) { SRID = srid };
                Insert(connection, table, shape, a);
                Insert(connection, table, shape, b);
                Insert(connection, table, shape, c);

                CountIntersecting(connection, table, shape, b).Should().Be(1);
                CountAtNoDistance(connection, table, shape, b).Should().Be(1);

                // the row at A moves to D
                var update = connection.GetUpdateQueryBuilder(table);
                update.AddUpdateColumn(shape, FromWkb("shape", srid));
                update.Where.And().Expression(SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Intersects,
                    update.Column(shape), FromWkb("old", srid)));
                using (var query = connection.GetQuery(update))
                {
                    query.BindGeometryParam("shape", d);
                    query.BindGeometryParam("old", a);
                    query.ExecuteNoData();
                }

                CountIntersecting(connection, table, shape, a).Should().Be(0);
                CountIntersecting(connection, table, shape, d).Should().Be(1);
                CountAtNoDistance(connection, table, shape, d).Should().Be(1);
                GeometryRoundTripSupport.CountAll(connection, table).Should().Be(3);
            }
            finally
            {
                DropTable(connection);
            }
        }
    }
}
