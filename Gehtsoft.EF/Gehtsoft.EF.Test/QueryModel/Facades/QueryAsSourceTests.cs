using System;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.QueryModel.Tools;
using Gehtsoft.EF.Northwind;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 8 step 1 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md, decision 5 b): a select, a union or a hierarchical select
    /// as a source of a select, <see cref="SelectQueryBuilder.AddTable(AQueryBuilder, TableJoinType)"/>. Each shape is
    /// also built the old way, by the text of <c>QueryTableDescriptor</c>, and the two texts are compared by
    /// <see cref="SqlEquivalence"/> on every dialect, while both exist (the old way goes with Phase 9).
    /// </summary>
    public partial class QueryAsSourceTests
    {
        // the alias of a derived table before its ON: ") t1 ON", ") AS t1 ON" (Oracle writes no AS)
        [GeneratedRegex(@"\)(?: AS)? (\S+) ON", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex DerivedTableAlias();

        [GeneratedRegex(@"\bFROM\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex FromKeyword();

        // the alias of a derived table that is the main source, before WHERE
        [GeneratedRegex(@"\) (?:AS )?(\S+) WHERE", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex MainSourceAlias();

        [GeneratedRegex(@"\(SELECT ", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex NestedSelect();

        [GeneratedRegex("ORDER BY", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex OrderByKeyword();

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

        private static readonly TableDescriptor Employees = AllEntities.Get<Employee>().TableDescriptor;

        // the total price of the products of each category
        private static SelectQueryBuilder Totals(SqlDbLanguageSpecifics specifics)
        {
            var totals = new SelectQueryBuilder(specifics, Products);
            totals.AddToResultset(ProductCategory, "category");
            totals.AddToResultset(AggFn.Sum, Price, "total");
            totals.AddGroupBy(ProductCategory);
            return totals;
        }

        private static void ShouldBeEquivalent(string oldText, string newText)
        {
            SqlEquivalence.Equivalent(oldText, newText).Should().BeTrue($"\nold: {oldText}\nnew: {newText}\n{SqlEquivalence.Canonical(oldText)}\n{SqlEquivalence.Canonical(newText)}");
        }

        [Fact]
        public void TheTableOfTheEntity_ListsTheResultColumns_ByTheNamesTheQueryWrites()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var source = new SelectQueryBuilder(specifics, Products);
            source.AddToResultset(ProductName);
            source.AddToResultset(AggFn.Count, "n");
            source.AddToResultset(Price, "price");
            source.AddGroupBy(ProductName);
            source.AddGroupBy(Price);

            var select = new SelectQueryBuilder(specifics, Categories);
            var entity = select.AddTable(source, TableJoinType.None);

            entity.Table.Select(c => c.Name).Should().Equal(ProductName.Name, "n", "price");
            entity.Table.Select(c => c.DbType).Should().Equal(ProductName.DbType, DbType.Int32, Price.DbType);
            entity.JoinType.Should().Be(TableJoinType.None);
            select.Entities.Should().HaveCount(2).And.Contain(entity);

            select.AddToResultset(entity.Table[ProductName.Name], entity, "name");
            select.PrepareQuery();
            source.PrepareQuery();
            // the query is part of the command: its table takes the next name free (Phase 9 step 3)
            select.Query.Should().Contain($"({source.Query.Replace("entity0", "entity2")}) AS entity1");
        }

        [Fact]
        public void AnUnnamedResultColumn_IsNamedAsTheGeneratorNamesIt()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var source = new SelectQueryBuilder(specifics, Products);
            source.AddToResultset(ProductCategory);
            source.AddToResultset(AggFn.Max, Price);
            source.AddGroupBy(ProductCategory);

            var select = new SelectQueryBuilder(specifics, Categories);
            var entity = select.AddTable(source, TableJoinType.Inner);
            entity.Table.Select(c => c.Name).Should().Equal(ProductCategory.Name, "column1");
            entity.On.Property(entity.Table[ProductCategory.Name], entity).Eq().Property(CategoryId);
            select.AddToResultset(entity.Table["column1"], entity, "most");
            select.PrepareQuery();
            select.Query.Should().Contain("AS column1").And.Contain(".column1 AS most");
        }

        [Fact]
        public void ATableAddedAfterAQuery_IsConnectedByItsKeys_AsBefore()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var select = new SelectQueryBuilder(specifics, Products);
            var totals = select.AddTable(Totals(specifics), TableJoinType.Inner);
            totals.On.Property(totals.Table["category"], totals).Eq().Property(ProductCategory);
            var categories = select.AddTable(Categories);

            // the products refer to the categories: the join is on them, not on the query
            categories.JoinType.Should().Be(TableJoinType.Inner);
            categories.On.IsEmpty.Should().BeFalse();
            select.AddToResultset(CategoryName, categories);
            select.PrepareQuery();
            select.Query.Should().MatchRegex(@"JOIN nw_cat (AS )?(\S+) ON \2\.categoryID = (\S+)\.categoryID$");
        }

        [Fact]
        public void TheQuery_IsTakenAsItIs_AndCannotChangeAfterwards()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var source = Totals(specifics);
            var select = new SelectQueryBuilder(specifics, Categories);
            select.AddTable(source, TableJoinType.None);

            Action change = () => source.AddToResultset(ProductName);
            change.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void AColumnThatIsNotAResultColumn_IsRefused()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var select = new SelectQueryBuilder(specifics, Categories);
            var entity = select.AddTable(Totals(specifics), TableJoinType.None);

            Action act = () => select.AddToResultset(ProductName, entity);
            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void AStatementThatIsNotAQuery_TheQueryItself_AndNull_AreRefused()
        {
            using var connection = new Utils.DummyDb.DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Categories);

            Action delete = () => select.AddTable(connection.GetDeleteQueryBuilder(Products), TableJoinType.None);
            delete.Should().Throw<ArgumentException>();
            Action itself = () => select.AddTable(select, TableJoinType.None);
            itself.Should().Throw<ArgumentException>();
            Action none = () => select.AddTable((AQueryBuilder)null, TableJoinType.None);
            none.Should().Throw<ArgumentNullException>();
            select.Entities.Should().HaveCount(1);
        }

        // A query as the main source: SqlDbConnection.GetSelectQueryBuilder(AQueryBuilder), a select from a derived table.

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AQuery_AsTheMainSource_IsTheOnlySourceOfTheSelect(string dialect)
        {
            var specifics = Specifics(dialect);
            var source = Totals(specifics);
            var select = new SelectQueryBuilder(specifics, (AQueryBuilder)source);
            select.AddToResultset(AggFn.Count);

            select.Entities.Should().HaveCount(1);
            var entity = select.Entities[0];
            entity.JoinType.Should().Be(TableJoinType.None);
            entity.Table.Select(c => c.Name).Should().Equal("category", "total");
            entity.Table.Select(c => c.DbType).Should().Equal(ProductCategory.DbType, Price.DbType);

            select.PrepareQuery();
            select.Query.Should().MatchRegex(@"^SELECT COUNT\(\*\)( AS \S+)? FROM \(SELECT .+\)( AS)? \S+$")
                .And.NotContain(" JOIN ").And.NotContain(Categories.Name);
            FromKeyword().Matches(select.Query).Should().HaveCount(2, "the select reads the query and the query reads the table");
        }

        [Fact]
        public void TheColumnsOfTheMainSource_AreFoundWithoutTheEntity()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var select = new SelectQueryBuilder(specifics, (AQueryBuilder)Totals(specifics));
            var entity = select.Entities[0];

            select.AddToResultset(entity.Table["category"]);
            select.AddToResultset(entity.Table["total"], "sum");
            select.Where.Property(entity.Table["total"]).Gt().Value(10.0);
            select.AddOrderBy(entity.Table["total"], SortDir.Desc);
            select.PrepareQuery();

            string alias = MainSourceAlias().Match(select.Query).Groups[1].Value;
            alias.Should().NotBeEmpty();
            select.Query.Should().StartWith($"SELECT {alias}.category, {alias}.total AS sum FROM (SELECT ")
                .And.EndWith($" WHERE {alias}.total > 10 ORDER BY {alias}.total DESC");
        }

        [Fact]
        public void ATableJoinedToTheMainSource_IsJoinedByItsOn()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var select = new SelectQueryBuilder(specifics, (AQueryBuilder)Totals(specifics));
            var totals = select.Entities[0];
            var categories = select.AddTable(Categories, false);
            categories.JoinType = TableJoinType.Inner;
            categories.On.Property(CategoryId, categories).Eq().Property(totals.Table["category"], totals);
            select.AddToResultset(CategoryName, categories);
            select.AddToResultset(totals.Table["total"], totals);
            select.PrepareQuery();

            select.Query.Should().MatchRegex(@"FROM \(SELECT .+\) (AS )?(\S+) INNER JOIN nw_cat (AS )?(\S+) ON \4\.categoryID = \2\.category$");
        }

        [Fact]
        public void AQueryJoinedToTheMainSource_IsASecondDerivedTable()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var select = new SelectQueryBuilder(specifics, (AQueryBuilder)Totals(specifics));
            var first = select.Entities[0];
            var second = select.AddTable(Totals(specifics), TableJoinType.Left);
            second.On.Property(second.Table["category"], second).Eq().Property(first.Table["category"], first);
            select.AddToResultset(second.Table["total"], second);
            select.PrepareQuery();

            NestedSelect().Matches(select.Query).Should().HaveCount(2);
            select.Query.Should().MatchRegex(@"\) (AS )?\S+ LEFT JOIN \(SELECT ");
        }

        [Fact]
        public void TheMainSource_IsTakenAsItIs_AndCannotChangeAfterwards()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var source = Totals(specifics);
            _ = new SelectQueryBuilder(specifics, (AQueryBuilder)source);

            Action change = () => source.AddToResultset(ProductName);
            change.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void AStatementThatIsNotAQuery_AndNull_AreRefused_AsTheMainSource()
        {
            using var connection = new Utils.DummyDb.DummySqlConnection();

            Action delete = () => connection.GetSelectQueryBuilder(connection.GetDeleteQueryBuilder(Products));
            delete.Should().Throw<ArgumentException>();
            Action none = () => connection.GetSelectQueryBuilder((AQueryBuilder)null);
            none.Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("source");
        }

        [Fact]
        public void TheResultTableOfAQuery_AsTheMainTable_IsRefused_AndTheMessageNamesTheWay()
        {
            using var connection = new Utils.DummyDb.DummySqlConnection();
            var source = connection.GetSelectQueryBuilder(Products);
            source.AddToResultset(ProductName, "name");

            Action act = () => connection.GetSelectQueryBuilder(source.QueryTableDescriptor);
            var e = act.Should().Throw<ArgumentException>().Which;
            e.Message.Should().Contain("GetSelectQueryBuilder(AQueryBuilder)", e.ToString());
        }

        // SQL Server takes no ORDER BY in an embedded query that is not paged, Oracle none in the query of IN, EXISTS or
        // a scalar subquery: there, and only there, it is dropped

        private static int Orders(string text) => OrderByKeyword().Count(text);

        private static SelectQueryBuilder OrderedTotals(SqlDbLanguageSpecifics specifics, bool paged)
        {
            var totals = Totals(specifics);
            totals.AddOrderBy(ProductCategory);
            if (paged)
                totals.Limit = 2;
            return totals;
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void TheOrderOfAnEmbeddedQueryWithoutAPage_IsDropped_OnMssqlAndInAnExpressionOnOracle(string dialect)
        {
            var specifics = Specifics(dialect);
            int kept = dialect == "mssql" ? 0 : 1;
            int keptInExpression = dialect == "mssql" || dialect == "oracle" ? 0 : 1;

            var main = new SelectQueryBuilder(specifics, (AQueryBuilder)OrderedTotals(specifics, false));
            main.AddToResultset(AggFn.Count);
            main.PrepareQuery();
            Orders(main.Query).Should().Be(kept, main.Query);

            var joined = new SelectQueryBuilder(specifics, Categories);
            var entity = joined.AddTable(OrderedTotals(specifics, false), TableJoinType.Inner);
            entity.On.Property(entity.Table["category"], entity).Eq().Property(CategoryId);
            joined.AddToResultset(CategoryName);
            joined.PrepareQuery();
            Orders(joined.Query).Should().Be(kept, joined.Query);

            var ids = new SelectQueryBuilder(specifics, Products);
            ids.AddToResultset(ProductCategory);
            ids.AddOrderBy(ProductCategory);
            var inQuery = new SelectQueryBuilder(specifics, Categories);
            inQuery.AddToResultset(CategoryName);
            inQuery.Where.Property(CategoryId).In().Query(ids);
            inQuery.PrepareQuery();
            Orders(inQuery.Query).Should().Be(keptInExpression, inQuery.Query);

            var exists = new SelectQueryBuilder(specifics, Categories);
            exists.AddToResultset(CategoryName);
            exists.Where.Exists().Query(OrderedTotals(specifics, false));
            exists.PrepareQuery();
            Orders(exists.Query).Should().Be(keptInExpression, exists.Query);

            var scalar = new SelectQueryBuilder(specifics, Categories);
            scalar.AddToResultset(SqlExpr.Subquery(OrderedTotals(specifics, false)), "first");
            scalar.PrepareQuery();
            Orders(scalar.Query).Should().Be(keptInExpression, scalar.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void TheOrderOfAPagedEmbeddedQuery_AndOfTheQueryItself_AreKept(string dialect)
        {
            var specifics = Specifics(dialect);
            var main = new SelectQueryBuilder(specifics, (AQueryBuilder)OrderedTotals(specifics, true));
            main.AddToResultset(main.Entities[0].Table["total"]);
            main.AddOrderBy(main.Entities[0].Table["total"]);
            main.PrepareQuery();

            Orders(main.Query).Should().Be(2, main.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AUnionAndAHierarchy_AsTheMainSource_AreDerivedTables(string dialect)
        {
            var specifics = Specifics(dialect);
            var first = new SelectQueryBuilder(specifics, Products);
            first.AddToResultset(ProductName, "name");
            var second = new SelectQueryBuilder(specifics, Categories);
            second.AddToResultset(CategoryName, "name");
            var union = new UnionQueryBuilder(specifics);
            union.AddQuery(first, false);
            union.AddQuery(second, false);

            var fromUnion = new SelectQueryBuilder(specifics, (AQueryBuilder)union);
            fromUnion.Entities[0].Table.Select(c => c.Name).Should().Equal("name");
            fromUnion.AddToResultset(fromUnion.Entities[0].Table["name"]);
            fromUnion.PrepareQuery();
            fromUnion.Query.Should().Contain(" UNION ").And.StartWith("SELECT ");

            if (dialect == "mysql8" || dialect == "mariadb")
                return; // no hierarchical select on MySQL and MariaDB, as before
            var hierarchy = new HierarchicalSelectQueryBuilder(specifics, Employees, Employees[nameof(Employee.ReportsTo)], "root");
            var fromHierarchy = new SelectQueryBuilder(specifics, (AQueryBuilder)hierarchy);
            fromHierarchy.Entities[0].Table.Select(c => c.Name).Should().Equal("id", "parent", "level");
            fromHierarchy.AddToResultset(AggFn.Count);
            fromHierarchy.PrepareQuery();
            // MSSQL and Postgres write the walk as a WITH before the select
            fromHierarchy.Query.Should().MatchRegex(@"^(WITH .+ )?SELECT COUNT\(\*\)");
        }
    }
}
