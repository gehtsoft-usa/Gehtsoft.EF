using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 2, step 4: the hierarchical builder is one class; each dialect's generator renders the walk, and the
    /// MSSQL CTE travels as the prefix of the command (Phase 2 plan, rule 4).
    /// </summary>
    public class HierarchyFacadeTests
    {
        private static readonly TableDescriptor gTree = CreateTree();

        private static TableDescriptor CreateTree()
        {
            var table = new TableDescriptor { Name = "qm_tree" };
            table.Add(new TableDescriptor.ColumnInfo { Name = "id", PrimaryKey = true, DbType = DbType.Int32 });
            table.Add(new TableDescriptor.ColumnInfo { Name = "parent", DbType = DbType.Int32, Nullable = true });
            table.Add(new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String });
            return table;
        }

        private static HierarchicalSelectQueryBuilder New(SqlDbLanguageSpecifics specifics, bool idOnly, string root = "root")
            => new HierarchicalSelectQueryBuilder(specifics, gTree, gTree["parent"], root) { IdOnlyMode = idOnly };

        private static string Prepared(HierarchicalSelectQueryBuilder builder)
        {
            builder.PrepareQuery();
            return builder.Query;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SqliteAndPostgres_ARecursiveCte_AsAQueryOfItsOwn(bool idOnly)
        {
            foreach (SqlDbLanguageSpecifics specifics in new SqlDbLanguageSpecifics[] { new SqliteDbLanguageSpecifics(), new PostgresDbLanguageSpecifics() })
            {
                HierarchicalSelectQueryBuilder builder = New(specifics, idOnly);
                string text = Prepared(builder);
                text.Should().StartWith("WITH RECURSIVE ", "the walk is not wrapped in a derived table");
                text.Should().Contain(specifics.Generator.ParameterPrefix + "root");
                text.Should().Contain(idOnly ? "SELECT DISTINCT id FROM" : "SELECT id, parent, level FROM");
                builder.Compiled.Prefix.Should().BeNull();
            }
        }

        [Fact]
        public void Oracle_ConnectBy()
        {
            Prepared(New(new OracleDbLanguageSpecifics(), true)).Should().Be("SELECT id AS id FROM qm_tree START WITH id = :root CONNECT BY PRIOR id = parent");
            Prepared(New(new OracleDbLanguageSpecifics(), false, null)).Should().Be("SELECT id AS id, parent AS parent, LEVEL AS \"LEVEL\" FROM qm_tree START WITH parent IS NULL CONNECT BY PRIOR id = parent");
        }

        [Fact]
        public void Mysql_IsNotSupported_AsBefore()
        {
            Action prepare = () => New(new MariaDbLanguageSpecifics(), true).PrepareQuery();
            prepare.Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }

        [Fact]
        public void Mssql_TheCteIsThePrefix()
        {
            HierarchicalSelectQueryBuilder builder = New(new MssqlDbLanguageSpecifics(), true);
            string text = Prepared(builder);
            builder.Compiled.Prefix.Should().StartWith("WITH ");
            text.Should().StartWith(builder.Compiled.Prefix);
            text.Substring(builder.Compiled.Prefix.Length).Should().StartWith("SELECT DISTINCT id FROM ");
        }

        [Fact]
        public void Mssql_ASubqueryWithAPrefix_MovesItInFrontOfTheOuterQuery()
        {
            var specifics = new MssqlDbLanguageSpecifics();
            HierarchicalSelectQueryBuilder tree = New(specifics, true);
            var outer = new SelectQueryBuilder(specifics, gTree);
            outer.AddToResultset(gTree["name"]);
            outer.Where.Property(gTree["id"]).In().Query(tree);
            outer.PrepareQuery();

            outer.Compiled.Prefix.Should().Be(tree.Compiled.Prefix);
            outer.Query.Should().StartWith(tree.Compiled.Prefix + "SELECT ");
            outer.Query.Should().Contain("IN (SELECT DISTINCT id FROM ");

            // and further out again
            var outermost = new SelectQueryBuilder(specifics, gTree);
            outermost.Where.Property(gTree["id"]).In().Query(outer);
            outermost.PrepareQuery();
            outermost.Query.Should().StartWith(tree.Compiled.Prefix + "SELECT ");
            outermost.Query.IndexOf("WITH ", StringComparison.Ordinal).Should().Be(0);
            outermost.Query.LastIndexOf("WITH ", StringComparison.Ordinal).Should().Be(0, "the prefix appears once");
        }

        [Fact]
        public void OtherDialects_KeepTheWalkInsideTheSubquery()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            HierarchicalSelectQueryBuilder tree = New(specifics, true);
            var outer = new SelectQueryBuilder(specifics, gTree);
            outer.Where.Property(gTree["id"]).In().Query(tree);
            outer.PrepareQuery();
            outer.Compiled.Prefix.Should().BeNull();
            outer.Query.Should().Contain("IN (WITH RECURSIVE ");
        }
    }
}
