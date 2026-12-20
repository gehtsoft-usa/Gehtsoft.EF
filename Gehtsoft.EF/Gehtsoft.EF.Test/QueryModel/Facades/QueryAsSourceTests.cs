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

        [Theory]
        [MemberData(nameof(Dialects))]
        public void ASelect_JoinedAsASource_IsTheDerivedTableOfTheOldText(string dialect)
        {
            var specifics = Specifics(dialect);

            var oldTotals = Totals(specifics);
            var oldSelect = new SelectQueryBuilder(specifics, Categories);
            oldSelect.AddToResultset(CategoryName);
            var oldEntity = oldSelect.AddTable(oldTotals.QueryTableDescriptor, false);
            oldEntity.JoinType = TableJoinType.Left;
            oldEntity.On.Property(oldTotals.QueryTableDescriptor["category"], oldEntity).Eq().Property(CategoryId);
            oldSelect.AddToResultset(oldTotals.QueryTableDescriptor["total"], oldEntity, "total");
            oldSelect.AddOrderBy(CategoryName);
            oldSelect.PrepareQuery();

            var newTotals = Totals(specifics);
            var newSelect = new SelectQueryBuilder(specifics, Categories);
            newSelect.AddToResultset(CategoryName);
            var newEntity = newSelect.AddTable(newTotals, TableJoinType.Left);
            newEntity.On.Property(newEntity.Table["category"], newEntity).Eq().Property(CategoryId);
            newSelect.AddToResultset(newEntity.Table["total"], newEntity, "total");
            newSelect.AddOrderBy(CategoryName);
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void TheSameSelect_JoinedTwice_IsTwoDerivedTables_AsInTheOldText(string dialect)
        {
            // the shape of a pivot: the totals of two categories side by side
            var specifics = Specifics(dialect);

            var oldTotals = Totals(specifics);
            var oldSelect = new SelectQueryBuilder(specifics, Categories);
            oldSelect.AddToResultset(AggFn.Count, "n");
            var newTotals = Totals(specifics);
            var newSelect = new SelectQueryBuilder(specifics, Categories);
            newSelect.AddToResultset(AggFn.Count, "n");
            for (int i = 1; i <= 2; i++)
            {
                var oldEntity = oldSelect.AddTable(oldTotals.QueryTableDescriptor, false);
                oldEntity.JoinType = TableJoinType.Left;
                oldEntity.On.Property(oldTotals.QueryTableDescriptor["category"], oldEntity).Eq().Property(CategoryId)
                    .And().Property(oldTotals.QueryTableDescriptor["category"], oldEntity).Eq().Value(i);
                oldSelect.AddToResultset(AggFn.Max, oldTotals.QueryTableDescriptor["total"], oldEntity, $"c{i}");

                var newEntity = newSelect.AddTable(newTotals, TableJoinType.Left);
                newEntity.On.Property(newEntity.Table["category"], newEntity).Eq().Property(CategoryId)
                    .And().Property(newEntity.Table["category"], newEntity).Eq().Value(i);
                newSelect.AddToResultset(AggFn.Max, newEntity.Table["total"], newEntity, $"c{i}");
            }
            oldSelect.PrepareQuery();
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
            // the two occurrences of the same query are two derived tables, each under an alias of its own
            DerivedTableAlias().Matches(newSelect.Query)
                .Select(m => m.Groups[1].Value).Distinct().Should().HaveCount(2);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AUnion_AsASource_IsTheWholeUnion(string dialect)
        {
            // The old text of a union as a source was the text of its first part only: the QueryTableDescriptor of a
            // union is the one of its first query, "(SELECT …)" of that query. The new source is the whole union; the
            // old text with the union in place of its first part is what it is compared with.
            var specifics = Specifics(dialect);
            SelectQueryBuilder oldFirst = null;

            UnionQueryBuilder Union()
            {
                var cheap = new SelectQueryBuilder(specifics, Products);
                cheap.AddToResultset(ProductName, "name");
                cheap.Where.Property(Price).Ls().Value(10.0);
                var dear = new SelectQueryBuilder(specifics, Products);
                dear.AddToResultset(ProductName, "name");
                dear.Where.Property(Price).Gt().Value(100.0);
                var union = new UnionQueryBuilder(specifics);
                union.AddQuery(cheap, false);
                union.AddQuery(dear, true);
                oldFirst ??= cheap;
                return union;
            }

            var oldUnion = Union();
            var oldSelect = new SelectQueryBuilder(specifics, Categories);
            var oldEntity = oldSelect.AddTable(oldUnion.QueryTableDescriptor, false);
            oldSelect.AddToResultset(oldUnion.QueryTableDescriptor["name"], oldEntity, "name");
            oldSelect.PrepareQuery();
            oldSelect.Query.Should().Contain($"({oldFirst.Query})").And.NotContain("UNION", "the old text is of the first part only");
            oldUnion.PrepareQuery();
            string expected = oldSelect.Query.Replace($"({oldFirst.Query})", $"({oldUnion.Query})");

            var newUnion = Union();
            var newSelect = new SelectQueryBuilder(specifics, Categories);
            var newEntity = newSelect.AddTable(newUnion, TableJoinType.None);
            newSelect.AddToResultset(newEntity.Table["name"], newEntity, "name");
            newSelect.PrepareQuery();

            ShouldBeEquivalent(expected, newSelect.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AHierarchy_AsASource_IsTheDerivedTableOfTheOldText(string dialect)
        {
            var specifics = Specifics(dialect);
            bool supported = dialect != "mysql8" && dialect != "mariadb";

            HierarchicalSelectQueryBuilder Hierarchy() =>
                new HierarchicalSelectQueryBuilder(specifics, Employees, Employees[nameof(Employee.ReportsTo)], "root") { IdOnlyMode = false };

            var oldHierarchy = Hierarchy();
            var oldSelect = new SelectQueryBuilder(specifics, Employees);
            oldSelect.AddToResultset(Employees[nameof(Employee.LastName)]);
            if (!supported)
            {
                // no hierarchy on MySQL and MariaDB: the old way throws when it takes the descriptor
                Action oldWay = () => _ = oldHierarchy.QueryTableDescriptor;
                oldWay.Should().Throw<EfSqlException>();
            }
            else
            {
                var oldEntity = oldSelect.AddTable(oldHierarchy.QueryTableDescriptor, false);
                oldEntity.JoinType = TableJoinType.Inner;
                oldEntity.On.Property(oldHierarchy.QueryTableDescriptor["id"], oldEntity).Eq().Property(Employees.PrimaryKey);
                oldSelect.AddToResultset(oldHierarchy.QueryTableDescriptor["level"], oldEntity, "lvl");
                oldSelect.PrepareQuery();
            }

            var newHierarchy = Hierarchy();
            var newSelect = new SelectQueryBuilder(specifics, Employees);
            newSelect.AddToResultset(Employees[nameof(Employee.LastName)]);
            var newEntity = newSelect.AddTable(newHierarchy, TableJoinType.Inner);
            newEntity.On.Property(newEntity.Table["id"], newEntity).Eq().Property(Employees.PrimaryKey);
            newSelect.AddToResultset(newEntity.Table["level"], newEntity, "lvl");
            if (!supported)
            {
                // the new way when the query is compiled
                Action newWay = () => newSelect.PrepareQuery();
                newWay.Should().Throw<EfSqlException>();
                return;
            }
            newSelect.PrepareQuery();

            if (dialect == "mssql")
            {
                // The old text put the CTE of the hierarchy inside the derived table, which SQL Server does not accept;
                // the new statement takes it to the top (its rows: QueryAsSourceRowsDbTests).
                oldSelect.Query.Should().Contain("JOIN (WITH ");
                newSelect.Query.Should().StartWith("WITH ").And.NotContain("(WITH ");
                return;
            }
            if (dialect == "oracle")
            {
                // The old text named the level as the pseudo-column, LEVEL, which Oracle refuses in the query around the
                // walk (ORA-01747); the walk now names it "LEVEL" and the reference writes that name.
                oldSelect.Query.Should().Contain(".level AS lvl");
                newSelect.Query.Should().Contain("LEVEL AS \"LEVEL\" FROM").And.Contain(".\"LEVEL\" AS lvl");
                return;
            }
            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void APagedSelect_OfADerivedTable_IsPagedAsTheOldText(string dialect)
        {
            var specifics = Specifics(dialect);

            var oldTotals = Totals(specifics);
            var oldSelect = new SelectQueryBuilder(specifics, Categories);
            var oldEntity = oldSelect.AddTable(oldTotals.QueryTableDescriptor, false);
            oldEntity.JoinType = TableJoinType.Inner;
            oldEntity.On.Property(oldTotals.QueryTableDescriptor["category"], oldEntity).Eq().Property(CategoryId);
            oldSelect.AddToResultset(CategoryName);
            oldSelect.AddToResultset(oldTotals.QueryTableDescriptor["total"], oldEntity, "total");
            oldSelect.AddOrderBy(oldTotals.QueryTableDescriptor["total"], oldEntity, SortDir.Desc);
            oldSelect.Skip = 1;
            oldSelect.Limit = 2;
            oldSelect.PrepareQuery();

            var newTotals = Totals(specifics);
            var newSelect = new SelectQueryBuilder(specifics, Categories);
            var newEntity = newSelect.AddTable(newTotals, TableJoinType.Inner);
            newEntity.On.Property(newEntity.Table["category"], newEntity).Eq().Property(CategoryId);
            newSelect.AddToResultset(CategoryName);
            newSelect.AddToResultset(newEntity.Table["total"], newEntity, "total");
            newSelect.AddOrderBy(newEntity.Table["total"], newEntity, SortDir.Desc);
            newSelect.Skip = 1;
            newSelect.Limit = 2;
            newSelect.PrepareQuery();

            ShouldBeEquivalent(oldSelect.Query, newSelect.Query);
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
            select.Query.Should().Contain($"({source.Query})");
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
    }
}
