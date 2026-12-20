using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// Phase 9 step 1 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md): what the library wrote as text is a node. Oracle's
    /// sequence value is a node of its own; the columns of an entity read are named after their source, and a copy of a
    /// column keeps the name it had.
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
