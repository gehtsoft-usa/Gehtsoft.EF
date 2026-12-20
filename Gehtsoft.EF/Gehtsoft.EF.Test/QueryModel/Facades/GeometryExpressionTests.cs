using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities.Geometry;
using Gehtsoft.EF.QueryModel.Tools;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 8 step 1 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md, decision 5 a): the geometry expressions of
    /// <see cref="SqlExpressions"/>. The value of a geometry column set by an expression is pinned on the dummy dialect,
    /// as GeometryValueWrapTest pins the old text form; the predicate and the function of a condition are compared on
    /// every dialect with the old condition verbs, while both exist.
    /// </summary>
    public class GeometryExpressionTests
    {
        public static TheoryData<string> Dialects() => new TheoryData<string> { "mssql", "mysql8", "mariadb", "oracle", "postgres", "sqlite" };

        private static SqlDbLanguageSpecifics Specifics(string dialect)
        {
            switch (dialect)
            {
                case "mssql": return new MssqlDbLanguageSpecifics();
                case "mysql8": return new MySql8LanguageSpecifics();
                case "mariadb": return new MariaDbLanguageSpecifics();
                case "oracle": return new OracleDbLanguageSpecifics();
                case "postgres": return new PostgresDbLanguageSpecifics();
                case "sqlite": return new SqliteDbLanguageSpecifics();
                default: throw new ArgumentException(dialect, nameof(dialect));
            }
        }

        private static TableDescriptor GeoTable()
            => new TableDescriptor("geo_rt", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true },
                new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String, Size = 64 },
                new TableDescriptor.ColumnInfo
                {
                    Name = "shape", DbType = DbType.Binary, Nullable = true,
                    Geometry = new GeometryColumnMetadata(typeof(byte[]), 4326, GeometrySubtype.Point, false, false, true, Array.Empty<SpatialIndexDefinition>()),
                },
            });

        private static DummySqlConnection GeoConnection()
        {
            var connection = new DummySqlConnection();
            connection.DummyDbSpecifics.SupportsGeometrySpec = true;
            return connection;
        }

        private static void ShouldBeEquivalent(string oldText, string newText)
        {
            SqlEquivalence.Equivalent(oldText, newText).Should().BeTrue($"\nold: {oldText}\nnew: {newText}\n{SqlEquivalence.Canonical(oldText)}\n{SqlEquivalence.Canonical(newText)}");
        }

        // ---- the value of a geometry column ----

        [Fact]
        public void TheValueOfAnInsert_IsTheGeometryOfTheExpression_NotWrappedAgain()
        {
            using var connection = GeoConnection();
            var insert = connection.GetInsertQueryBuilder(GeoTable());
            insert.IncludeOnly("shape");
            insert.SetColumnValue("shape", SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter("shape"), srid: 9999));
            insert.PrepareQuery();
            insert.Query.Should().Be("INSERT INTO geo_rt ( shape) VALUES (ST_GeomFromWKB(@shape, 9999) ) ");
        }

        [Fact]
        public void TheValueOfAnUpdate_IsTheGeometryOfTheExpression_NotWrappedAgain()
        {
            using var connection = GeoConnection();
            var table = GeoTable();
            var update = connection.GetUpdateQueryBuilder(table);
            update.AddUpdateColumn(table["shape"], SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter("shape"), srid: 9999));
            update.PrepareQuery();
            update.Query.Should().Be("UPDATE geo_rt SET shape=ST_GeomFromWKB(@shape, 9999)");
        }

        // ---- a condition ----

        [Theory]
        [MemberData(nameof(Dialects))]
        public void APredicate_IsTheOneOfTheOldVerb(string dialect)
        {
            var specifics = Specifics(dialect);
            var table = GeoTable();

            var oldSelect = new SelectQueryBuilder(specifics, table);
            oldSelect.AddToResultset(table["name"]);
            oldSelect.Where.And().GeoPredicate(SqlGeoPredicateId.DWithin, table["shape"], "area", 2.5);
            oldSelect.PrepareQuery();

            var newSelect = new SelectQueryBuilder(specifics, table);
            newSelect.AddToResultset(table["name"]);
            newSelect.Where.And().Expression(SqlExpressions.GeometryPredicate(SqlGeoPredicateId.DWithin,
                newSelect.Column(table["shape"]),
                SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter("area"), srid: 4326),
                distance: 2.5));
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AFunctionOfTwoGeometries_IsTheOneOfTheOldVerb(string dialect)
        {
            var specifics = Specifics(dialect);
            var table = GeoTable();

            var oldSelect = new SelectQueryBuilder(specifics, table);
            oldSelect.AddToResultset(table["name"]);
            oldSelect.Where.And().GeoScalar(SqlGeoFunctionId.Distance, table["shape"], "point", 0.5).Ls().Parameter("limit");
            oldSelect.PrepareQuery();

            var newSelect = new SelectQueryBuilder(specifics, table);
            newSelect.AddToResultset(table["name"]);
            newSelect.Where.And().Expression(SqlExpressions.Geometry(SqlGeoFunctionId.Distance,
                newSelect.Column(table["shape"]),
                SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter("point"), srid: 4326),
                tolerance: 0.5)).Ls().Parameter("limit");
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AFunctionOfOneGeometry_IsTheOneOfTheOldVerb(string dialect)
        {
            var specifics = Specifics(dialect);
            var table = GeoTable();

            var oldSelect = new SelectQueryBuilder(specifics, table);
            oldSelect.AddToResultset(table["name"]);
            oldSelect.Where.And().GeoScalar(SqlGeoFunctionId.Area, table["shape"]).Gt().Parameter("least");
            oldSelect.PrepareQuery();

            var newSelect = new SelectQueryBuilder(specifics, table);
            newSelect.AddToResultset(table["name"]);
            newSelect.Where.And().Expression(SqlExpressions.Geometry(SqlGeoFunctionId.Area, newSelect.Column(table["shape"]))).Gt().Parameter("least");
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
        }

        // ---- the operands ----

        [Fact]
        public void TheOperandsOfAFunction_AreChecked()
        {
            SqlExpr g = SqlExpressions.Parameter("g");

            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.Area, null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.Distance, g))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.Area, g, g))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, g, g))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.Area, g, srid: 4326))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, g, tolerance: 1))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.Geometry(SqlGeoFunctionId.Area, g, tolerance: -1))).Should().Throw<ArgumentOutOfRangeException>();

            SqlExpressions.Geometry(SqlGeoFunctionId.Distance, g, g, tolerance: 0.5).Should().NotBeNull();
            SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, g, srid: 4326).Should().NotBeNull();
        }

        [Fact]
        public void TheOperandsOfAPredicate_AreChecked()
        {
            SqlExpr g = SqlExpressions.Parameter("g");

            ((Action)(() => SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Intersects, null, g))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Intersects, g, null))).Should().Throw<ArgumentNullException>();
            ((Action)(() => SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Intersects, g, g, distance: 1))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpressions.GeometryPredicate(SqlGeoPredicateId.DWithin, g, g, distance: -1))).Should().Throw<ArgumentOutOfRangeException>();
            ((Action)(() => SqlExpressions.GeometryPredicate(SqlGeoPredicateId.Within, g, g, tolerance: -1))).Should().Throw<ArgumentOutOfRangeException>();

            SqlExpressions.GeometryPredicate(SqlGeoPredicateId.DWithin, g, g, distance: 3).IsCondition.Should().BeTrue();
        }
    }
}
