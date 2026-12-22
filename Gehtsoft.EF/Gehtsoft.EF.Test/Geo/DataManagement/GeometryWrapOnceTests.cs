using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities.Geometry;
using Xunit;

namespace Gehtsoft.EF.Test.Geo.DataManagement
{
    /// <summary>
    /// The WKB value of a geometry column is made a geometry in one place, by the generator (CLAUDE/QUERY_MODEL/REVIEW.md,
    /// section 3, item 3). Whichever way the value is given to the builder, on every dialect the command has the
    /// constructor of the dialect once for each value. The table is described by hand: no entity is involved.
    /// </summary>
    public class GeometryWrapOnceTests
    {
        public static TheoryData<string> Dialects() => new TheoryData<string> { "mssql", "mysql8", "mariadb", "oracle", "postgres", "sqlite" };

        private static SqlDbLanguageSpecifics Specifics(string dialect) => dialect switch
        {
            "mssql" => new MssqlDbLanguageSpecifics(),
            "mysql8" => new MySql8LanguageSpecifics(),
            "mariadb" => new MariaDbLanguageSpecifics(),
            "oracle" => new OracleDbLanguageSpecifics(),
            "postgres" => new PostgresDbLanguageSpecifics(),
            "sqlite" => new SqliteDbLanguageSpecifics(),
            _ => throw new ArgumentException($"Unknown dialect {dialect}", nameof(dialect)),
        };

        private static TableDescriptor Table() => new TableDescriptor("geo_once", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo
            {
                Name = "shape", DbType = DbType.Binary, Nullable = true,
                Geometry = new GeometryColumnMetadata(typeof(byte[]), 4326, GeometrySubtype.Geometry, false, false, true, Array.Empty<SpatialIndexDefinition>()),
            },
        });

        // the geometry the dialect makes of the parameter
        private static string Constructor(SqlDbLanguageSpecifics specifics, string parameter) =>
            specifics.Generator.ExpressionText(new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: new SqlParam(parameter), srid: 4326));

        // the constructor is there once, and the parameter nowhere else
        private static void ShouldWrapOnce(string query, SqlDbLanguageSpecifics specifics, string parameter)
        {
            string constructor = Constructor(specifics, parameter);
            string[] parts = query.Split(new[] { constructor }, StringSplitOptions.None);
            parts.Should().HaveCount(2, query);
            (parts[0] + parts[1]).Should().NotContain(specifics.Generator.ParameterInQueryPrefix + parameter, query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void Insert_TheParameterOfTheColumn(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            var insert = new InsertQueryBuilder(specifics, Table());
            insert.PrepareQuery();
            ShouldWrapOnce(insert.Query, specifics, "shape");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void Insert_AParameterGivenAsTheValue(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            var insert = new InsertQueryBuilder(specifics, Table());
            insert.SetColumnValue("shape", SqlExpr.Parameter("other"));
            insert.PrepareQuery();
            ShouldWrapOnce(insert.Query, specifics, "other");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void Update_TheParameterOfTheColumn(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            TableDescriptor table = Table();
            var update = new UpdateQueryBuilder(specifics, table);
            update.AddUpdateColumn(table["shape"], "renamed");
            update.UpdateById();
            update.PrepareQuery();
            ShouldWrapOnce(update.Query, specifics, "renamed");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void Update_AParameterGivenAsTheValue(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            TableDescriptor table = Table();
            var update = new UpdateQueryBuilder(specifics, table);
            update.AddUpdateColumn(table["shape"], SqlExpr.Parameter("other"));
            update.PrepareQuery();
            ShouldWrapOnce(update.Query, specifics, "other");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void PreparedTwice_IsNotWrappedTwice(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            TableDescriptor table = Table();
            var update = new UpdateQueryBuilder(specifics, table);
            update.AddUpdateColumn(table["shape"]);
            update.PrepareQuery();
            string first = update.Query;
            update.PrepareQuery();
            update.Query.Should().Be(first);
            ShouldWrapOnce(update.Query, specifics, "shape");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void TheStatementsOfOneCommand(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            TableDescriptor table = Table();
            var insert = new InsertQueryBuilder(specifics, table);
            insert.SetParameterNames(("shape", "inserted"));
            var update = new UpdateQueryBuilder(specifics, table);
            update.AddUpdateColumn(table["shape"], "updated");
            update.UpdateById();

            var multi = new MultiSqlQueryBuilder(specifics);
            multi.Add(insert);
            multi.Add(update);
            multi.PrepareQuery();

            ShouldWrapOnce(multi.Query, specifics, "inserted");
            ShouldWrapOnce(multi.Query, specifics, "updated");
        }
    }
}
