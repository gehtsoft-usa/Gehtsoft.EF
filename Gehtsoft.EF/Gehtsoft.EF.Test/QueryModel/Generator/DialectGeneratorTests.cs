using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>Phase 1, step 6: every dialect has its generator and renders with its own leaves.</summary>
    public class DialectGeneratorTests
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

        // the driver generators are internal to the drivers, so they are checked by name
        private static string GeneratorType(string dialect)
        {
            switch (dialect)
            {
                case "mssql": return "MssqlSqlGenerator";
                case "mysql8":
                case "mariadb": return "MysqlSqlGenerator";
                case "oracle": return "OracleSqlGenerator";
                case "postgres": return "PostgresSqlGenerator";
                case "sqlite": return "SqliteSqlGenerator";
                default: throw new ArgumentException(dialect, nameof(dialect));
            }
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void EveryDialect_HasItsGenerator_CreatedOnce(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            specifics.Generator.GetType().Name.Should().Be(GeneratorType(dialect));
            specifics.Generator.Should().BeSameAs(specifics.Generator);
            specifics.Generator.Specifics.Should().BeSameAs(specifics);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void EveryDialect_RendersWithItsParameterPrefixAndAliasKeyword(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Value(1.0, DbType.Double)) };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));

            string alias = string.IsNullOrEmpty(specifics.Generator.TableAliasKeyword) ? "" : specifics.Generator.TableAliasKeyword + " ";
            specifics.Generator.Compile(select, Own).Text.Should().Be(
                $"SELECT entity0.productName FROM nw_prod {alias}entity0 WHERE entity0.unitPrice > {specifics.Generator.ParameterPrefix}qmp0");
        }

        [Fact]
        public void Oracle_HasNoAliasKeyword_AndColonParameters()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("min")) };
            new OracleDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().Be("SELECT * FROM nw_prod entity0 WHERE entity0.unitPrice > :min");
        }

        [Fact]
        public void Sqlite_TakesAConditionAsAValue()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(1)), "big"));
            new SqliteDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().Be("SELECT entity0.unitPrice > 1 AS big FROM nw_prod AS entity0");
            new MssqlDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().StartWith("SELECT CASE WHEN ");
        }
    }
}
