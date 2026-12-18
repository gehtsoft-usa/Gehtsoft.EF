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
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>
    /// Phase 3, step 1: the DDL of each dialect generator as text, without a database. The expected texts are what
    /// the old driver builders wrote (checked against them by the step 1 live differential), whitespace-normalised.
    /// </summary>
    public class DialectDdlTextTests
    {
        private static SqlDbLanguageSpecifics Dialect(string name)
        {
            switch (name)
            {
                case "mssql": return new MssqlDbLanguageSpecifics();
                case "oracle": return new OracleDbLanguageSpecifics();
                case "mysql8": return new MySql8LanguageSpecifics();
                case "mariadb": return new MariaDbLanguageSpecifics();
                case "pgsql": return new PostgresDbLanguageSpecifics();
                case "sqlite": return new SqliteDbLanguageSpecifics();
                default: throw new ArgumentException(name, nameof(name));
            }
        }

        public static TheoryData<string> Dialects() => new TheoryData<string> { "mssql", "oracle", "mysql8", "mariadb", "pgsql", "sqlite" };

        // d(id); t(id autoincrement key, name not null with a default, ref → d, sorted)
        private static (TableDescriptor D, TableDescriptor T) Tables()
        {
            var d = new TableDescriptor("d", new[] { new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true } });
            var t = new TableDescriptor("t", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true },
                new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String, Size = 8, DefaultValue = "x" },
                new TableDescriptor.ColumnInfo { Name = "ref", DbType = DbType.Int32, Nullable = true, ForeignTable = d },
            });
            return (d, t);
        }

        private static string One(SqlDbLanguageSpecifics dialect, SqlDdlStatement operation, SqlScriptPackaging packaging = SqlScriptPackaging.OneCommand) =>
            DdlTestTables.Normalize(dialect.Generator.CompileDdl(operation, packaging).Commands.Single().Text);

        private static string[] Each(SqlDbLanguageSpecifics dialect, SqlDdlStatement operation) =>
            DdlTestTables.Normalize(dialect.Generator.CompileDdl(operation, SqlScriptPackaging.CommandPerStatement).Commands.Select(c => c.Text));

        [Theory]
        [InlineData("mssql", "CREATE TABLE t(id int identity(1, 1) PRIMARY KEY,name nvarchar(8) NOT NULL DEFAULT 'x',ref int, CONSTRAINT t_ref_fk FOREIGN KEY(ref) REFERENCES d(id));CREATE INDEX t_ref ON t(ref)")]
        [InlineData("oracle", "BEGIN EXECUTE IMMEDIATE 'CREATE TABLE t(id number(11) PRIMARY KEY NOT NULL,name nvarchar2(8) DEFAULT ''x'',ref number(11), FOREIGN KEY(ref) REFERENCES d(id))';EXECUTE IMMEDIATE 'CREATE SEQUENCE t_id START WITH 1 INCREMENT BY 1 MINVALUE 1';EXECUTE IMMEDIATE 'CREATE INDEX t_ref ON t(ref)';END")]
        [InlineData("mysql8", "CREATE TABLE t(id int PRIMARY KEY AUTO_INCREMENT NOT NULL,name varchar(8) NOT NULL DEFAULT 'x',ref int, CONSTRAINT fk_t_ref FOREIGN KEY(ref) REFERENCES d(id))")]
        [InlineData("pgsql", "CREATE TABLE t(id serial PRIMARY KEY,name varchar(8) NOT NULL DEFAULT 'x',ref integer, FOREIGN KEY(ref) REFERENCES d(id));CREATE INDEX t_ref ON t(ref)")]
        [InlineData("sqlite", "CREATE TABLE t(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL DEFAULT 'x',ref INTEGER, FOREIGN KEY(ref) REFERENCES d(id));CREATE INDEX t_ref ON t(ref)")]
        public void CreateTable(string dialect, string expected)
        {
            One(Dialect(dialect), new SqlCreateTable(Tables().T)).Should().Be(expected);
        }

        [Theory]
        [InlineData("mssql", "IF OBJECT_ID('t', 'U') IS NOT NULL DROP TABLE t")]
        [InlineData("oracle", "BEGIN BEGIN EXECUTE IMMEDIATE 'DROP SEQUENCE t_id';EXCEPTION WHEN OTHERS THEN NULL;END;BEGIN EXECUTE IMMEDIATE 'DROP TABLE t';EXCEPTION WHEN OTHERS THEN NULL;END;END")]
        [InlineData("mysql8", "DROP TABLE IF EXISTS t")]
        [InlineData("pgsql", "DROP TABLE IF EXISTS t")]
        [InlineData("sqlite", "DROP TABLE IF EXISTS t")]
        public void DropTable(string dialect, string expected)
        {
            One(Dialect(dialect), new SqlDropTable(Tables().T)).Should().Be(expected);
        }

        [Theory]
        [InlineData("mssql", "IF IndexProperty(Object_Id('t'), 't_ix', 'IndexID') IS NOT NULL DROP INDEX t_ix ON t")]
        [InlineData("oracle", "BEGIN EXECUTE IMMEDIATE 'DROP INDEX t_ix';EXCEPTION WHEN OTHERS THEN NULL;END")]
        [InlineData("mysql8", "SET @ef_drop_idx := IF((SELECT COUNT(1) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 't' AND index_name = 't_ix') > 0, 'DROP INDEX `t_ix` ON `t`', 'DO 0');PREPARE ef_drop_idx_stmt FROM @ef_drop_idx;EXECUTE ef_drop_idx_stmt;DEALLOCATE PREPARE ef_drop_idx_stmt")]
        [InlineData("mariadb", "DROP INDEX IF EXISTS t_ix ON t")]
        [InlineData("pgsql", "DROP INDEX IF EXISTS t_ix")]
        [InlineData("sqlite", "DROP INDEX IF EXISTS t_ix")]
        public void DropIndex(string dialect, string expected)
        {
            One(Dialect(dialect), new SqlDropIndex(Tables().T, SqlIndex.ByName("ix"), true)).Should().Be(expected);
        }

        [Theory]
        [InlineData("mssql", "DROP INDEX t_ix ON t")]
        [InlineData("oracle", "DROP INDEX t_ix")]
        [InlineData("mysql8", "DROP INDEX t_ix ON t")]
        [InlineData("pgsql", "DROP INDEX t_ix")]
        [InlineData("sqlite", "DROP INDEX t_ix")]
        public void DropIndex_Bare(string dialect, string expected)
        {
            Each(Dialect(dialect), new SqlDropIndex(Tables().T, SqlIndex.ByName("ix"), false)).Should().Equal(expected);
        }

        [Theory]
        [InlineData("mssql", "DROP INDEX g_sidx ON g|ALTER TABLE g DROP COLUMN shape")]
        [InlineData("oracle", "DROP INDEX g_sidx|DELETE FROM USER_SDO_GEOM_METADATA WHERE TABLE_NAME = 'G' AND COLUMN_NAME = 'SHAPE'|ALTER TABLE g DROP COLUMN shape")]
        [InlineData("mysql8", "DROP INDEX g_sidx ON g|ALTER TABLE g DROP COLUMN shape")]
        [InlineData("pgsql", "DROP INDEX g_sidx|ALTER TABLE g DROP COLUMN shape")]
        public void DropGeometryColumn_DropsItsSpatialIndexesFirst(string dialect, string expected)
        {
            TableDescriptor.ColumnInfo shape = DdlTestTables.GeometryColumn("shape", false, DdlTestTables.Box("sidx"));
            var g = new TableDescriptor("g", new[] { shape });
            string.Join("|", Each(Dialect(dialect), new SqlDropColumn(g, shape))).Should().Be(expected);
        }

        [Theory]
        [InlineData("mssql", "IF OBJECT_ID('v', 'V') IS NOT NULL DROP VIEW v")]
        [InlineData("oracle", "BEGIN EXECUTE IMMEDIATE 'DROP VIEW v';EXCEPTION WHEN OTHERS THEN NULL;END")]
        [InlineData("mysql8", "DROP VIEW IF EXISTS v")]
        [InlineData("pgsql", "DROP VIEW IF EXISTS v")]
        [InlineData("sqlite", "DROP VIEW IF EXISTS v")]
        public void DropView(string dialect, string expected)
        {
            One(Dialect(dialect), new SqlDropView("v")).Should().Be(expected);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void CreateView_IsBare(string dialect)
        {
            One(Dialect(dialect), new SqlCreateView("v", "SELECT 'a' FROM t"), SqlScriptPackaging.BareStatement)
                .Should().Be("CREATE VIEW v AS SELECT 'a' FROM t");
        }

        [Theory]
        [InlineData("mssql", "ALTER TABLE t ADD name nvarchar(8) NOT NULL DEFAULT 'x'|ALTER TABLE t ADD ref int|ALTER TABLE t ADD CONSTRAINT t_ref_fk FOREIGN KEY(ref) REFERENCES d(id)|CREATE INDEX t_ref ON t(ref)")]
        [InlineData("oracle", "ALTER TABLE t ADD name nvarchar2(8) DEFAULT 'x'|ALTER TABLE t ADD ref number(11)|ALTER TABLE t ADD FOREIGN KEY(ref) REFERENCES d(id)|CREATE INDEX t_ref ON t(ref)")]
        [InlineData("mysql8", "ALTER TABLE t ADD COLUMN name varchar(8) NOT NULL DEFAULT 'x'|ALTER TABLE t ADD COLUMN ref int|ALTER TABLE t ADD CONSTRAINT fk_t_ref FOREIGN KEY(ref) REFERENCES d(id)")]
        [InlineData("pgsql", "ALTER TABLE t ADD COLUMN name varchar(8) NOT NULL DEFAULT 'x'|ALTER TABLE t ADD COLUMN ref integer|ALTER TABLE t ADD FOREIGN KEY(ref) REFERENCES d(id)|CREATE INDEX t_ref ON t(ref)")]
        [InlineData("sqlite", "ALTER TABLE t ADD COLUMN name TEXT NOT NULL DEFAULT 'x'|ALTER TABLE t ADD COLUMN ref INTEGER REFERENCES d(id)|CREATE INDEX t_ref ON t(ref)")]
        public void AddColumns(string dialect, string expected)
        {
            SqlDbLanguageSpecifics specifics = Dialect(dialect);
            TableDescriptor t = Tables().T;
            var texts = new List<string>();
            texts.AddRange(Each(specifics, new SqlAddColumn(t, t["name"])));
            texts.AddRange(Each(specifics, new SqlAddColumn(t, t["ref"])));
            string.Join("|", texts).Should().Be(expected);
        }

        [Theory]
        [InlineData("mssql", "DROP INDEX t_ref ON t|ALTER TABLE t DROP CONSTRAINT t_ref_fk|ALTER TABLE t DROP COLUMN ref")]
        [InlineData("oracle", "ALTER TABLE t DROP COLUMN ref")]
        [InlineData("mysql8", "ALTER TABLE t DROP FOREIGN KEY fk_t_ref|ALTER TABLE t DROP COLUMN ref")]
        [InlineData("pgsql", "ALTER TABLE t DROP COLUMN ref")]
        public void DropForeignKeyColumn(string dialect, string expected)
        {
            TableDescriptor t = Tables().T;
            string.Join("|", Each(Dialect(dialect), new SqlDropColumn(t, t["ref"]))).Should().Be(expected);
        }

        [Fact]
        public void Oracle_DropAutoincrementColumn_DropsItsSequence()
        {
            TableDescriptor t = Tables().T;
            Each(Dialect("oracle"), new SqlDropColumn(t, t["id"])).Should().Equal("DROP SEQUENCE t_id", "ALTER TABLE t DROP COLUMN id");
        }

        [Fact]
        public void Sqlite_DropColumn_NotSupported()
        {
            TableDescriptor t = Tables().T;
            ((Action)(() => Each(Dialect("sqlite"), new SqlDropColumn(t, t["name"])))).Should().Throw<EfSqlException>()
                .Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }

        [Theory]
        [InlineData("mssql", "CREATE SPATIAL INDEX g_sidx ON g(shape) USING GEOMETRY_GRID WITH(BOUNDING_BOX =(-180, -90, 180, 90))", "DROP INDEX g_sidx ON g")]
        [InlineData("oracle", "INSERT INTO USER_SDO_GEOM_METADATA(TABLE_NAME, COLUMN_NAME, DIMINFO, SRID) VALUES('G', 'SHAPE', SDO_DIM_ARRAY(SDO_DIM_ELEMENT('X', -180, 180, 0.005), SDO_DIM_ELEMENT('Y', -90, 90, 0.005)), 4326)|CREATE INDEX g_sidx ON g(shape) INDEXTYPE IS MDSYS.SPATIAL_INDEX_V2", "DROP INDEX g_sidx|DELETE FROM USER_SDO_GEOM_METADATA WHERE TABLE_NAME = 'G' AND COLUMN_NAME = 'SHAPE'")]
        [InlineData("mysql8", "CREATE SPATIAL INDEX g_sidx ON g(shape)", "DROP INDEX g_sidx ON g")]
        [InlineData("pgsql", "CREATE INDEX g_sidx ON g USING GIST(shape)", "DROP INDEX g_sidx")]
        [InlineData("sqlite", "SELECT CreateSpatialIndex('g', 'shape')", "SELECT DisableSpatialIndex('g', 'shape')|DROP TABLE IF EXISTS idx_g_shape")]
        public void SpatialIndex(string dialect, string create, string drop)
        {
            SqlDbLanguageSpecifics specifics = Dialect(dialect);
            TableDescriptor.ColumnInfo shape = DdlTestTables.GeometryColumn("shape", false, DdlTestTables.Box("sidx"));
            var g = new TableDescriptor("g", new[] { shape });
            SqlIndex index = SqlIndex.ForSpatial(shape, shape.Geometry.Indexes[0]);

            string.Join("|", Each(specifics, new SqlCreateIndex(g, index))).Should().Be(create);
            string.Join("|", Each(specifics, new SqlDropIndex(g, index, false))).Should().Be(drop);
        }

        [Theory]
        [InlineData("mssql")]
        [InlineData("oracle")]
        public void SpatialIndex_WithoutBoundingBox_NotSupported(string dialect)
        {
            TableDescriptor.ColumnInfo shape = DdlTestTables.GeometryColumn("shape", false, DdlTestTables.NoBox("sidx"));
            var g = new TableDescriptor("g", new[] { shape });

            ((Action)(() => One(Dialect(dialect), new SqlCreateTable(g)))).Should().Throw<EfSqlException>()
                .Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }

        [Fact]
        public void Sqlite_GeometryColumn_RegisteredAfterTheTable()
        {
            TableDescriptor geo = DdlTestTables.Geometry();
            One(Dialect("sqlite"), new SqlCreateTable(geo)).Should().Be(
                "CREATE TABLE ddl_geo(id INTEGER PRIMARY KEY AUTOINCREMENT);SELECT AddGeometryColumn('ddl_geo', 'shape', 4326, 'POINT', 'XY', 1);SELECT CreateSpatialIndex('ddl_geo', 'shape')");
            Each(Dialect("sqlite"), new SqlAddColumn(geo, geo["shape"])).Should().Equal(
                "SELECT AddGeometryColumn('ddl_geo', 'shape', 4326, 'POINT', 'XY', 1)", "SELECT CreateSpatialIndex('ddl_geo', 'shape')");
        }

        [Theory]
        [InlineData("oracle", "CREATE INDEX ddl_json_data_name ON ddl_json(JSON_VALUE(data, '$.name' RETURNING VARCHAR2(4000)))")]
        [InlineData("pgsql", null)]
        [InlineData("sqlite", "CREATE INDEX ddl_json_data_name ON ddl_json(json_extract(data, '$.name'))")]
        public void JsonIndex_RenderedOnce(string dialect, string statement)
        {
            SqlDbLanguageSpecifics specifics = Dialect(dialect);
            TableDescriptor json = DdlTestTables.Json();
            IReadOnlyList<SqlDdlStep> steps = specifics.Generator.DdlSteps(new SqlCreateTable(json));

            // each step is the statement as it is sent on its own; Oracle's block doubles the quotes once
            if (statement != null)
                DdlTestTables.Normalize(steps[1].Text).Should().Be(statement);
            steps.Should().OnlyContain(s => !s.Text.Contains("''"));
        }

        [Theory]
        [InlineData("mssql", "DELETE FROM a WHERE s = 'x';\r\nDELETE FROM b;\r\n")]
        [InlineData("oracle", "BEGIN \r\nDELETE FROM a WHERE s = 'x';\r\nDELETE FROM b;\r\nEND; \r\n")]
        [InlineData("pgsql", "DELETE FROM a WHERE s = 'x';\r\nDELETE FROM b;\r\n")]
        public void DirectSteps_AreWrittenAsIs_InTheBlock(string dialect, string expected)
        {
            // MultiSqlQueryBuilder: statements are not quoted into EXECUTE IMMEDIATE and never ignore errors
            var steps = new[] { new SqlDdlStep("DELETE FROM a WHERE s = 'x'", direct: true), new SqlDdlStep("DELETE FROM b", direct: true) };
            Dialect(dialect).Generator.Package(steps, SqlScriptPackaging.OneCommand).Commands.Single().Text.Should().Be(expected);
        }

        [Fact]
        public void Oracle_Package_DoublesQuotesOnce_AndDateDefaultsToo()
        {
            var t = new TableDescriptor("t", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
                new TableDescriptor.ColumnInfo { Name = "s", DbType = DbType.String, Size = 4, DefaultValue = "a" },
                new TableDescriptor.ColumnInfo { Name = "d", DbType = DbType.Date, DefaultValue = new DateTime(2020, 1, 2) },
            });
            One(Dialect("oracle"), new SqlCreateTable(t)).Should().Be(
                "BEGIN EXECUTE IMMEDIATE 'CREATE TABLE t(id number(11) PRIMARY KEY NOT NULL,s nvarchar2(4) DEFAULT ''a'',d date DEFAULT DATE ''2020-01-02'')';END");
        }

        [Theory]
        [InlineData("a'b")]
        [InlineData("a\rb")]
        [InlineData("a\nb")]
        public void Oracle_DefaultLiteral_KeepsTheRestrictionsOfFormatValue(string value)
        {
            var t = new TableDescriptor("t", new[] { new TableDescriptor.ColumnInfo { Name = "s", DbType = DbType.String, Size = 4, DefaultValue = value } });
            ((Action)(() => One(Dialect("oracle"), new SqlCreateTable(t)))).Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData("mssql", "id:False ref:True sorted:True unique:True self:True")]
        [InlineData("oracle", "id:False ref:True sorted:True unique:False self:True")]
        [InlineData("mysql8", "id:False ref:False sorted:True unique:False self:True")]
        [InlineData("pgsql", "id:False ref:True sorted:True unique:True self:True")]
        [InlineData("sqlite", "id:False ref:True sorted:True unique:True self:True")]
        public void NeedsIndex(string dialect, string expected)
        {
            SqlGenerator generator = Dialect(dialect).Generator;
            TableDescriptor t = Tables().T;
            var sorted = new TableDescriptor.ColumnInfo { Name = "sorted", DbType = DbType.Int32, Sorted = true };
            var unique = new TableDescriptor.ColumnInfo { Name = "unique", DbType = DbType.Int32, Unique = true, ForeignTable = Tables().D };
            var self = new TableDescriptor.ColumnInfo { Name = "self", DbType = DbType.Int32 };
            t.Add(sorted);
            t.Add(unique);
            t.Add(self);
            self.ForeignTable = t;

            string actual = string.Join(" ", new[] { t["id"], t["ref"], sorted, unique, self }.Select(c => $"{c.Name}:{generator.NeedsIndex(c)}"));
            actual.Should().Be(expected);
        }
    }
}
