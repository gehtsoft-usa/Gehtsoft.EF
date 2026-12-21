using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Moq;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 2, step 1: the condition builder builds an expression of the model, and its text means what the flat text
    /// built before meant (Phase 2 plan, rules 2 and 3 of the transition).
    /// </summary>
    public class ConditionFacadeTests
    {
        private readonly IConditionBuilderInfoProvider mProvider;
        private readonly TableDescriptor mTable;

        public ConditionFacadeTests()
        {
            var provider = new Mock<IConditionBuilderInfoProvider>();
            provider.Setup(m => m.Specifics).Returns(new Sql92LanguageSpecifics());
            provider.As<ISqlColumnSource>()
                .Setup(m => m.ColumnReference(It.IsAny<TableDescriptor.ColumnInfo>(), It.IsAny<QueryBuilderEntity>()))
                .Returns<TableDescriptor.ColumnInfo, QueryBuilderEntity>((c, e) =>
                    new SqlColumnRef(new SqlTableSource(c.Table, e?.Source?.TransitionalName ?? c.Table.Name), c));
            mProvider = provider.Object;

            mTable = new TableDescriptor { Name = "t" };
            mTable.Add(new TableDescriptor.ColumnInfo { Name = "a" });
            mTable.Add(new TableDescriptor.ColumnInfo { Name = "b" });
        }

        private ConditionBuilder New() => new ConditionBuilder(mProvider);

        // ---- the model ------------------------------------------------------------------------------------

        [Fact]
        public void AComparison_IsANode_WithAParameter()
        {
            var c = New();
            c.Property(mTable[0]).Eq().Parameter("p");

            var binary = c.Expression.Should().BeOfType<SqlBinary>().Subject;
            binary.Op.Should().Be(SqlBinaryOp.Eq);
            binary.Left.Should().BeOfType<SqlColumnRef>().Which.Column.Should().BeSameAs(mTable[0], "the provider gives the column as a node");
            binary.Right.Should().Be(new SqlParam("p"));
            c.ToString().Should().Be("t.a = @p");
        }

        [Fact]
        public void In_OverParameters_IsAList()
        {
            var c = New();
            c.Property(mTable[0]).In().Parameters("x", "@y");
            var node = c.Expression.Should().BeOfType<SqlIn>().Subject;
            node.Right.Should().BeOfType<SqlValueList>().Which.Items.Should().HaveCount(2);
            c.ToString().Should().Be("t.a IN (@x, @y)");

            var single = New();
            single.Property(mTable[0]).NotIn().Parameter("x");
            single.ToString().Should().Be("t.a NOT IN (@x)");
        }

        [Fact]
        public void IsNull_AndExists()
        {
            var c = New();
            c.Property(mTable[0]).IsNull();
            c.Or().Property(mTable[1]).NotNull();
            c.ToString().Should().Be("t.a IS NULL OR t.b IS NOT NULL");

            var exists = New();
            var inner = new SelectQueryBuilder(new Sql92LanguageSpecifics(), mTable);
            inner.AddToResultset(mTable[0]);
            exists.Exists().Query(inner);
            exists.Expression.Should().BeOfType<SqlExists>();
            exists.ToString().Should().StartWith("EXISTS (SELECT ").And.EndWith(")");
        }

        [Fact]
        public void Numbers_AreLiterals()
        {
            var c = New();
            c.Property(mTable[0]).Gt().Value(5);
            c.And().Property(mTable[1]).Ls().Value(2.5);
            c.ToString().Should().Be("t.a > 5 AND t.b < 2.5");
            ((SqlBinary)((SqlLogical)c.Expression).Operands[0]).Right.Should().Be(new SqlLiteral(5));
        }

        [Fact]
        public void Functions_WrapTheSide()
        {
            var c = New();
            c.Property(mTable[0]).Upper().Eq().Parameter("p").Lower();
            var binary = (SqlBinary)c.Expression;
            binary.Left.Should().BeOfType<SqlCall>().Which.Function.Should().Be(SqlFunctionId.Upper);
            binary.Right.Should().BeOfType<SqlCall>().Which.Function.Should().Be(SqlFunctionId.Lower);
            c.ToString().Should().Be("UPPER(t.a) = LOWER(@p)");
        }

        [Fact]
        public void Aggregates_InHaving()
        {
            var c = New();
            c.Property(AggFn.Sum, mTable[0]).Gt().Value(1);
            c.And().Property(AggFn.Count, mTable[1]).Gt().Value(2);
            c.ToString().Should().Be("SUM(t.a) > 1 AND COUNT(DISTINCT t.b) > 2");
        }

        // ---- the meaning of the text --------------------------------------------------------------------------

        [Fact]
        public void AndBindsTighterThanOr_AsInTheFlatText()
        {
            var c = New();
            c.Property(mTable[0]).Eq().Parameter("p1");
            c.And().Property(mTable[1]).Eq().Parameter("p2");
            c.Or().Property(mTable[0]).Eq().Parameter("p3");
            c.AndNot().Property(mTable[1]).Eq().Parameter("p4");

            var or = c.Expression.Should().BeOfType<SqlLogical>().Subject;
            or.Op.Should().Be(SqlLogicalOp.Or);
            or.Operands.Should().HaveCount(2).And.AllBeOfType<SqlLogical>();
            c.ToString().Should().Be("t.a = @p1 AND t.b = @p2 OR t.a = @p3 AND NOT (t.b = @p4)");
        }

        [Fact]
        public void TheFirstCondition_KeepsOnlyItsNot()
        {
            var c = New();
            c.OrNot().Property(mTable[0]).Eq().Parameter("p1");
            c.ToString().Should().Be("NOT (t.a = @p1)");
        }

        [Fact]
        public void Groups_ArePutInParentheses()
        {
            var c = New();
            c.Property(mTable[0]).Eq().Parameter("p1");
            c.And(g =>
            {
                g.Property(mTable[1]).Eq().Parameter("p2");
                g.And().Property(mTable[1]).Eq().Parameter("p3");
            });
            c.OrNot(g =>
            {
                g.Property(mTable[0]).IsNull();
                g.Or().Property(mTable[1]).IsNull();
            });
            c.ToString().Should().Be("t.a = @p1 AND (t.b = @p2 AND t.b = @p3) OR NOT ((t.a IS NULL OR t.b IS NULL))");
        }

        [Fact]
        public void AGroup_OfOneStructuredCondition_NeedsNoParentheses()
        {
            var c = New();
            c.Property(mTable[0]).Eq().Parameter("p1");
            c.Or(g => g.Property(mTable[1]).Eq().Parameter("p2"));
            c.ToString().Should().Be("t.a = @p1 OR t.b = @p2");
        }

        [Fact]
        public void AnEmptyGroup_Throws()
        {
            var c = New();
            Action empty = () => c.And(_ => { });
            empty.Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.WhereBracketIsEmpty);
        }

        [Fact]
        public void AnUnknownLogicalOperation_Throws_AsBefore()
        {
            var c = New();
            c.Property(mTable[0]).Eq().Parameter("p1");
            // the condition joins the builder when it is complete, that is when the builder is read next
            Action add = () =>
            {
                c.Add(LogOp.None).Property(mTable[1]).Eq().Parameter("p2");
                _ = c.ToString();
            };
            add.Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.UnknownOperator);
        }

        [Fact]
        public void IsEmpty_AndAnOpenGroup()
        {
            var c = New();
            c.IsEmpty.Should().BeTrue();
            c.ToString().Should().BeEmpty();
            c.Expression.Should().BeNull();
            using (c.AddGroup(LogOp.And))
            {
                c.IsEmpty.Should().BeFalse("a group is open");
                c.Property(mTable[0]).Eq().Parameter("p1");
            }
            c.IsEmpty.Should().BeFalse();
        }
    }
}
