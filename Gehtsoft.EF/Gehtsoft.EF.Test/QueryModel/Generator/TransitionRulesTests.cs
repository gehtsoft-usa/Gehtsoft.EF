using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>
    /// Phase 2, step 0: what the generator does for the facades while transitional text exists (Phase 2 plan, §3).
    /// </summary>
    public class TransitionRulesTests
    {
        private static readonly SqlCompileOptions Transitional = new SqlCompileOptions();
        private static readonly SqlCompileOptions NoBooleans = new SqlCompileOptions { NormalizeBooleans = false };

        private static string WhereOf(string text) =>
            text.Substring(text.IndexOf(" WHERE ", System.StringComparison.Ordinal) + " WHERE ".Length);

        // ---- rule 2: explicit groups keep their parentheses ---------------------------------------------

        [Fact]
        public void ExplicitGroup_IsInParentheses_EvenWhereThePrecedenceDoesNotNeedThem()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            SqlExpr c = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));

            var flat = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.And, a, new SqlLogical(SqlLogicalOp.And, b, c)) };
            WhereOf(TextOwn(flat)).Should().Be("entity0.unitPrice > @a AND entity0.unitPrice < @b AND entity0.productName IS NULL");

            var grouped = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.And, new[] { a, new SqlLogical(SqlLogicalOp.And, new[] { b, c }, true) }) };
            WhereOf(TextOwn(grouped)).Should().Be("entity0.unitPrice > @a AND (entity0.unitPrice < @b AND entity0.productName IS NULL)");
        }

        [Fact]
        public void ExplicitGroup_WhereThePrecedenceNeedsThem_HasOnePairOfParentheses()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            SqlExpr c = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));

            var select = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.And, new[] { a, new SqlLogical(SqlLogicalOp.Or, new[] { b, c }, true) }) };
            WhereOf(TextOwn(select)).Should().Be("entity0.unitPrice > @a AND (entity0.unitPrice < @b OR entity0.productName IS NULL)");

            var whole = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.Or, new[] { a, b }, true) };
            WhereOf(TextOwn(whole)).Should().Be("(entity0.unitPrice > @a OR entity0.unitPrice < @b)");
        }

        [Fact]
        public void AndChains_OfAFlatOr_StayFlat()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            SqlExpr c = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));

            var select = new SqlSelect(p) { Where = SqlFactory.Or(SqlFactory.And(a, b), c) };
            WhereOf(TextOwn(select)).Should().Be("entity0.unitPrice > @a AND entity0.unitPrice < @b OR entity0.productName IS NULL");
        }

        [Fact]
        public void TheGroupFlag_SurvivesMappingAndCloning_AndIsNotPartOfEquality()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            var group = new SqlLogical(SqlLogicalOp.And, new[] { a, b }, true);

            var mapped = (SqlLogical)group.MapChildren(e => ReferenceEquals(e, a) ? SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("x")) : e);
            mapped.Should().NotBeSameAs(group);
            mapped.Parenthesized.Should().BeTrue();

            var select = new SqlSelect(p) { Where = group };
            var clone = SqlCloner.Clone(select);
            ((SqlLogical)clone.Where).Parenthesized.Should().BeTrue();

            group.Should().Be(new SqlLogical(SqlLogicalOp.And, a, b), "parentheses do not change the meaning");
            group.GetHashCode().Should().Be(new SqlLogical(SqlLogicalOp.And, a, b).GetHashCode());
        }

        // ---- §2: no bound values from the facades --------------------------------------------------------

        [Fact]
        public void BooleanNormalisation_CanBeTurnedOff()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Column(p, Discontinued) };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(10)), "big"));

            CompiledCommand command = Standard.Compile(select, NoBooleans);
            command.Parameters.Should().BeEmpty("nothing is bound");
            command.Text.Should().NotContain("CASE");
            WhereOf(command.Text).Should().EndWith(".discontinued");

            Standard.Compile(select, Transitional).Parameters.Should().HaveCount(3, "on by default");
        }

        // ---- rule 3: GROUP BY completion by text ---------------------------------------------------------

        [Fact]
        public void GroupBy_TwoSourcesWithTheSameColumn_AreNotConfused_InOwnNames()
        {
            var p = new SqlTableSource(Products);
            var q = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.From.Add(new SqlFromItem(q, TableJoinType.Inner, SqlFactory.Eq(SqlFactory.Column(q, ProductCategory), SqlFactory.Column(p, ProductCategory))));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(q, ProductName), "n2"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "c"));
            select.GroupBy.Add(SqlFactory.Column(p, ProductName));

            new MssqlDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().EndWith("GROUP BY entity0.productName, entity1.productName");
        }

        // ---- step 0: the text of an expression on its own -------------------------------------------------

        [Fact]
        public void ExpressionText_NamesSourcesByTheirPreferredNames()
        {
            var p = new SqlTableSource(Products);
            SqlExpr e = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("min"));
            Standard.ExpressionText(e).Should().Be("entity0.unitPrice > @min", "a source without a name of its own is named by its kind");
            var named = new SqlTableSource(Products, "entity4");
            Standard.ExpressionText(SqlFactory.Gt(SqlFactory.Column(named, Price), SqlFactory.Param("min"))).Should().Be("entity4.unitPrice > @min");
        }

        [Fact]
        public void ExpressionText_AndGroup()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));
            Standard.ExpressionText(new SqlLogical(SqlLogicalOp.And, new[] { a, b }, true), Own)
                .Should().Be("(entity0.unitPrice > @a AND entity0.productName IS NULL)");
        }

        [Fact]
        public void ACompiledStatement_ReportsNoDiagnostics_ForItsOwnSources()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("min")) };
            Standard.Compile(select, Transitional).Diagnostics.Should().BeEmpty();

            var stranger = new SqlTableSource(Categories);
            select.Where = SqlFactory.Gt(SqlFactory.Column(stranger, CategoryId), SqlFactory.Param("min"));
            // a source out of scope throws (Phase 4, step 7; it was a diagnostic until then)
            ((Action)(() => Standard.Compile(select, Transitional))).Should().Throw<InvalidOperationException>();
        }

        // ---- rule 4: the CTE prefix --------------------------------------------------------------------------
    }
}
