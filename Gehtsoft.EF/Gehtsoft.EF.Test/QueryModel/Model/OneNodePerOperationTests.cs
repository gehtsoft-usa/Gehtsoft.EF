using System;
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
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Linq;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// LIKE, a concatenation and an aggregate have one node each, whichever way they are asked for
    /// (CLAUDE/QUERY_MODEL/REVIEW.md, section 3, item 5): the two ways are equal expressions with one text.
    /// </summary>
    public class OneNodePerOperationTests
    {
        private static readonly SqlExpr gA = SqlExpr.Parameter("a", DbType.Int32), gB = SqlExpr.Parameter("b"), gOne = SqlExpr.Number(1);

        private static SqlDbLanguageSpecifics Dialect(string name) => name switch
        {
            "mssql" => new MssqlDbLanguageSpecifics(),
            "mysql8" => new MySql8LanguageSpecifics(),
            "mariadb" => new MariaDbLanguageSpecifics(),
            "oracle" => new OracleDbLanguageSpecifics(),
            "postgres" => new PostgresDbLanguageSpecifics(),
            "sqlite" => new SqliteDbLanguageSpecifics(),
            _ => new Sql92LanguageSpecifics(),
        };

        private static readonly string[] gDialects = { "mssql", "mysql8", "mariadb", "oracle", "postgres", "sqlite", "sql92" };

        private static string Text(string dialect, SqlExpr expression) => Dialect(dialect).Generator.ExpressionText(expression);

        public static TheoryData<string, SqlExpr, SqlExpr> TwoWays() => new TheoryData<string, SqlExpr, SqlExpr>
        {
            { "like", SqlExpr.Like(gA, gB), SqlExpr.Function(SqlFunctionId.Like, gA, gB) },
            { "concat", SqlExpr.Concat(gA, gB), SqlExpr.Function(SqlFunctionId.Concat, gA, gB) },
            { "sum", SqlExpr.Aggregate(AggFn.Sum, gA), SqlExpr.Function(SqlFunctionId.Sum, gA) },
            { "avg", SqlExpr.Aggregate(AggFn.Avg, gA), SqlExpr.Function(SqlFunctionId.Avg, gA) },
            { "min", SqlExpr.Aggregate(AggFn.Min, gA), SqlExpr.Function(SqlFunctionId.Min, gA) },
            { "max", SqlExpr.Aggregate(AggFn.Max, gA), SqlExpr.Function(SqlFunctionId.Max, gA) },
            { "count", SqlExpr.Aggregate(AggFn.Count, gA), SqlExpr.Function(SqlFunctionId.Count, gA) },
            { "count rows", SqlExpr.Count(), SqlExpr.Function(SqlFunctionId.Count) },
        };

        [Theory]
        [MemberData(nameof(TwoWays), DisableDiscoveryEnumeration = true)]
        public void TheTwoWays_AreOneExpression(string operation, SqlExpr own, SqlExpr function)
        {
            function.Should().Be(own, operation);
            function.GetHashCode().Should().Be(own.GetHashCode(), operation);
            function.DbType.Should().Be(own.DbType, operation);
            function.HasAggregate.Should().Be(own.HasAggregate, operation);
            function.IsCondition.Should().Be(own.IsCondition, operation);
            foreach (string dialect in gDialects)
                Text(dialect, function).Should().Be(Text(dialect, own), dialect);
        }

        // + and || bind differently in different databases (PostgreSQL: + is tighter, SQLite: || is tighter, Oracle: equal),
        // so the parentheses are always written

        [Theory]
        [InlineData("oracle", "(:a || :b) + 1")]
        [InlineData("postgres", "(@a || @b) + 1")]
        [InlineData("sqlite", "(@a || @b) + 1")]
        [InlineData("mssql", "(CONCAT(@a, @b)) + 1")]
        public void AConcatenationInAnotherOperation_IsInParentheses(string dialect, string expected)
        {
            Text(dialect, SqlExpr.Add(SqlExpr.Concat(gA, gB), gOne)).Should().Be(expected);
            Text(dialect, SqlExpr.Add(SqlExpr.Function(SqlFunctionId.Concat, gA, gB), gOne)).Should().Be(expected);
        }

        [Theory]
        [InlineData("oracle", ":a || (:b + 1)")]
        [InlineData("postgres", "@a || (@b + 1)")]
        [InlineData("sqlite", "@a || (@b + 1)")]
        [InlineData("mssql", "CONCAT(@a, (@b + 1))")]
        public void AnOperationInAConcatenation_IsInParentheses(string dialect, string expected)
        {
            Text(dialect, SqlExpr.Concat(gA, SqlExpr.Add(gB, gOne))).Should().Be(expected);
            Text(dialect, SqlExpr.Function(SqlFunctionId.Concat, gA, SqlExpr.Add(gB, gOne))).Should().Be(expected);
        }

        [Fact]
        public void TheFunction_StillConcatenatesMoreThanTwo() =>
            Text("postgres", SqlExpr.Function(SqlFunctionId.Concat, gA, gB, gOne)).Should().Be("@a || @b || 1");

        [Theory]
        [InlineData(DbType.Int32, DbType.Double)]
        [InlineData(DbType.Int64, DbType.Double)]
        [InlineData(DbType.Double, DbType.Double)]
        [InlineData(DbType.Decimal, DbType.Decimal)]
        public void TheAverage_OfIntegersIsNotAnInteger(DbType argument, DbType expected)
        {
            SqlExpr value = SqlExpr.Parameter("v", argument);
            SqlExpr.Aggregate(AggFn.Avg, value).DbType.Should().Be(expected);
            SqlExpr.Function(SqlFunctionId.Avg, value).DbType.Should().Be(expected);
        }

        [Fact]
        public void TheNumberOfArguments_IsCheckedWhenTheExpressionIsMade()
        {
            ((Action)(() => SqlExpr.Function(SqlFunctionId.Like, gA))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Function(SqlFunctionId.Sum))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Function(SqlFunctionId.Sum, gA, gB))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Function(SqlFunctionId.Count, gA, gB))).Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData(SqlFunctionId.Like)]
        [InlineData(SqlFunctionId.Sum)]
        [InlineData(SqlFunctionId.Avg)]
        [InlineData(SqlFunctionId.Min)]
        [InlineData(SqlFunctionId.Max)]
        [InlineData(SqlFunctionId.Count)]
        public void ACall_IsNotMadeOfWhatHasItsOwnNode(SqlFunctionId function) =>
            ((Action)(() => new SqlCall(function, gA, gB))).Should().Throw<ArgumentException>();

        // ---- the query layer, on a bare table descriptor ---------------------------------------------------------

        private static TableDescriptor Goods() => new TableDescriptor("goods", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String, Size = 32 },
            new TableDescriptor.ColumnInfo { Name = "price", DbType = DbType.Int32 },
        });

        [Theory]
        [InlineData(SqlFunctionId.Sum, AggFn.Sum)]
        [InlineData(SqlFunctionId.Avg, AggFn.Avg)]
        [InlineData(SqlFunctionId.Min, AggFn.Min)]
        [InlineData(SqlFunctionId.Max, AggFn.Max)]
        [InlineData(SqlFunctionId.Count, AggFn.Count)]
        public void TheVerbOfAConditionBuilder_MakesTheAggregate(SqlFunctionId function, AggFn aggregate)
        {
            TableDescriptor goods = Goods();
            var select = new SelectQueryBuilder(Dialect("postgres"), goods);
            SingleConditionBuilder side = select.Having.And().Property(goods["price"]).Wrap(function);
            side.Left.Should().Be(SqlExpr.Aggregate(aggregate, select.Column(goods["price"])));
            side.Eq().Value(1);
        }

        [Fact]
        public void AColumnGroupedByTheOtherWay_IsNotAddedToTheGroupAgain()
        {
            TableDescriptor goods = Goods();
            var select = new SelectQueryBuilder(Dialect("postgres"), goods);
            SqlExpr name = select.Column(goods["name"]), mark = SqlExpr.Text("!");
            select.AddToResultset(SqlExpr.Function(SqlFunctionId.Concat, name, mark), "n");
            select.AddToResultset(AggFn.Count, "c");
            select.AddGroupBy(SqlExpr.Concat(name, mark));
            select.PrepareQuery();
            string group = select.Query.Substring(select.Query.IndexOf("GROUP BY", StringComparison.Ordinal));
            group.Count(c => c == '|').Should().Be(2, select.Query);
        }

        // ---- the entity layer --------------------------------------------------------------------------------------

        private sealed class DialectConnection : DummySqlConnection
        {
            private readonly SqlDbLanguageSpecifics mSpecifics;

            public DialectConnection(SqlDbLanguageSpecifics specifics) => mSpecifics = specifics;

            public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mSpecifics;
        }

        private static string Sent(ConditionEntityQueryBase query, Action<EntityQueryConditionBuilder> where)
        {
            using (query)
            {
                where(query.Where);
                query.PrepareQuery();
                return query.Query.CommandText;
            }
        }

        // LIKE of LINQ was another node than LIKE of the builder, and only the node of the builder was a comparison
        // for the translation of a dynamic property

        [Theory]
        [InlineData("mssql")]
        [InlineData("oracle")]
        [InlineData("postgres")]
        [InlineData("sqlite")]
        [InlineData("mysql8")]
        public void LikeOfADynamicProperty_IsOneTextInLinqAndInTheBuilder(string dialect)
        {
            using var connection = new DialectConnection(Dialect(dialect));
            void Linq(EntityQueryConditionBuilder w) => w.Expression<QmlOwner>(o => SqlFunction.Like(o.DynamicProperties.Get<string>("color"), "r%"));
            void Verb(EntityQueryConditionBuilder w) => w.DynamicPropertyOf<QmlOwner>("color").Like("r%");

            Sent(connection.GetSelectEntitiesQuery<QmlOwner>(), Linq).Should().Be(Sent(connection.GetSelectEntitiesQuery<QmlOwner>(), Verb));
            Sent(connection.GetMultiDeleteEntityQuery<QmlOwner>(), Linq).Should().Be(Sent(connection.GetMultiDeleteEntityQuery<QmlOwner>(), Verb));
        }
    }
}
