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
            WhereOf(TextOwn(flat)).Should().Be("t0.unitPrice > @a AND t0.unitPrice < @b AND t0.productName IS NULL");

            var grouped = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.And, new[] { a, new SqlLogical(SqlLogicalOp.And, new[] { b, c }, true) }) };
            WhereOf(TextOwn(grouped)).Should().Be("t0.unitPrice > @a AND (t0.unitPrice < @b AND t0.productName IS NULL)");
        }

        [Fact]
        public void ExplicitGroup_WhereThePrecedenceNeedsThem_HasOnePairOfParentheses()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            SqlExpr c = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));

            var select = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.And, new[] { a, new SqlLogical(SqlLogicalOp.Or, new[] { b, c }, true) }) };
            WhereOf(TextOwn(select)).Should().Be("t0.unitPrice > @a AND (t0.unitPrice < @b OR t0.productName IS NULL)");

            var whole = new SqlSelect(p) { Where = new SqlLogical(SqlLogicalOp.Or, new[] { a, b }, true) };
            WhereOf(TextOwn(whole)).Should().Be("(t0.unitPrice > @a OR t0.unitPrice < @b)");
        }

        [Fact]
        public void AndChains_OfAFlatOr_StayFlat()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Param("b"));
            SqlExpr c = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));

            var select = new SqlSelect(p) { Where = SqlFactory.Or(SqlFactory.And(a, b), c) };
            WhereOf(TextOwn(select)).Should().Be("t0.unitPrice > @a AND t0.unitPrice < @b OR t0.productName IS NULL");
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
        public void GroupBy_AColumnWrittenAsText_IsNotAddedAgain()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductCategory)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(p, Price)), "s"));
            select.GroupBy.Add(new SqlTransitionalText(p.TransitionalName + "." + ProductCategory.Name));

            string text = new MssqlDbLanguageSpecifics().Generator.Compile(select, Transitional).Text;
            text.Should().EndWith($"GROUP BY {p.TransitionalName}.{ProductCategory.Name}");
        }

        [Fact]
        public void GroupBy_TextOfAResultColumn_IsFoundInTheGroupBy()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            string name = p.TransitionalName + "." + ProductName.Name;
            select.Columns.Add(new SqlResultColumn(new SqlTransitionalText(name)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "c"));
            select.GroupBy.Add(SqlFactory.Column(p, ProductName));

            new MssqlDbLanguageSpecifics().Generator.Compile(select, Transitional).Text.Should().EndWith($"GROUP BY {name}");
        }

        [Fact]
        public void GroupBy_DifferentText_IsStillCompleted()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "c"));
            select.GroupBy.Add(new SqlTransitionalText(p.TransitionalName + "." + ProductCategory.Name));

            new MssqlDbLanguageSpecifics().Generator.Compile(select, Transitional).Text
                .Should().EndWith($"GROUP BY {p.TransitionalName}.{ProductCategory.Name}, {p.TransitionalName}.{ProductName.Name}");
        }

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

            new MssqlDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().EndWith("GROUP BY t0.productName, t1.productName");
        }

        // ---- step 0: the text of an expression on its own -------------------------------------------------

        [Fact]
        public void ExpressionText_NamesSourcesByTheirTransitionalNames()
        {
            var p = new SqlTableSource(Products);
            SqlExpr e = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("min"));
            Standard.ExpressionText(e).Should().Be($"{p.TransitionalName}.unitPrice > @min");
            Standard.ExpressionText(e, Own).Should().Be("t0.unitPrice > @min");
        }

        [Fact]
        public void ExpressionText_AndGroup()
        {
            var p = new SqlTableSource(Products);
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Param("a"));
            SqlExpr b = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));
            Standard.ExpressionText(new SqlLogical(SqlLogicalOp.And, new[] { a, b }, true), Own)
                .Should().Be("(t0.unitPrice > @a AND t0.productName IS NULL)");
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

        [Fact]
        public void Prefix_IsInFrontOfTheStatement_AndReportedApart()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { TransitionalPrefix = "WITH h (id) AS (SELECT 1) " };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));

            CompiledCommand command = CompileOwn(select);
            command.Prefix.Should().Be("WITH h (id) AS (SELECT 1) ");
            command.Body.Should().Be("SELECT t0.productName FROM nw_prod AS t0");
            command.Text.Should().Be(command.Prefix + command.Body);

            CompiledCommand plain = CompileOwn(new SqlSelect(p));
            plain.Prefix.Should().BeNull();
            plain.Body.Should().Be(plain.Text);
        }

        [Fact]
        public void Prefix_SurvivesRewritesAndCloning()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { TransitionalPrefix = "WITH h (id) AS (SELECT 1) " };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "c"));
            select.GroupBy.Add(SqlFactory.Column(p, ProductCategory));

            new MssqlDbLanguageSpecifics().Generator.Compile(select, Own).Prefix.Should().Be(select.TransitionalPrefix, "the GROUP BY completion copies the select");
            SqlCloner.Clone(select).TransitionalPrefix.Should().Be(select.TransitionalPrefix);
        }

        [Fact]
        public void Prefix_TheLastOneWins_AsTheMssqlBuilderDid()
        {
            var p = new SqlTableSource(Products);
            var inner = new SqlSelect(p) { TransitionalPrefix = "WITH a AS (SELECT 1) " };
            var q = new SqlTableSource(Categories);
            var outer = new SqlSelect(q) { TransitionalPrefix = "WITH b AS (SELECT 2) " };
            outer.Where = SqlFactory.In(SqlFactory.Column(q, CategoryId), inner);

            CompileOwn(outer).Prefix.Should().Be("WITH a AS (SELECT 1) ");
            CompileOwn(outer).Body.Count(ch => ch == '(').Should().Be(1, "the inner select is rendered without its prefix");
        }
    }
}
