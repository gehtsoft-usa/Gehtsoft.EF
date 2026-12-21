using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>
    /// Phase 6 step 2: the nodes the LINQ compiler needs that the model did not have, a sign before a value and the
    /// string constant the library writes itself (the '%' of StartsWith).
    /// </summary>
    public class UnaryAndLibraryStringTests
    {
        private static SqlTableSource P() => new SqlTableSource(Products);

        private static string Where(SqlTableSource p, SqlExpr e) =>
            TextOwn(new SqlSelect(p) { Where = e }).Substring("SELECT * FROM nw_prod AS entity0 WHERE ".Length);

        [Fact]
        public void ASign_IsWrittenBeforeAnAtom_AndBeforeAnythingElseInParentheses()
        {
            var p = P();
            SqlExpr price = SqlFactory.Column(p, Price);

            Where(p, SqlFactory.Gt(new SqlUnary(SqlUnaryOp.Negate, price), SqlFactory.Number(0))).Should().Be("-entity0.unitPrice > 0");
            Where(p, SqlFactory.Gt(new SqlUnary(SqlUnaryOp.Plus, price), SqlFactory.Number(0))).Should().Be("+entity0.unitPrice > 0");
            Where(p, SqlFactory.Gt(new SqlUnary(SqlUnaryOp.Negate, SqlFactory.Add(price, SqlFactory.Number(1))), SqlFactory.Number(0)))
                .Should().Be("-(entity0.unitPrice + 1) > 0");
            // a sign is an atom for the operators around it
            Where(p, SqlFactory.Gt(new SqlBinary(SqlBinaryOp.Multiply, new SqlUnary(SqlUnaryOp.Negate, price), SqlFactory.Number(2)), SqlFactory.Number(0)))
                .Should().Be("-entity0.unitPrice * 2 > 0");
        }

        [Fact]
        public void TwoSigns_AreNeverWrittenTogether()
        {
            var p = P();
            SqlExpr price = SqlFactory.Column(p, Price);
            // -- would start a comment
            Where(p, SqlFactory.Gt(new SqlUnary(SqlUnaryOp.Negate, new SqlUnary(SqlUnaryOp.Negate, price)), SqlFactory.Number(0)))
                .Should().Be("-(-entity0.unitPrice) > 0");
        }

        [Fact]
        public void ASign_IsANode_OfTheModel()
        {
            var p = P();
            SqlExpr price = SqlFactory.Column(p, Price);
            var negate = new SqlUnary(SqlUnaryOp.Negate, price);

            negate.Should().Be(new SqlUnary(SqlUnaryOp.Negate, SqlFactory.Column(p, Price)));
            negate.Should().NotBe(new SqlUnary(SqlUnaryOp.Plus, price));
            negate.GetHashCode().Should().Be(new SqlUnary(SqlUnaryOp.Negate, price).GetHashCode());
            negate.DbType.Should().Be(price.DbType);
            negate.Children.Should().Equal(price);
            negate.MapChildren(c => c).Should().BeSameAs(negate);
            ((SqlUnary)negate.MapChildren(_ => SqlFactory.Number(1))).Operand.Should().Be(SqlFactory.Number(1));

            Action noOperand = () => _ = new SqlUnary(SqlUnaryOp.Negate, null);
            noOperand.Should().Throw<ArgumentNullException>();
        }

        [Fact]
        public void TheStringOfTheLibrary_IsQuoted_WithItsQuotesDoubled()
        {
            var p = P();
            SqlExpr name = SqlFactory.Column(p, ProductName);

            Where(p, SqlFactory.Eq(name, SqlLiteral.LibraryString("%"))).Should().Be("entity0.productName = '%'");
            Where(p, SqlFactory.Eq(name, SqlLiteral.LibraryString("it's"))).Should().Be("entity0.productName = 'it''s'");
            SqlLiteral.LibraryString("%").DbType.Should().Be(System.Data.DbType.String);

            Action none = () => SqlLiteral.LibraryString(null);
            none.Should().Throw<ArgumentNullException>();
            // a caller's string is still not a literal
            Action caller = () => _ = new SqlLiteral("%");
            caller.Should().Throw<ArgumentException>();
        }
    }
}
