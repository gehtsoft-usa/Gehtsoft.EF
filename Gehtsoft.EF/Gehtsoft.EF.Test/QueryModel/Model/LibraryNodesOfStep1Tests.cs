using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// Phase 9 step 1 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md): what the library wrote as text is a node. The
    /// automatic join and the references to a column of an enclosing query are column nodes; Oracle's sequence value is
    /// a node of its own; the columns of an entity read are named after their source, and a copy of a column keeps the
    /// name it had.
    /// </summary>
    public sealed class LibraryNodesOfStep1Tests
    {
        private static SqlInsert InsertWithSequence()
        {
            var insert = new SqlInsert(new SqlTableSource(Categories));
            insert.Values.Add(new SqlAssignment(CategoryId, new SqlSequenceValue(Categories, CategoryId)));
            insert.Values.Add(new SqlAssignment(CategoryName, new SqlParam("name", DbType.String)));
            return insert;
        }

        private static bool HasText(SqlStatement statement) => SqlWalk.AllExpressions(statement).OfType<SqlTransitionalText>().Any();

        private static bool References(SqlStatement statement, SqlSource source) =>
            SqlWalk.AllExpressions(statement).OfType<SqlColumnRef>().Any(reference => ReferenceEquals(reference.Source, source));

        [Fact]
        public void TheAutomaticJoin_ComparesColumnNodes()
        {
            using var connection = new Gehtsoft.EF.Test.Utils.DummyDb.DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            var category = select.AddTable(Categories);
            select.AddToResultset(ProductName);

            SqlSelect statement = select.BuildStatement(false);
            SqlExpr on = statement.From[1].On;
            on.Should().NotBeNull();
            SqlWalk.Expressions(on).OfType<SqlColumnRef>().Select(reference => reference.Source)
                .Should().BeEquivalentTo(new SqlSource[] { category.Source, select.Entities[0].Source });
            HasText(statement).Should().BeFalse();
        }

        [Fact]
        public void AReferenceToAColumnOfTheEnclosingQuery_IsAColumnNode()
        {
            using var connection = new Gehtsoft.EF.Test.Utils.DummyDb.DummySqlConnection();
            var outer = connection.GetSelectQueryBuilder(Categories);
            outer.AddToResultset(CategoryName);
            var inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(ProductName);
            inner.Where.Property(ProductCategory).Eq().Reference(outer.GetReference(CategoryId));
            outer.Where.Exists().Query(inner);

            SqlSelect statement = outer.BuildStatement(false);
            References(statement, outer.Entities[0].Source).Should().BeTrue();
            HasText(statement).Should().BeFalse();
        }

        [Fact]
        public void AReferenceToAColumnOfAnEntityQuery_IsAColumnNode()
        {
            using var connection = new Gehtsoft.EF.Test.Utils.DummyDb.DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<Gehtsoft.EF.Northwind.Category>();
            var inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(ProductName);
            inner.Where.Property(ProductCategory).Eq().Reference(query.GetReference(nameof(Gehtsoft.EF.Northwind.Category.CategoryID)));

            SqlSelect statement = inner.BuildStatement(false);
            var builder = (Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder)query.Builder;
            References(statement, builder.Entities[0].Source).Should().BeTrue();
            HasText(statement).Should().BeFalse();
        }

        [Fact]
        public void TheSequenceValue_IsAValueNode()
        {
            var a = new SqlSequenceValue(Categories, CategoryId);
            a.Should().Be(new SqlSequenceValue(Categories, CategoryId));
            a.GetHashCode().Should().Be(new SqlSequenceValue(Categories, CategoryId).GetHashCode());
            a.Should().NotBe(new SqlSequenceValue(Products, Products.PrimaryKey));
            a.DbType.Should().Be(DbType.Int32);
            a.IsCondition.Should().BeFalse();
            a.HasAggregate.Should().BeFalse();
            a.Children.Should().BeEmpty();
        }

        [Fact]
        public void TheSequenceValue_IsClonedAsItIs()
        {
            SqlInsert clone = SqlCloner.Clone(InsertWithSequence());
            clone.Values[0].Value.Should().Be(new SqlSequenceValue(Categories, CategoryId));
        }

        [Fact]
        public void Oracle_WritesTheNextValueOfTheSequence()
        {
            string text = new OracleDbLanguageSpecifics().Generator.Compile(InsertWithSequence(), new SqlCompileOptions()).Text;
            text.Should().Contain($"{Categories.Name}_{CategoryId.Name}.nextval");
        }

        [Fact]
        public void ADialectWithoutSequences_RefusesIt()
        {
            Action compile = () => Standard.Compile(InsertWithSequence(), new SqlCompileOptions());
            compile.Should().Throw<NotSupportedException>();
        }

        [Fact]
        public void AColumnNamedAfterItsSource_IsNamedBySourceAndSuffix()
        {
            var source = new SqlTableSource(Categories);
            var column = SqlResultColumn.NamedAfter(new SqlColumnRef(source, CategoryName), source, CategoryName.Name);

            column.Name.Should().Be(source.TransitionalName + "_" + CategoryName.Name);
            column.NameSource.Should().BeSameAs(source);
            column.NameSuffix.Should().Be(CategoryName.Name);
        }

        [Fact]
        public void ACopyOrAClone_KeepsTheNameTheColumnHad()
        {
            var source = new SqlTableSource(Categories);
            var select = new SqlSelect();
            select.From.Add(new SqlFromItem(source));
            select.Columns.Add(SqlResultColumn.NamedAfter(new SqlColumnRef(source, CategoryName), source, CategoryName.Name));
            string name = select.Columns[0].Name;

            select.Columns[0].Copy(new SqlColumnRef(source, CategoryId)).Name.Should().Be(name);

            SqlSelect clone = SqlCloner.Clone(select);
            clone.From[0].Source.Should().NotBeSameAs(source);
            clone.Columns[0].Name.Should().Be(name);
            clone.Columns[0].NameSource.Should().BeSameAs(source);
        }

        [Fact]
        public void TheEntityRead_NamesItsColumnsAfterTheirSource()
        {
            using var connection = new Gehtsoft.EF.Test.Utils.DummyDb.DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<Gehtsoft.EF.Northwind.Category>();
            var builder = (Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder)query.Builder;
            string source = builder.SourceName(0);

            builder.Resultset.Select(item => item.Column.Name).Should()
                .BeEquivalentTo(Categories.Select(column => source + "_" + column.Name));
            builder.Resultset.Should().OnlyContain(item => ReferenceEquals(item.Column.NameSource, builder.Entities[0].Source));
        }
    }
}
