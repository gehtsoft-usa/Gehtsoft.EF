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
    }
}
