using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>
    /// Phase 9 step 3: the generator names the sources and the values itself. A source takes the name its builder
    /// preferred unless another node of the command has it; the sources of the statement compiled have theirs first.
    /// The command says its kind and how it hands back a generated key; a text a builder made stays out of the
    /// Oracle client statement cache.
    /// </summary>
    public class OwnNamesTests
    {
        [Fact]
        public void TheOuterFrom_KeepsItsPreferredName_WhenACteIsWrittenFirst()
        {
            var innerSource = new SqlTableSource(Products, "entity0");
            var inner = new SqlSelect(innerSource);
            var name = new SqlResultColumn(SqlFactory.Column(innerSource, ProductName), "n");
            inner.Columns.Add(name);
            var cte = new SqlCte(inner);
            var source = new SqlCteSource(cte, "entity0");
            var outer = new SqlSelect(source);
            outer.With.Add(cte);
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Output(source, name)));

            TextOwn(outer).Should().Be("WITH cte0 AS (SELECT entity1.productName AS n FROM nw_prod AS entity1) SELECT entity0.n FROM cte0 AS entity0",
                "the outer source has its name before the CTE is written; the CTE's source takes the next one");
        }

        [Fact]
        public void TwoBuilders_ThatPreferTheSameName_AreNamedApart_AndSourceNameSaysTheNameWritten()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(Products.PrimaryKey);
            SelectQueryBuilder outer = connection.GetSelectQueryBuilder(Categories);
            outer.AddToResultset(CategoryName);
            outer.Where.Exists().Query(inner);

            inner.SourceName(0).Should().Be("entity0", "before a compile, the name the builder prefers");
            outer.PrepareQuery();

            outer.Query.Should().Contain("FROM nw_cat AS entity0").And.Contain("FROM nw_prod AS entity1");
            outer.SourceName(0).Should().Be("entity0");
            inner.SourceName(0).Should().Be("entity1", "the name the command of the outer query gave the table");
        }

        [Fact]
        public void ATextOnItsOwn_WritesEverySourceInNoScope_ByItsPreferredName()
        {
            var a = new SqlTableSource(Products, "p");
            var b = new SqlTableSource(Products, "p");
            SqlExpr both = new SqlLogical(SqlLogicalOp.And, new SqlExpr[]
            {
                SqlFactory.Gt(SqlFactory.Column(a, Price), SqlFactory.Param("x")),
                SqlFactory.Ls(SqlFactory.Column(b, Price), SqlFactory.Param("y")),
            });
            Standard.ExpressionText(both).Should().Be("p.unitPrice > @x AND p.unitPrice < @y",
                "a text with no FROM: two nodes of one name are written by it");

            var unnamed = new SqlTableSource(Products);
            Standard.ExpressionText(SqlFactory.IsNull(SqlFactory.Column(unnamed, Price))).Should().Be("entity0.unitPrice IS NULL");
        }

        [Fact]
        public void ATextOnItsOwn_GivesASourceInNoScope_AnotherName_WhenASourceOfTheTextHasIt()
        {
            var declared = new SqlTableSource(Products, "p");
            var outerSource = new SqlTableSource(Products, "p");
            var select = new SqlSelect(declared)
            {
                Where = SqlFactory.Gt(SqlFactory.Column(declared, Price), SqlFactory.Column(outerSource, Price)),
            };
            Standard.EmbeddedText(select).Should().EndWith("FROM nw_prod AS p WHERE p.unitPrice > entity0.unitPrice");
        }

        [Fact]
        public void ATextOfABuilder_IsMarked_AndATextSetLater_IsTheCallers()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder builder = connection.GetSelectQueryBuilder(Products);
            builder.AddToResultset(Price);

            using SqlDbQuery query = connection.GetQuery(builder);
            query.TextOfBuilder.Should().BeTrue();
            query.Compiled.Should().NotBeNull();
            query.IsInsert.Should().BeFalse();

            query.CommandText = "INSERT INTO t (a) VALUES (1)";
            query.TextOfBuilder.Should().BeFalse();
            query.Compiled.Should().BeNull("the command compiled is not the text any more");
            query.IsInsert.Should().BeTrue("a text the caller wrote is an insert when it starts with INSERT");

            using SqlDbQuery raw = connection.GetQuery("SELECT a FROM t");
            raw.TextOfBuilder.Should().BeFalse();
            raw.IsInsert.Should().BeFalse();
        }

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

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AnInsert_SaysItsKind_AndHowItHandsBackTheKey(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Specifics(dialect);
            SqlGeneratedKeyStyle style = dialect == "oracle" ? SqlGeneratedKeyStyle.OutputParameter : SqlGeneratedKeyStyle.FirstResultset;

            var generated = new SqlInsert(new SqlTableSource(Products)) { ReturnGeneratedKey = true };
            generated.Values.Add(new SqlAssignment(ProductName, SqlFactory.Param("n")));
            CompiledCommand command = specifics.Generator.Compile(generated);
            command.Kind.Should().Be(SqlCommandKind.Insert);
            command.GeneratedKey.Should().Be(style);

            var explicitKey = new SqlInsert(new SqlTableSource(Products)) { IdentityMode = SqlIdentityMode.Explicit };
            explicitKey.Values.Add(new SqlAssignment(Products.PrimaryKey, SqlFactory.Param("id")));
            explicitKey.Values.Add(new SqlAssignment(ProductName, SqlFactory.Param("n")));
            command = specifics.Generator.Compile(explicitKey);
            command.Kind.Should().Be(SqlCommandKind.Insert, "whatever the text starts with (MSSQL: SET IDENTITY_INSERT)");
            command.GeneratedKey.Should().Be(SqlGeneratedKeyStyle.None);

            var categories = new SqlTableSource(Categories);
            var select = new SqlSelect(categories);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(categories, CategoryName)));
            var fromQuery = new SqlInsert(new SqlTableSource(Products)) { Source = select, ReturnGeneratedKey = true };
            fromQuery.SourceColumns.Add(ProductName);
            command = specifics.Generator.Compile(fromQuery);
            command.Kind.Should().Be(SqlCommandKind.Insert, "whatever the text starts with (Oracle: a block)");
            command.GeneratedKey.Should().Be(style);
        }

        [Fact]
        public void TheBinder_ReadsAKey_WhenTheCommandSaysSo_OrWhenTheCallersTextIsAnInsert()
        {
            using var connection = new DummySqlConnection();
            var generated = new SqlInsert(new SqlTableSource(Products)) { ReturnGeneratedKey = true };
            generated.Values.Add(new SqlAssignment(ProductName, SqlFactory.Param("n")));
            using (SqlDbQuery query = connection.GetQuery(new SqliteDbLanguageSpecifics().Generator.Compile(generated)))
                UpdateQueryToTypeBinder.ReadsGeneratedKey(query).Should().BeTrue();

            var explicitKey = new SqlInsert(new SqlTableSource(Products)) { IdentityMode = SqlIdentityMode.Explicit };
            explicitKey.Values.Add(new SqlAssignment(Products.PrimaryKey, SqlFactory.Param("id")));
            using (SqlDbQuery query = connection.GetQuery(new MssqlDbLanguageSpecifics().Generator.Compile(explicitKey)))
            {
                query.IsInsert.Should().BeTrue();
                UpdateQueryToTypeBinder.ReadsGeneratedKey(query).Should().BeFalse("the key is the caller's; nothing comes back");
            }

            using (SqlDbQuery query = connection.GetQuery("INSERT INTO t (a) VALUES (@a)"))
                UpdateQueryToTypeBinder.ReadsGeneratedKey(query).Should().BeTrue();
            using (SqlDbQuery query = connection.GetQuery("UPDATE t SET a = @a"))
                UpdateQueryToTypeBinder.ReadsGeneratedKey(query).Should().BeFalse();
        }
    }
}
