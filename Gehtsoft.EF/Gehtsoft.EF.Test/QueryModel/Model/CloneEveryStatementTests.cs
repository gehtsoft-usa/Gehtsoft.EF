using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// Phase 1, step 2: a copy of any statement compiles to the same text as the original (own naming numbers the
    /// sources by position, so the copy's own sources get the same names), and is independent of it.
    /// </summary>
    public class CloneEveryStatementTests
    {
        private static void SameText(SqlStatement original)
        {
            SqlStatement copy = new SqlCloner().CloneStatement(original);
            copy.Should().NotBeSameAs(original);
            TextOwn(copy).Should().Be(TextOwn(original));
        }

        [Fact]
        public void Insert_OfValues_AndOfASelect()
        {
            var values = new SqlInsert(new SqlTableSource(Categories)) { IdentityMode = SqlIdentityMode.Explicit };
            values.Values.Add(new SqlAssignment(CategoryName, SqlFactory.Value("n", DbType.String)));
            SameText(values);
            SqlCloner.Clone(values).IdentityMode.Should().Be(SqlIdentityMode.Explicit);

            var source = new SqlSelect(new SqlTableSource(Products));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Column((SqlTableSource)source.From[0].Source, ProductName)));
            var fromSelect = new SqlInsert(new SqlTableSource(Categories)) { Source = source };
            fromSelect.SourceColumns.Add(CategoryName);
            SameText(fromSelect);
            SqlCloner.Clone(fromSelect).Source.Should().NotBeSameAs(source);
        }

        [Fact]
        public void Update_AndDelete()
        {
            var target = new SqlTableSource(Products);
            var update = new SqlUpdate(target) { Where = SqlFactory.Gt(SqlFactory.Column(target, Price), SqlFactory.Number(1)) };
            update.Set.Add(new SqlAssignment(Price, SqlFactory.Add(SqlFactory.Column(target, Price), SqlFactory.Number(1))));
            SameText(update);
            SqlCloner.Clone(update).Target.Should().NotBeSameAs(target);

            var deleteTarget = new SqlTableSource(Products);
            var delete = new SqlDelete(deleteTarget) { Where = SqlFactory.IsNull(SqlFactory.Column(deleteTarget, ProductName)) };
            SameText(delete);
        }

        [Fact]
        public void Union_KeepsItsOrderOnTheCopiedColumns()
        {
            var first = new SqlSelect(new SqlTableSource(Products));
            var name = new SqlResultColumn(SqlFactory.Column((SqlTableSource)first.From[0].Source, ProductName), "n");
            first.Columns.Add(name);
            var second = new SqlSelect(new SqlTableSource(Categories));
            second.Columns.Add(new SqlResultColumn(SqlFactory.Column((SqlTableSource)second.From[0].Source, CategoryName), "n"));
            var union = new SqlUnion { Parts = { new SqlUnionPart(first, false), new SqlUnionPart(second, true) } };
            union.OrderBy.Add(new SqlUnionOrder(name, SortDir.Desc));

            SameText(union);
            SqlUnion copy = SqlCloner.Clone(union);
            copy.OrderBy[0].Column.Should().BeSameAs(copy.ResultColumns[0], "the order follows the copied column");
            copy.ResultColumns[0].Root.Should().BeSameAs(name);
        }

        [Fact]
        public void Batch()
        {
            var batch = new SqlBatch { Statements = { new SqlDelete(new SqlTableSource(Products)), new SqlDelete(new SqlTableSource(Categories)) } };
            SameText(batch);
        }

        [Fact]
        public void Select_WithCte_DerivedTable_Hierarchy_Joins_AndPaging()
        {
            var inner = new SqlSelect(new SqlTableSource(Products));
            var name = new SqlResultColumn(SqlFactory.Column((SqlTableSource)inner.From[0].Source, ProductName), "n");
            inner.Columns.Add(name);
            var cte = new SqlCte(inner);
            var cteSource = new SqlCteSource(cte);

            var derivedQuery = new SqlSelect(new SqlTableSource(Categories));
            var catName = new SqlResultColumn(SqlFactory.Column((SqlTableSource)derivedQuery.From[0].Source, CategoryName), "c");
            derivedQuery.Columns.Add(catName);
            var derived = new SqlQuerySource(derivedQuery);

            var tree = new SqlHierarchySource(Categories, CategoryId, SqlFactory.Param("root"), idOnly: false);

            var select = new SqlSelect(cteSource) { Distinct = true, Skip = 2, Limit = 3 };
            select.With.Add(cte);
            select.From.Add(new SqlFromItem(derived, TableJoinType.Left, SqlFactory.Eq(SqlFactory.Output(cteSource, name), SqlFactory.Output(derived, catName))));
            select.From.Add(new SqlFromItem(tree));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Output(cteSource, name)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Output(tree, tree.Level)));
            select.GroupBy.Add(SqlFactory.Output(cteSource, name));
            select.GroupBy.Add(SqlFactory.Output(tree, tree.Level));
            select.Having = SqlFactory.Gt(SqlFactory.Aggregate(AggFn.Count), SqlFactory.Number(0));
            select.OrderBy.Add(new SqlOrderItem(SqlFactory.Output(tree, tree.Level), SortDir.Desc));

            SameText(select);
            SqlSelect copy = SqlCloner.Clone(select);
            copy.With[0].Should().NotBeSameAs(cte);
            ((SqlCteSource)copy.From[0].Source).Cte.Should().BeSameAs(copy.With[0], "the copied CTE source names the copied CTE");
            ((SqlHierarchySource)copy.From[2].Source).Root.Should().Be(SqlFactory.Param("root"));
        }

        [Fact]
        public void Rebind_RefusesASourceOfAnotherShape()
        {
            var table = new SqlTableSource(Products);
            var derived = new SqlQuerySource(new SqlSelect(new SqlTableSource(Products)));
            Action act = () => SqlCloner.Rebind(SqlFactory.Column(table, Price), table, derived);
            act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Statements_CheckTheirInput()
        {
            Action negativeSkip = () => new SqlSelect(new SqlTableSource(Products)) { Skip = -1 };
            negativeSkip.Should().Throw<ArgumentOutOfRangeException>();
            Action negativeLimit = () => new SqlSelect(new SqlTableSource(Products)) { Limit = -1 };
            negativeLimit.Should().Throw<ArgumentOutOfRangeException>();
            var select = new SqlSelect(new SqlTableSource(Products));
            Action nullItem = () => select.Columns.Add(null);
            nullItem.Should().Throw<ArgumentNullException>();
            Action joinWithoutOn = () => new SqlFromItem(new SqlTableSource(Categories), TableJoinType.Inner);
            joinWithoutOn.Should().Throw<ArgumentException>();
            Action outputOfTable = () => SqlFactory.Output(new SqlTableSource(Products), new SqlResultColumn(SqlFactory.Number(1)));
            outputOfTable.Should().Throw<ArgumentException>();
            Action emptyList = () => SqlFactory.List(Array.Empty<SqlExpr>());
            emptyList.Should().Throw<ArgumentException>();
            Action oneOperand = () => new SqlLogical(SqlLogicalOp.And, SqlFactory.True);
            oneOperand.Should().Throw<ArgumentException>();
            Action noArgument = () => new SqlAggregate(AggFn.Sum, null);
            noArgument.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Factory_Compare_CoversEveryComparison()
        {
            var p = new SqlTableSource(Products);
            SqlExpr price = SqlFactory.Column(p, nameof(Gehtsoft.EF.Northwind.Product.UnitPrice));
            foreach (CmpOp op in new[] { CmpOp.Eq, CmpOp.Neq, CmpOp.Ls, CmpOp.Le, CmpOp.Gt, CmpOp.Ge, CmpOp.Like })
                SqlFactory.Compare(price, op, SqlFactory.Number(1)).IsCondition.Should().BeTrue();
            Action notBinary = () => SqlFactory.Compare(price, CmpOp.IsNull, SqlFactory.Number(1));
            notBinary.Should().Throw<ArgumentException>();
            SqlFactory.Neq(price, SqlFactory.Number(1)).Op.Should().Be(SqlBinaryOp.Neq);
            SqlFactory.Le(price, SqlFactory.Number(1)).Op.Should().Be(SqlBinaryOp.Le);
            SqlFactory.List(new SqlExpr[] { SqlFactory.Number(1) }).Items.Should().HaveCount(1);
        }
    }
}
