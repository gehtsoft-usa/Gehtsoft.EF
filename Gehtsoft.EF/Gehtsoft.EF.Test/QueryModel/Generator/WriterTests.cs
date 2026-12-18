using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>Phase 1, step 3: aliases, parameters, result columns and the compile contract.</summary>
    public class WriterTests
    {
        private static (SqlSelect Select, SqlTableSource Products, SqlTableSource Categories) Joined()
        {
            var products = new SqlTableSource(Products);
            var categories = new SqlTableSource(Categories);
            var select = new SqlSelect(products);
            select.From.Add(new SqlFromItem(categories, TableJoinType.Inner,
                SqlFactory.Eq(SqlFactory.Column(products, ProductCategory), SqlFactory.Column(categories, CategoryId))));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(products, ProductName)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(categories, CategoryName), "cat"));
            return (select, products, categories);
        }

        [Fact]
        public void Own_AliasesAreNumberedPerCommand()
        {
            var (select, _, _) = Joined();
            TextOwn(select).Should().Be(
                "SELECT t0.productName, t1.categoryName AS cat FROM nw_prod AS t0 INNER JOIN nw_cat AS t1 ON t0.categoryID = t1.categoryID");
        }

        [Fact]
        public void Own_NestedStatements_ContinueTheNumbering_AndSeeTheOuterSources()
        {
            var categories = new SqlTableSource(Categories);
            var products = new SqlTableSource(Products);
            var inner = new SqlSelect(products) { Where = SqlFactory.Eq(SqlFactory.Column(products, ProductCategory), SqlFactory.Column(categories, CategoryId)) };
            var outer = new SqlSelect(categories) { Where = SqlFactory.Exists(inner) };
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Column(categories, CategoryName)));

            CompiledCommand command = CompileOwn(outer);
            command.Text.Should().Be(
                "SELECT t0.categoryName FROM nw_cat AS t0 WHERE EXISTS (SELECT * FROM nw_prod AS t1 WHERE t1.categoryID = t0.categoryID)");
            command.Diagnostics.Should().BeEmpty();
        }

        [Fact]
        public void Transitional_UsesTheTransitionalNames()
        {
            var (select, products, categories) = Joined();
            string text = Standard.Compile(select).Text;
            text.Should().Contain($"nw_prod AS {products.TransitionalName}");
            text.Should().Contain($"{categories.TransitionalName}.categoryName AS cat");
        }

        [Fact]
        public void TheSameModel_GivesTheSameText()
        {
            var (select, products, _) = Joined();
            select.Where = SqlFactory.Gt(SqlFactory.Column(products, Price), SqlFactory.Value(10.0, DbType.Double));
            TextOwn(select).Should().Be(TextOwn(select));
            QueryNames.Resolve(Standard.Compile(select).Text).Should().Be(QueryNames.Resolve(Standard.Compile(select).Text),
                "in transitional mode the placeholders differ, the resolved text does not");
        }

        [Fact]
        public void Own_Values_AreNamedQmp_SkippingCallerNames()
        {
            var products = new SqlTableSource(Products);
            var select = new SqlSelect(products)
            {
                Where = SqlFactory.And(
                    SqlFactory.Gt(SqlFactory.Column(products, Price), SqlFactory.Value(10.0, DbType.Double)),
                    SqlFactory.Eq(SqlFactory.Column(products, ProductName), SqlFactory.Param("qmp0", DbType.String)),
                    SqlFactory.Ls(SqlFactory.Column(products, Price), SqlFactory.Value(20.0, DbType.Double)))
            };

            CompiledCommand command = CompileOwn(select);
            command.Text.Should().EndWith("WHERE t0.unitPrice > @qmp1 AND t0.productName = @qmp0 AND t0.unitPrice < @qmp2");
            command.Parameters.Select(p => (p.Name, p.HasValue, p.Value)).Should().Equal(
                ("qmp1", true, (object)10.0), ("qmp0", false, null), ("qmp2", true, (object)20.0));
        }

        [Fact]
        public void Transitional_Values_AreNamePlaceholders()
        {
            var products = new SqlTableSource(Products);
            var select = new SqlSelect(products) { Where = SqlFactory.Gt(SqlFactory.Column(products, Price), SqlFactory.Value(10.0, DbType.Double)) };
            CompiledCommand command = Standard.Compile(select);
            command.Parameters.Should().ContainSingle().Which.Name.Should().StartWith("{__ef_qmp");
            command.Text.Should().Contain("@" + command.Parameters[0].Name);
        }

        [Fact]
        public void CallerParameter_GivenWithItsPrefix_IsBoundWithoutIt()
        {
            var products = new SqlTableSource(Products);
            var select = new SqlSelect(products) { Where = SqlFactory.Eq(SqlFactory.Column(products, ProductName), SqlFactory.Param("@name")) };
            CompiledCommand command = CompileOwn(select);
            command.Text.Should().EndWith("t0.productName = @name");
            command.Parameters.Should().ContainSingle().Which.Name.Should().Be("name");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UpdateAndDelete_QualifyTheTargetByTheTableName(bool own)
        {
            var options = new SqlCompileOptions { Naming = own ? SqlNamingMode.Own : SqlNamingMode.Transitional };
            var target = new SqlTableSource(Products);
            var update = new SqlUpdate(target) { Where = SqlFactory.Gt(SqlFactory.Column(target, Price), SqlFactory.Param("min")) };
            update.Set.Add(new SqlAssignment(Price, SqlFactory.Add(SqlFactory.Column(target, Price), SqlFactory.Number(1))));
            Standard.Compile(update, options).Text.Should().Be("UPDATE nw_prod SET unitPrice = nw_prod.unitPrice + 1 WHERE nw_prod.unitPrice > @min");

            var deleteTarget = new SqlTableSource(Products);
            var delete = new SqlDelete(deleteTarget) { Where = SqlFactory.IsNull(SqlFactory.Column(deleteTarget, ProductName)) };
            Standard.Compile(delete, options).Text.Should().Be("DELETE FROM nw_prod WHERE nw_prod.productName IS NULL");
        }

        [Fact]
        public void ResultColumns_HaveOrdinalsNamesAndRoots()
        {
            var products = new SqlTableSource(Products);
            var select = new SqlSelect(products);
            var name = new SqlResultColumn(SqlFactory.Column(products, ProductName));
            var price = new SqlResultColumn(SqlFactory.Column(products, Price), "p");
            var doubled = new SqlResultColumn(SqlFactory.Add(SqlFactory.Column(products, Price), SqlFactory.Column(products, Price)));
            var count = new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count));
            select.Columns.Add(name);
            select.Columns.Add(price);
            select.Columns.Add(doubled);
            select.Columns.Add(count);

            CompiledCommand command = CompileOwn(select);
            command.Text.Should().StartWith("SELECT t0.productName, t0.unitPrice AS p, t0.unitPrice + t0.unitPrice AS column1, COUNT(*) AS column2 FROM");
            command.Kind.Should().Be(SqlCommandKind.Select);
            command.ResultColumns.Select(c => (c.Ordinal, c.Name)).Should().Equal((0, "productName"), (1, "p"), (2, "column1"), (3, "column2"));
            command.ResultColumns.Select(c => c.Root).Should().Equal(name, price, doubled, count);
            command.ResultColumns[3].DbType.Should().Be(DbType.Int32);
        }

        [Fact]
        public void ResultColumns_OfACopy_MapBackToTheOriginal()
        {
            var products = new SqlTableSource(Products);
            var select = new SqlSelect(products);
            var name = new SqlResultColumn(SqlFactory.Column(products, ProductName));
            select.Columns.Add(name);
            SqlSelect copy = SqlCloner.Clone(select);
            copy.Columns.Insert(0, SqlResultColumn.AddedColumn(SqlFactory.Number(1), "x"));

            CompiledCommand command = CompileOwn(copy);
            command.ResultColumns.Select(c => c.Root).Should().Equal(null, name);
        }

        [Fact]
        public void AReferenceOutOfScope_IsReported()
        {
            var products = new SqlTableSource(Products);
            var stranger = new SqlTableSource(Categories);
            var select = new SqlSelect(products) { Where = SqlFactory.Eq(SqlFactory.Column(products, ProductCategory), SqlFactory.Column(stranger, CategoryId)) };
            // it throws (Phase 4, step 7; it was a diagnostic until then)
            ((Action)(() => CompileOwn(select))).Should().Throw<InvalidOperationException>().WithMessage("*nw_cat*");
        }

        [Fact]
        public void FreezePolicyOn_FreezesTheStatement()
        {
            var (select, _, _) = Joined();
            Standard.Compile(select, new SqlCompileOptions { Naming = SqlNamingMode.Own, Freeze = true });
            select.IsFrozen.Should().BeTrue();
            Action change = () => select.Distinct = true;
            change.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void FreezePolicyOff_AChangeAfterCompileCompilesAgain()
        {
            var (select, _, _) = Joined();
            string first = TextOwn(select);
            select.Distinct = true;
            string second = TextOwn(select);
            select.IsFrozen.Should().BeFalse();
            second.Should().NotBe(first).And.StartWith("SELECT DISTINCT ");
        }
    }
}
