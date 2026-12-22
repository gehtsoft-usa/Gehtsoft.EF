using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// The names a caller gives are checked in one place, by one rule (CLAUDE/QUERY_MODEL/REVIEW.md, section 3, item 6): the
    /// same name is accepted or rejected whichever way it is given. The prefix of a parameter is dropped where the name is
    /// checked, so the model has one name of a parameter.
    /// </summary>
    public class SqlNamesTests
    {
        private static TableDescriptor Goods() => new TableDescriptor("goods", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo { Name = "price", DbType = DbType.Int32 },
        });

        private static SqlDbLanguageSpecifics Dialect(string name) => name switch
        {
            "mssql" => new MssqlDbLanguageSpecifics(),
            "oracle" => new OracleDbLanguageSpecifics(),
            "postgres" => new PostgresDbLanguageSpecifics(),
            _ => throw new ArgumentException($"Unknown dialect {name}", nameof(name)),
        };

        private static SelectQueryBuilder Select(SqlDbLanguageSpecifics dialect, Action<SelectQueryBuilder, TableDescriptor.ColumnInfo> where)
        {
            TableDescriptor goods = Goods();
            var select = new SelectQueryBuilder(dialect, goods);
            select.AddToResultset(goods["id"]);
            where(select, goods["price"]);
            select.PrepareQuery();
            return select;
        }

        private static string Where(SelectQueryBuilder select) => select.Query.Substring(select.Query.IndexOf("WHERE", StringComparison.Ordinal));

        private static string ByVerb(SqlDbLanguageSpecifics dialect, string name) =>
            Where(Select(dialect, (s, price) => s.Where.Property(price).Eq().Parameter(name)));

        private static string ByExpression(SqlDbLanguageSpecifics dialect, string name) =>
            Where(Select(dialect, (s, price) => s.Where.Add(LogOp.And, SqlExpr.Eq(s.Column(price), SqlExpr.Parameter(name)))));

        // the names of the sources are the generator's own, so they are equal in the two queries

        [Theory]
        [InlineData("price", "price")]
        [InlineData("@price", "price")]
        [InlineData(":price", "price")]
        [InlineData("_p1", "_p1")]
        [InlineData("цена", "цена")]
        [InlineData("price$1", "price$1")]
        public void AParameterName_IsAcceptedByBothWays_WithoutItsPrefix(string name, string expected)
        {
            foreach (string dialect in new[] { "mssql", "oracle", "postgres" })
            {
                SqlDbLanguageSpecifics specifics = Dialect(dialect);
                string text = ByVerb(specifics, name);
                text.Should().EndWith(" = " + specifics.Generator.ParameterInQueryPrefix + expected, dialect);
                ByExpression(specifics, name).Should().Be(text, dialect);
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("@")]
        [InlineData("@@p")]
        [InlineData("1p")]
        [InlineData("p'1")]
        [InlineData("p; drop")]
        [InlineData("a.b")]
        [InlineData("p\n")]
        public void AParameterName_IsRejectedByBothWays(string name)
        {
            SqlDbLanguageSpecifics specifics = Dialect("postgres");
            ((Action)(() => ByVerb(specifics, name))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Parameter(name))).Should().Throw<ArgumentException>();
        }

        // an insert and an update name the parameter of a column by the same rule
        [Theory]
        [InlineData("mssql", "p")]
        [InlineData("mssql", "@p")]
        [InlineData("oracle", "p")]
        [InlineData("oracle", ":p")]
        [InlineData("oracle", "@p")]
        public void TheParameterOfAColumn_IsNamedWithOrWithoutThePrefix(string dialect, string name)
        {
            SqlDbLanguageSpecifics specifics = Dialect(dialect);
            TableDescriptor goods = Goods();

            var insert = new InsertQueryBuilder(specifics, goods);
            insert.IncludeOnly("price");
            insert.SetParameterNames(("price", name));
            insert.PrepareQuery();
            insert.Compiled.Parameters.Select(p => p.Name).Should().Equal("p");

            var update = new UpdateQueryBuilder(specifics, goods);
            update.AddUpdateColumn(goods["price"], name);
            update.PrepareQuery();
            update.Compiled.Parameters.Select(p => p.Name).Should().Equal("p");
            update.Query.Should().EndWith("price=" + specifics.Generator.ParameterInQueryPrefix + "p");
        }

        [Theory]
        [InlineData("mssql", "@root")]
        [InlineData("oracle", ":root")]
        [InlineData("oracle", "root")]
        public void TheRootOfAHierarchy_IsNamedWithOrWithoutThePrefix(string dialect, string name)
        {
            var tree = new TableDescriptor("tree", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
                new TableDescriptor.ColumnInfo { Name = "parent", DbType = DbType.Int32, Nullable = true },
            });
            var select = new HierarchicalSelectQueryBuilder(Dialect(dialect), tree, tree["parent"], name);
            select.PrepareQuery();
            select.Compiled.Parameters.Select(p => p.Name).Should().Equal("root");
        }

        [Fact]
        public void ANullParameterName_IsRejected() =>
            ((Action)(() => SqlExpr.Parameter(null))).Should().Throw<ArgumentNullException>();

        [Fact]
        public void TheSameParameter_WithAndWithoutThePrefix_IsEqual() =>
            SqlExpr.Parameter("@p").Should().Be(SqlExpr.Parameter("p"));

        // the generator names its own values qmp0, qmp1, …: a name the caller took is not given to a value
        [Theory]
        [InlineData("qmp0")]
        [InlineData("@qmp0")]
        public void AParameterOfTheCaller_IsNotTheNameOfAValue(string name)
        {
            SelectQueryBuilder select = Select(Dialect("postgres"), (s, price) => s.Where.Add(LogOp.And, SqlExpr.Or(
                SqlExpr.Eq(s.Column(price), SqlExpr.Value(5, DbType.Int32)),
                SqlExpr.Eq(s.Column(price), SqlExpr.Parameter(name)))));
            select.Compiled.Parameters.Select(p => p.Name).Should().BeEquivalentTo("qmp1", "qmp0");
        }

        [Theory]
        [InlineData("soundex")]
        [InlineData("dbo.my_func")]
        [InlineData("sys$f")]
        public void AFunctionName_IsAnIdentifier_WithOrWithoutASchema(string name) =>
            new SqlNamedCall(name, Array.Empty<SqlExpr>()).Name.Should().Be(name);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(".f")]
        [InlineData("dbo.")]
        [InlineData("a.b.c")]
        [InlineData("@f")]
        [InlineData("f()")]
        [InlineData("f\n")]
        public void AFunctionName_OfAnotherForm_IsRejected(string name) =>
            ((Action)(() => new SqlNamedCall(name, Array.Empty<SqlExpr>()))).Should().Throw<ArgumentException>();
    }
}
