using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>Phase 1, step 2: clone, rebind, origin links and freeze.</summary>
    public class SqlStatementTests
    {
        private static readonly TableDescriptor gProducts = AllEntities.Get<Product>().TableDescriptor;
        private static readonly TableDescriptor gCategories = AllEntities.Get<Category>().TableDescriptor;

        private static TableDescriptor.ColumnInfo Price => gProducts[nameof(Product.UnitPrice)];
        private static TableDescriptor.ColumnInfo ProductCategory => gProducts[nameof(Product.Category)];
        private static TableDescriptor.ColumnInfo CategoryId => gCategories.PrimaryKey;

        // SELECT c.id FROM categories c WHERE EXISTS (SELECT * FROM products p WHERE p.category = c.id AND p.price > 10)
        private static (SqlSelect Outer, SqlTableSource Categories, SqlSelect Inner, SqlTableSource Products) Correlated()
        {
            var categories = new SqlTableSource(gCategories);
            var outer = new SqlSelect(categories);
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Column(categories, CategoryId), "id"));
            var products = new SqlTableSource(gProducts);
            var inner = new SqlSelect(products)
            {
                Where = SqlFactory.And(
                    SqlFactory.Eq(SqlFactory.Column(products, ProductCategory), SqlFactory.Column(categories, CategoryId)),
                    SqlFactory.Gt(SqlFactory.Column(products, Price), SqlFactory.Number(10)))
            };
            outer.Where = SqlFactory.Exists(inner);
            return (outer, categories, inner, products);
        }

        [Fact]
        public void Clone_ReplacesItsOwnSources_AndKeepsOuterReferences()
        {
            var (_, categories, inner, products) = Correlated();
            SqlSelect copy = SqlCloner.Clone(inner);

            copy.Should().NotBeSameAs(inner);
            SqlSource copySource = copy.From[0].Source;
            copySource.Should().NotBeSameAs(products, "the copy has its own source");
            copySource.PreferredName.Should().Be(products.PreferredName, "it keeps the name its builder chose; the generator tells two nodes apart");

            var condition = (SqlLogical)copy.Where;
            var join = (SqlBinary)condition.Operands[0];
            ((SqlColumnRef)join.Left).Source.Should().BeSameAs(copySource, "the inner reference follows the copy");
            ((SqlColumnRef)join.Right).Source.Should().BeSameAs(categories, "the outer reference is kept");
        }

        [Fact]
        public void Clone_CopiesNestedSubqueries()
        {
            var (outer, _, inner, _) = Correlated();
            SqlSelect copy = SqlCloner.Clone(outer);
            var exists = (SqlExists)copy.Where;
            exists.Subquery.Query.Should().NotBeSameAs(inner);
            var condition = (SqlLogical)((SqlSelect)exists.Subquery.Query).Where;
            var join = (SqlBinary)condition.Operands[0];
            ((SqlColumnRef)join.Right).Source.Should().BeSameAs(copy.From[0].Source, "the correlated reference follows the copied outer source");
        }

        [Fact]
        public void Rebind_MovesAPredicateToAnotherSource()
        {
            var first = new SqlTableSource(gProducts);
            var second = new SqlTableSource(gProducts);
            SqlExpr predicate = SqlFactory.And(
                SqlFactory.Gt(SqlFactory.Column(first, Price), SqlFactory.Value(10.0, DbType.Double)),
                SqlFactory.IsNull(SqlFactory.Column(first, ProductCategory)));

            SqlExpr moved = SqlCloner.Rebind(predicate, first, second);

            moved.Should().Be(SqlFactory.And(
                SqlFactory.Gt(SqlFactory.Column(second, Price), SqlFactory.Value(10.0, DbType.Double)),
                SqlFactory.IsNull(SqlFactory.Column(second, ProductCategory))));
            moved.Should().NotBe(predicate);
        }

        [Fact]
        public void Rebind_FollowsIntoSubqueries()
        {
            var (_, categories, inner, _) = Correlated();
            var otherCategories = new SqlTableSource(gCategories);
            var moved = (SqlExists)SqlCloner.Rebind(SqlFactory.Exists(inner), categories, otherCategories);
            var join = (SqlBinary)((SqlLogical)((SqlSelect)moved.Subquery.Query).Where).Operands[0];
            ((SqlColumnRef)join.Right).Source.Should().BeSameAs(otherCategories);
        }

        [Fact]
        public void Copies_LinkTheirColumnsToTheFirstStatement()
        {
            var products = new SqlTableSource(gProducts);
            var select = new SqlSelect(products);
            var price = new SqlResultColumn(SqlFactory.Column(products, Price), "price");
            select.Columns.Add(price);
            select.Columns.Add(SqlResultColumn.AddedColumn(SqlFactory.Number(1)));

            SqlSelect copy = SqlCloner.Clone(SqlCloner.Clone(select));

            price.Root.Should().BeSameAs(price);
            copy.Columns[0].Should().NotBeSameAs(price);
            copy.Columns[0].Root.Should().BeSameAs(price, "a copy of a copy still links to the first statement");
            copy.Columns[1].Added.Should().BeTrue();
            copy.Columns[1].Root.Should().BeNull("an added column has no column of the first statement behind it");
        }

        [Fact]
        public void Clone_OfADerivedTable_MapsTheOutputReferences()
        {
            var products = new SqlTableSource(gProducts);
            var inner = new SqlSelect(products);
            var price = new SqlResultColumn(SqlFactory.Column(products, Price), "price");
            inner.Columns.Add(price);
            var derived = new SqlQuerySource(inner);
            var outer = new SqlSelect(derived);
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Output(derived, price), "p"));

            SqlSelect copy = SqlCloner.Clone(outer);
            var output = (SqlOutputRef)copy.Columns[0].Expression;
            output.Source.Should().BeSameAs(copy.From[0].Source);
            output.Column.Should().BeSameAs(((SqlQuerySource)copy.From[0].Source).Query.ResultColumns[0]);
        }

        [Fact]
        public void Freeze_MakesEveryChangeThrow()
        {
            var (outer, _, inner, products) = Correlated();
            outer.Freeze();
            outer.IsFrozen.Should().BeTrue();
            inner.IsFrozen.Should().BeTrue("a subquery is frozen with its outer query");

            var changes = new Action[]
            {
                () => outer.Where = null,
                () => outer.Having = SqlFactory.True,
                () => outer.Distinct = true,
                () => outer.Skip = 1,
                () => outer.Limit = 1,
                () => outer.Columns.Add(new SqlResultColumn(SqlFactory.Number(1))),
                () => outer.Columns.RemoveAt(0),
                () => outer.Columns[0] = new SqlResultColumn(SqlFactory.Number(1)),
                () => outer.Columns.Clear(),
                () => outer.From.Add(new SqlFromItem(new SqlTableSource(gProducts), TableJoinType.Inner, SqlFactory.True)),
                () => outer.GroupBy.Add(SqlFactory.Number(1)),
                () => outer.OrderBy.Add(new SqlOrderItem(SqlFactory.Number(1))),
                () => outer.With.Add(new SqlCte(new SqlSelect(new SqlTableSource(gProducts)))),
                () => inner.Where = null,
            };
            foreach (Action change in changes)
                change.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void Freeze_ReachesEveryKindOfNestedStatement()
        {
            var part1 = new SqlSelect(new SqlTableSource(gProducts));
            var part2 = new SqlSelect(new SqlTableSource(gProducts));
            var union = new SqlUnion { Parts = { new SqlUnionPart(part1, false), new SqlUnionPart(part2, true) } };
            var derivedQuery = new SqlSelect(new SqlTableSource(gProducts));
            var cteQuery = new SqlSelect(new SqlTableSource(gProducts));
            var outer = new SqlSelect(new SqlQuerySource(derivedQuery));
            outer.With.Add(new SqlCte(cteQuery));
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Subquery(union)));

            var insertSource = new SqlSelect(new SqlTableSource(gProducts));
            var insert = new SqlInsert(new SqlTableSource(gProducts)) { Source = insertSource };
            var batch = new SqlBatch { Statements = { outer, insert } };

            batch.Freeze();
            new SqlStatement[] { outer, union, part1, part2, derivedQuery, cteQuery, insert, insertSource }
                .Should().OnlyContain(s => s.IsFrozen);
        }

        [Fact]
        public void Statements_WithoutFreeze_StayChangeable()
        {
            var (outer, _, _, _) = Correlated();
            outer.Where = null;
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Number(1)));
            outer.Columns.Should().HaveCount(2);
            outer.IsFrozen.Should().BeFalse();
        }

        [Fact]
        public void Hierarchy_OwnsItsOutputColumns()
        {
            var tree = new SqlHierarchySource(gCategories, gCategories.PrimaryKey, null, idOnly: false);
            tree.OutputColumns.Select(c => c.Name).Should().Equal("id", "parent", "level");
            new SqlHierarchySource(gCategories, gCategories.PrimaryKey, null, idOnly: true).OutputColumns.Select(c => c.Name).Should().Equal("id");
        }
    }
}
