using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>
    /// What a dialect supports is said by its language specifics (CLAUDE/QUERY_MODEL/REVIEW.md, section 3, item 1). The
    /// first part checks that they say what the generator really does. The second part checks that every place that makes a
    /// JSON or a geometry expression asks them and throws at once, before the query is prepared; its dialect renders
    /// everything and only says that it does not, so a check made by rendering would not pass.
    /// </summary>
    public class DialectCapabilityTests
    {
        // ---- the specifics say what the generator does ----------------------------------------------------------

        private static readonly Dictionary<string, Func<SqlDbLanguageSpecifics>> gDialects = new Dictionary<string, Func<SqlDbLanguageSpecifics>>
        {
            ["mssql"] = () => new MssqlDbLanguageSpecifics(),
            ["mysql8"] = () => new MySql8LanguageSpecifics(),
            ["mariadb"] = () => new MariaDbLanguageSpecifics(),
            ["oracle"] = () => new OracleDbLanguageSpecifics(),
            ["postgres"] = () => new PostgresDbLanguageSpecifics(),
            ["sqlite"] = () => new SqliteDbLanguageSpecifics(),
            ["sql92"] = () => new Sql92LanguageSpecifics(),
            ["dummy"] = () => new DummyDbSpecifics(),
            ["dummy with geometry"] = () => new DummyDbSpecifics { SupportsGeometrySpec = true },
        };

        public static IEnumerable<object[]> Dialects => gDialects.Keys.Select(name => new object[] { name });

        private static bool Renders(SqlDbLanguageSpecifics dialect, SqlExpr expression)
        {
            try
            {
                dialect.Generator.ExpressionText(expression).Should().NotBeNullOrEmpty();
                return true;
            }
            catch (EfSqlException e) when (e.ErrorCode == EfExceptionCode.FeatureNotSupported)
            {
                return false;
            }
        }

        private static SqlExpr Operand(string name) => new SqlParam(name);

        [Theory]
        [MemberData(nameof(Dialects))]
        public void GeometryPredicates_AreSupported_WhenTheGeneratorRendersThem(string name)
        {
            SqlDbLanguageSpecifics dialect = gDialects[name]();
            foreach (SqlGeoPredicateId predicate in Enum.GetValues<SqlGeoPredicateId>())
                dialect.SupportsGeometryPredicate(predicate).Should()
                    .Be(Renders(dialect, new SqlGeoPredicate(predicate, Operand("a"), Operand("b"), 1)), $"{predicate} of {name}");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void GeometryFunctions_AreSupported_WhenTheGeneratorRendersThem(string name)
        {
            SqlDbLanguageSpecifics dialect = gDialects[name]();
            foreach (SqlGeoFunctionId function in Enum.GetValues<SqlGeoFunctionId>())
                dialect.SupportsGeometryFunction(function).Should()
                    .Be(Renders(dialect, new SqlGeoFunction(function, Operand("a"), Operand("b"), Operand("wkb"), 4326)), $"{function} of {name}");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void Json_IsSupported_WhenTheGeneratorRendersIt(string name)
        {
            SqlDbLanguageSpecifics dialect = gDialects[name]();
            dialect.SupportsJson.Should().Be(Renders(dialect, new SqlJsonValue(Operand("a"), "$.x", DbType.Int32)), name);
        }

        [Fact]
        public void Oracle_LacksOnlyCrossesAndIsEmpty()
        {
            var oracle = new OracleDbLanguageSpecifics();
            Enum.GetValues<SqlGeoPredicateId>().Where(p => !oracle.SupportsGeometryPredicate(p)).Should().Equal(SqlGeoPredicateId.Crosses);
            Enum.GetValues<SqlGeoFunctionId>().Where(f => !oracle.SupportsGeometryFunction(f)).Should().Equal(SqlGeoFunctionId.IsEmpty);
        }

        // ---- everyone who makes such an expression asks the specifics ---------------------------------------------

        // renders everything, as PostgreSQL does, but says that it does not support what it is told to refuse
        private sealed class RefusingDialect : PostgresDbLanguageSpecifics
        {
            private readonly object mRefused;

            public RefusingDialect(object refused) => mRefused = refused;

            public override bool SupportsJson => !Equals(mRefused, "json");
            public override bool SupportsGeometryPredicate(SqlGeoPredicateId predicate) => !Equals(mRefused, predicate);
            public override bool SupportsGeometryFunction(SqlGeoFunctionId function) => !Equals(mRefused, function);
        }

        private sealed class DialectConnection : DummySqlConnection
        {
            private readonly SqlDbLanguageSpecifics mDialect;

            public DialectConnection(SqlDbLanguageSpecifics dialect) => mDialect = dialect;

            public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mDialect;
        }

        public class CapabilityDocument
        {
            public int Age { get; set; }
            public int[] Marks { get; set; }
        }

        [Entity(Scope = "qm_capability", Table = "qm_capability")]
        public class CapabilityRow
        {
            [AutoId]
            public int Id { get; set; }

            [JsonEntityProperty(Field = "doc", Nullable = true)]
            public CapabilityDocument Doc { get; set; }

            [GeometryEntityProperty(Field = "shape", Subtype = GeometrySubtype.Geometry, Srid = 4326)]
            public byte[] Shape { get; set; }
        }

        private static readonly byte[] gWkb = { 1 };

        // the query layer works on a table described by hand, with no entity
        private static TableDescriptor BareTable() => new TableDescriptor("bare", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo { Name = "doc", DbType = DbType.String, Nullable = true },
            new TableDescriptor.ColumnInfo
            {
                Name = "shape", DbType = DbType.Binary, Nullable = true,
                Geometry = new GeometryColumnMetadata(typeof(byte[]), 4326, GeometrySubtype.Geometry, false, false, true, Array.Empty<SpatialIndexDefinition>()),
            },
        });

        private static SelectQueryBuilder Native(SqlDbLanguageSpecifics dialect)
        {
            TableDescriptor table = BareTable();
            var select = new SelectQueryBuilder(dialect, table);
            select.AddGeometryValueToResultset(table["shape"], form: GeometryValueForm.Native);
            return select;
        }

        // The place -> the action that must throw by itself; nothing in it prepares the query, except for the insert, whose
        // values are made when it is prepared.
        private static readonly Dictionary<string, (object Refused, Action<SqlDbLanguageSpecifics> Write)> gPlaces =
            new Dictionary<string, (object, Action<SqlDbLanguageSpecifics>)>
            {
                // the query layer
                ["where json"] = ("json", d => OnSelect(d, (s, t) => s.Where.And().JsonValue(t["doc"], "$.x", DbType.Int32))),
                ["where predicate"] = (SqlGeoPredicateId.Crosses, d => OnSelect(d, (s, t) => s.Where.And().GeoPredicate(SqlGeoPredicateId.Crosses, t["shape"], "p"))),
                ["where predicate, operand"] = (SqlGeoFunctionId.FromWkb, d => OnSelect(d, (s, t) => s.Where.And().GeoPredicate(SqlGeoPredicateId.Crosses, t["shape"], "p"))),
                ["where predicate, subquery"] = (SqlGeoPredicateId.Crosses, d => OnSelect(d, (s, t) => s.Where.And().GeoPredicate(SqlGeoPredicateId.Crosses, t["shape"], Native(d)))),
                ["where scalar"] = (SqlGeoFunctionId.IsEmpty, d => OnSelect(d, (s, t) => s.Where.And().GeoScalar(SqlGeoFunctionId.IsEmpty, t["shape"]))),
                ["where scalar, operand"] = (SqlGeoFunctionId.FromWkb, d => OnSelect(d, (s, t) => s.Where.And().GeoScalar(SqlGeoFunctionId.Distance, t["shape"], "p"))),
                ["select json"] = ("json", d => OnSelect(d, (s, t) => s.AddJsonValueToResultset(t["doc"], "$.x", DbType.Int32))),
                ["order by json"] = ("json", d => OnSelect(d, (s, t) => s.AddJsonValueToOrderBy(t["doc"], "$.x", DbType.Int32))),
                ["group by json"] = ("json", d => OnSelect(d, (s, t) => s.AddJsonValueToGroupBy(t["doc"], "$.x", DbType.Int32))),
                ["select geometry"] = (SqlGeoFunctionId.AsBinary, d => OnSelect(d, (s, t) => s.AddGeometryValueToResultset(t["shape"]))),
                ["select scalar"] = (SqlGeoFunctionId.IsEmpty, d => OnSelect(d, (s, t) => s.AddGeometryScalarToResultset(SqlGeoFunctionId.IsEmpty, t["shape"], DbType.Boolean))),
                ["select scalar, operand"] = (SqlGeoFunctionId.FromWkb, d => OnSelect(d, (s, t) => s.AddGeometryScalarToResultset(SqlGeoFunctionId.Distance, t["shape"], DbType.Double, parameterName: "p"))),
                ["order by scalar"] = (SqlGeoFunctionId.Area, d => OnSelect(d, (s, t) => s.AddGeometryScalarToOrderBy(SqlGeoFunctionId.Area, t["shape"]))),
                ["group by scalar"] = (SqlGeoFunctionId.Area, d => OnSelect(d, (s, t) => s.AddGeometryScalarToGroupBy(SqlGeoFunctionId.Area, t["shape"]))),
                ["update geometry"] = (SqlGeoFunctionId.FromWkb, d =>
                {
                    TableDescriptor table = BareTable();
                    new UpdateQueryBuilder(d, table).AddUpdateColumn(table["shape"]);
                }),
                ["insert geometry"] = (SqlGeoFunctionId.FromWkb, d => new InsertQueryBuilder(d, BareTable()).PrepareQuery()),

                // the entity layer
                ["entity where json"] = ("json", d => OnEntity(d, q => q.Where.JsonPropertyOf<CapabilityRow>("Doc", "$.Age", DbType.Int32))),
                ["entity where predicate"] = (SqlGeoPredicateId.Crosses, d => OnEntity(d, q => q.Where.GeoPredicateOf<CapabilityRow>("Shape", SqlGeoPredicateId.Crosses, gWkb))),
                ["entity where predicate, operand"] = (SqlGeoFunctionId.FromWkb, d => OnEntity(d, q => q.Where.GeoPredicateOf<CapabilityRow>("Shape", SqlGeoPredicateId.Crosses, gWkb))),
                ["entity where predicate, subquery"] = (SqlGeoPredicateId.Crosses, d => OnEntity(d, q => q.Where.GeoPredicateOf<CapabilityRow>("Shape", SqlGeoPredicateId.Crosses, Native(d)))),
                ["entity where scalar"] = (SqlGeoFunctionId.IsEmpty, d => OnEntity(d, q => q.Where.GeoScalarOf<CapabilityRow>("Shape", SqlGeoFunctionId.IsEmpty))),
                ["entity where scalar, operand"] = (SqlGeoFunctionId.FromWkb, d => OnEntity(d, q => q.Where.GeoScalarOf<CapabilityRow>("Shape", SqlGeoFunctionId.Distance, gWkb))),
                ["entity select json"] = ("json", d => OnEntity(d, q => q.AddJsonValueToResultset(typeof(CapabilityRow), "Doc", "$.Age", DbType.Int32))),
                ["entity select scalar"] = (SqlGeoFunctionId.Area, d => OnEntity(d, q => q.AddGeometryScalarToResultset(SqlGeoFunctionId.Area, typeof(CapabilityRow), "Shape", DbType.Double))),

                // LINQ
                ["linq json"] = ("json", d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => r.Doc.Age > 10))),
                ["linq json array"] = ("json", d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => r.Doc.Marks[1] > 10))),
                ["linq json projection"] = ("json", d => OnEntity(d, q => q.AddToResultset<CapabilityRow, int>(r => r.Doc.Age))),
                ["linq predicate"] = (SqlGeoPredicateId.Crosses, d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => SqlSpatial.Crosses(r.Shape, gWkb)))),
                ["linq predicate, operand"] = (SqlGeoFunctionId.FromWkb, d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => SqlSpatial.Crosses(r.Shape, gWkb)))),
                ["linq scalar"] = (SqlGeoFunctionId.Area, d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => SqlSpatial.Area(r.Shape) > 10.0))),
                ["linq scalar, operand"] = (SqlGeoFunctionId.FromWkb, d => OnEntity(d, q => q.AddWhereFilter<CapabilityRow>(r => SqlSpatial.Distance(r.Shape, gWkb) > 10.0))),
            };

        public static IEnumerable<object[]> Places => gPlaces.Keys.Select(name => new object[] { name });

        private static void OnSelect(SqlDbLanguageSpecifics dialect, Action<SelectQueryBuilder, TableDescriptor> write)
        {
            TableDescriptor table = BareTable();
            write(new SelectQueryBuilder(dialect, table), table);
        }

        private static void OnEntity(SqlDbLanguageSpecifics dialect, Action<SelectEntitiesQueryBase> write)
        {
            using var connection = new DialectConnection(dialect);
            using var query = connection.GetGenericSelectEntityQuery<CapabilityRow>();
            write(query);
        }

        [Theory]
        [MemberData(nameof(Places))]
        public void AnUnsupportedOperation_ThrowsWhereItIsWritten(string place)
        {
            var (refused, write) = gPlaces[place];
            ((Action)(() => write(new RefusingDialect(refused))))
                .Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }

        [Theory]
        [MemberData(nameof(Places))]
        public void ASupportedOperation_IsWritten(string place)
        {
            Action<SqlDbLanguageSpecifics> write = gPlaces[place].Write;
            ((Action)(() => write(new RefusingDialect(null)))).Should().NotThrow();
        }

        // ---- a builder makes the expression, not its text ---------------------------------------------------------

        // supports everything, but fails when it is asked for the text of an expression
        private sealed class SilentDialect : Sql92LanguageSpecifics
        {
            private readonly bool mColumns;

            public SilentDialect(bool columns) => mColumns = columns;

            public override bool SupportsJson => true;
            public override bool SupportsGeometryPredicate(SqlGeoPredicateId predicate) => true;
            public override bool SupportsGeometryFunction(SqlGeoFunctionId function) => true;

            internal override SqlGenerator CreateGenerator() => new SilentGenerator(this, mColumns);
        }

        private sealed class SilentGenerator : SqlGenerator
        {
            private readonly bool mColumns;

            public SilentGenerator(SqlDbLanguageSpecifics specifics, bool columns) : base(specifics) => mColumns = columns;

            private static InvalidOperationException Asked() => new InvalidOperationException("The text of an expression is made before the query is prepared");

            internal override string JsonExtract(string column, string path, DbType type) => throw Asked();
            internal override string GeometryFunction(in GeoFunctionRequest request) => throw Asked();
            internal override string GeometryPredicate(in GeoPredicateRequest request) => throw Asked();
            internal override string GetSqlFunction(SqlFunctionId function, string[] args) => throw Asked();

            protected internal override void RenderColumnRef(SqlColumnRef node, SqlWriter w)
            {
                if (!mColumns)
                    throw Asked();
                base.RenderColumnRef(node, w);
            }
        }

        [Theory]
        [MemberData(nameof(Places))]
        public void AnExpression_IsWrittenWithoutItsText(string place)
        {
            if (place == "insert geometry")
                return;     // it is the preparation of the insert, which makes the text
            // a subquery is prepared when it is embedded, so its own columns are rendered
            var dialect = new SilentDialect(columns: place.Contains("subquery"));
            ((Action)(() => gPlaces[place].Write(dialect))).Should().NotThrow();
        }

        [Fact]
        public void AFunctionOverASide_IsWrittenWithoutItsText()
        {
            var dialect = new SilentDialect(columns: false);
            OnSelect(dialect, (s, t) =>
            {
                s.Where.And().Property(t["doc"]).Upper().Eq().Parameter("p").Upper();
                s.Having.And().Count().Gt().Value(1);
                s.Having.And().Property(t["id"]).Round(2).Gt().Value(1);
            });
            OnEntity(dialect, q =>
            {
                q.Where.And().Property("Id").ToUpper().Eq().Value("1", DbType.String).ToUpper();
                q.Where.And().Property("Id").Round(2).Gt().Value(1);
            });
        }

        [Fact]
        public void AFunctionOverNothing_IsRejected()
        {
            OnSelect(new RefusingDialect(null), (s, t) => ((Action)(() => s.Where.And().Upper())).Should().Throw<InvalidOperationException>());
            OnEntity(new RefusingDialect(null), q => ((Action)(() => q.Where.And().ToUpper())).Should().Throw<InvalidOperationException>());
        }

        // the path is checked by the expression, on every dialect that has JSON

        [Theory]
        [InlineData("oracle")]
        [InlineData("postgres")]
        [InlineData("sqlite")]
        public void ABadJsonPath_IsRejectedWhereItIsWritten(string name)
        {
            foreach (string path in new[] { null, "", "x", "$.a'b" })
            {
                OnSelect(gDialects[name](), (s, t) =>
                {
                    ((Action)(() => s.Where.And().JsonValue(t["doc"], path, DbType.Int32))).Should().Throw<ArgumentException>(path);
                    ((Action)(() => s.AddJsonValueToResultset(t["doc"], path, DbType.Int32))).Should().Throw<ArgumentException>(path);
                });
                OnEntity(gDialects[name](), q =>
                    ((Action)(() => q.Where.JsonPropertyOf<CapabilityRow>("Doc", path, DbType.Int32))).Should().Throw<ArgumentException>(path));
            }
        }
    }
}
