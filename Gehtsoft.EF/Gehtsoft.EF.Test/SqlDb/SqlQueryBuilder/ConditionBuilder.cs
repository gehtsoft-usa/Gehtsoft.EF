using System;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.SqlParser;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Moq;
using Xunit;

#pragma warning disable CA1822 // Mark members as static

namespace Gehtsoft.EF.Test.SqlDb.SqlQueryBuilder
{
    public class Condition
    {
        protected readonly TableDescriptor mTable1, mTable2;
        protected readonly IConditionBuilderInfoProvider mProvider;

        // The fillers of the tests of the operators (Phase 8, P3): a true and a false comparison in place of the text
        // TRUE and FALSE, which the assertions read by their operators (EQ_OP, NEQ_OP), and the columns a, b, c, d.
        private static SqlExpr True => SqlExpressions.Eq(SqlExpressions.Number(1), SqlExpressions.Number(1));
        private static SqlExpr False => SqlExpressions.Neq(SqlExpressions.Number(1), SqlExpressions.Number(1));

        private static readonly TableDescriptor gLetters = new TableDescriptor("t", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "a" },
            new TableDescriptor.ColumnInfo { Name = "b" },
            new TableDescriptor.ColumnInfo { Name = "c" },
            new TableDescriptor.ColumnInfo { Name = "d" },
        });

        private static SqlExpr Letter(string name) => new SelectQueryBuilder(new Sql92LanguageSpecifics(), gLetters).Column(gLetters[name]);

        public Condition()
        {
            Mock<IConditionBuilderInfoProvider> mockProvider = new Mock<IConditionBuilderInfoProvider>();
            mockProvider.Setup(m => m.Specifics).Returns(new Sql92LanguageSpecifics());
            mockProvider.Setup(m => m.GetAlias(It.IsAny<TableDescriptor.ColumnInfo>(), It.IsAny<QueryBuilderEntity>()))
                .Returns<TableDescriptor.ColumnInfo, QueryBuilderEntity>((c, e) =>
                {
                    var alias = (e?.Alias) ?? c.Table.Name;
                    return $"{alias}.{c.Name}";
                });

            mProvider = mockProvider.Object;

            mTable1 = new TableDescriptor()
            {
                Name = "table1",
            };

            mTable1.Add(new TableDescriptor.ColumnInfo()
            {
                Name = "col1",
            });

            mTable1.Add(new TableDescriptor.ColumnInfo()
            {
                Name = "col2",
            });

            mTable2 = new TableDescriptor()
            {
                Name = "table1",
            };

            mTable2.Add(new TableDescriptor.ColumnInfo()
            {
                Name = "cola",
            });

            mTable2.Add(new TableDescriptor.ColumnInfo()
            {
                Name = "colb",
            });
        }

        [Fact]
        public void Property()
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Property(mTable1[0]);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col1");
        }

        [Fact]
        public void PropertyWithEntity()
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Property(mTable1[0], new QueryBuilderEntity(mProvider));

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col1");
        }

        [Theory]
        [InlineData(AggFn.Avg, "AVG")]
        [InlineData(AggFn.Max, "MAX")]
        [InlineData(AggFn.Min, "MIN")]
        [InlineData(AggFn.Sum, "SUM")]
        public void Property_AggFn(AggFn aggFn, string expected)
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Property(aggFn, mTable1[0]);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeCallExpression(expected);

            expr.ExprFnCallArg(0)
                .Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col1");
        }

        [Fact]
        public void Parameter()
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Parameter("a");

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeParamExpression()
                .And.HaveParamName("a");
        }

        [Fact]
        public void Parameters()
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Property(mTable1[0]).In().Parameters(new string[] { "a", "b", "c" });

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeOpExpression("IN_OP");

            expr.ExprOpArg(0)
                .Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col1");

            var l = expr.ExprOpArg(1).Children;
            l.Should().HaveCount(3);

            l[0].Should().BeParamExpression().And.HaveParamName("a");
            l[1].Should().BeParamExpression().And.HaveParamName("b");
            l[2].Should().BeParamExpression().And.HaveParamName("c");
        }

        [Theory]
        [InlineData(CmpOp.Eq, "EQ_OP")]
        [InlineData(CmpOp.Neq, "NEQ_OP")]
        [InlineData(CmpOp.Ls, "LT_OP")]
        [InlineData(CmpOp.Le, "LE_OP")]
        [InlineData(CmpOp.Gt, "GT_OP")]
        [InlineData(CmpOp.Ge, "GE_OP")]
        [InlineData(CmpOp.Like, "LIKE_OP")]
        public void BinaryOp(CmpOp op, string expectedOp)
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Expression(SqlExpressions.Number(1)).Is(op).Expression(SqlExpressions.Number(2));

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression(expectedOp);

            expr.ExprOpArg(0).Should().BeConstant(1);
            expr.ExprOpArg(1).Should().BeConstant(2);
        }

        [Theory]
        [InlineData(nameof(CmpOp.Eq), "EQ_OP")]
        [InlineData(nameof(CmpOp.Neq), "NEQ_OP")]
        [InlineData(nameof(CmpOp.Ls), "LT_OP")]
        [InlineData(nameof(CmpOp.Le), "LE_OP")]
        [InlineData(nameof(CmpOp.Gt), "GT_OP")]
        [InlineData(nameof(CmpOp.Ge), "GE_OP")]
        [InlineData(nameof(CmpOp.Like), "LIKE_OP")]
        public void BinaryOp_ByExtension(string op, string expectedOp)
        {
            var builder = new ConditionBuilder(mProvider);
            var sb = builder.Expression(SqlExpressions.Number(1));
            var m = typeof(SingleConditionBuilderExtension).GetMethod(op);
            m.Should().NotBeNull()
                .And.Subject.GetParameters()
                    .Should().HaveCount(1)
                    .And.Subject.As<ParameterInfo[]>()[0].ParameterType
                        .Should().Be(typeof(SingleConditionBuilder));

            m.Invoke(null, new object[] { sb });
            sb.Expression(SqlExpressions.Number(2));

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression(expectedOp)
                .And.BeBinaryOp();

            expr.ExprOpArg(0).Should().BeConstant(1);
            expr.ExprOpArg(1).Should().BeConstant(2);
        }

        [Theory]
        [InlineData(CmpOp.IsNull, "NULL_OP")]
        [InlineData(CmpOp.NotNull, "NOT_NULL_OP")]
        public void Unart(CmpOp op, string expectedOp)
        {
            var builder = new ConditionBuilder(mProvider);
            builder.Expression(SqlExpressions.Number(1)).Is(op);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeOpExpression(expectedOp)
                .And.BeUnaryOp();

            expr.ExprOpArg(0).Should().BeConstant(1);
        }

        [Theory]
        [InlineData(nameof(CmpOp.IsNull), "NULL_OP")]
        [InlineData(nameof(CmpOp.NotNull), "NOT_NULL_OP")]
        public void Unart_ByExension(string op, string expectedOp)
        {
            var builder = new ConditionBuilder(mProvider);
            var sb = builder.Expression(SqlExpressions.Number(1));

            var m = typeof(SingleConditionBuilderExtension).GetMethod(op);
            m.Should().NotBeNull()
                .And.Subject.GetParameters()
                    .Should().HaveCount(1)
                    .And.Subject.As<ParameterInfo[]>()[0].ParameterType
                        .Should().Be(typeof(SingleConditionBuilder));

            m.Invoke(null, new object[] { sb });

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeOpExpression(expectedOp)
                .And.BeUnaryOp();

            expr.ExprOpArg(0).Should().BeConstant(1);
        }

        [Theory]
        [InlineData(CmpOp.In, true, "IN_OP")]
        [InlineData(CmpOp.NotIn, true, "NOT_IN_OP")]
        [InlineData(CmpOp.Exists, false, "EXISTS_OP")]
        [InlineData(CmpOp.NotExists, false, "NOT_EXISTS_OP")]
        public void QueryOp(CmpOp op, bool hasLeft, string expectedOp)
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(mTable2);
            select.AddToResultset(mTable2[0]);

            var builder = new ConditionBuilder(mProvider);
            (hasLeft ? builder.Expression(SqlExpressions.Number(1)) : builder.And()).Is(op).Query(select);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression(expectedOp);

            var arg = expr.ExprOpArg(hasLeft ? 1 : 0);
            arg.Should().BeSubquery();
        }

        [Theory]
        [InlineData(nameof(CmpOp.In), true, "IN_OP")]
        [InlineData(nameof(CmpOp.NotIn), true, "NOT_IN_OP")]
        [InlineData(nameof(CmpOp.Exists), false, "EXISTS_OP")]
        [InlineData(nameof(CmpOp.NotExists), false, "NOT_EXISTS_OP")]
        public void QueryOp_ByExtension(string op, bool hasLeft, string expectedOp)
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(mTable2);
            select.AddToResultset(mTable2[0]);

            var builder = new ConditionBuilder(mProvider);
            SingleConditionBuilder sb;

            if (hasLeft)
                sb = builder.Expression(SqlExpressions.Number(1));
            else
                sb = builder.And();

            var m = typeof(SingleConditionBuilderExtension).GetMethod(op);

            m.Should().NotBeNull()
              .And.Subject.GetParameters()
                  .Should().HaveCount(1)
                  .And.Subject.As<ParameterInfo[]>()[0].ParameterType
                      .Should().Be(typeof(SingleConditionBuilder));

            m.Invoke(null, new[] { sb });

            sb.Query(select);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression(expectedOp);

            var arg = expr.ExprOpArg(hasLeft ? 1 : 0);
            arg.Should().BeSubquery();
        }

        [Theory]
        [InlineData(SqlFunctionId.Abs, "ABS")]
        [InlineData(SqlFunctionId.Upper, "UPPER")]
        [InlineData(SqlFunctionId.Lower, "LOWER")]
        [InlineData(SqlFunctionId.Trim, "TRIM")]
        [InlineData(SqlFunctionId.TrimLeft, "LTRIM")]
        [InlineData(SqlFunctionId.TrimRight, "RTRIM")]
        [InlineData(SqlFunctionId.Round, "ROUND")]
        [InlineData(SqlFunctionId.Year, "YEAR")]
        [InlineData(SqlFunctionId.Month, "MONTH")]
        [InlineData(SqlFunctionId.Day, "DAY")]
        [InlineData(SqlFunctionId.Hour, "HOUR")]
        [InlineData(SqlFunctionId.Minute, "MINUTE")]
        [InlineData(SqlFunctionId.Second, "SECOND")]
        [InlineData(SqlFunctionId.Length, "LENGTH")]
        [InlineData(SqlFunctionId.Max, "MAX")]
        [InlineData(SqlFunctionId.Min, "MIN")]
        [InlineData(SqlFunctionId.Avg, "AVG")]
        [InlineData(SqlFunctionId.Count, "COUNT")]
        public void WrapLeft(SqlFunctionId function, string expectedFunction)
        {
            var builder = new ConditionBuilder(mProvider);

            builder.And()
                .Property(mTable1[1]).Wrap(function)
                .Gt().Value(2);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.ExprOp().Should().Be("GT_OP");

            var l = expr.ExprOpArg(0);

            l.Should().BeCallExpression(expectedFunction);

            var a = l.ExprFnCallArg(0);

            a.Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col2");

            expr.ExprOpArg(1)
                .Should().BeConstant(2);
        }

        [Theory]
        [InlineData(SqlFunctionId.Abs, "ABS")]
        [InlineData(SqlFunctionId.Upper, "UPPER")]
        [InlineData(SqlFunctionId.Lower, "LOWER")]
        [InlineData(SqlFunctionId.Trim, "TRIM")]
        [InlineData(SqlFunctionId.TrimLeft, "LTRIM")]
        [InlineData(SqlFunctionId.TrimRight, "RTRIM")]
        [InlineData(SqlFunctionId.Round, "ROUND")]
        [InlineData(SqlFunctionId.Year, "YEAR")]
        [InlineData(SqlFunctionId.Month, "MONTH")]
        [InlineData(SqlFunctionId.Day, "DAY")]
        [InlineData(SqlFunctionId.Hour, "HOUR")]
        [InlineData(SqlFunctionId.Minute, "MINUTE")]
        [InlineData(SqlFunctionId.Second, "SECOND")]
        [InlineData(SqlFunctionId.Max, "MAX")]
        [InlineData(SqlFunctionId.Min, "MIN")]
        [InlineData(SqlFunctionId.Avg, "AVG")]
        [InlineData(SqlFunctionId.Count, "COUNT")]
        public void WrapRight(SqlFunctionId function, string expectedFunction)
        {
            var builder = new ConditionBuilder(mProvider);
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = false;
            using var delayed = new DelayedAction(() => SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = true);

            builder.And()
                .Value("a")
                .Gt()
                .Property(mTable1[1]).Wrap(function);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression("GT_OP")
                .And.ItsParameter(0, p => p.Should().BeConstant("a"))
                .And.ItsParameter(1, p =>
                    p.Should().BeCallExpression(expectedFunction)
                              .And.ItsParameter(0, p =>
                                    p.Should().BeFieldExpression()
                                              .And.HaveFieldAlias("table1")
                                              .And.HaveFieldName("col2")));
        }

        [Theory]
        [InlineData(nameof(SingleConditionBuilderExtension.Abs), "ABS")]
        [InlineData(nameof(SingleConditionBuilderExtension.Upper), "UPPER")]
        [InlineData(nameof(SingleConditionBuilderExtension.Lower), "LOWER")]
        [InlineData(nameof(SingleConditionBuilderExtension.Trim), "TRIM")]
        [InlineData(nameof(SingleConditionBuilderExtension.Round), "ROUND", 0)]
        [InlineData(nameof(SingleConditionBuilderExtension.Left), "LEFT", 5)]
        [InlineData(nameof(SingleConditionBuilderExtension.Year), "YEAR")]
        [InlineData(nameof(SingleConditionBuilderExtension.Month), "MONTH")]
        [InlineData(nameof(SingleConditionBuilderExtension.Day), "DAY")]
        [InlineData(nameof(SingleConditionBuilderExtension.Hour), "HOUR")]
        [InlineData(nameof(SingleConditionBuilderExtension.Minute), "MINUTE")]
        [InlineData(nameof(SingleConditionBuilderExtension.Second), "SECOND")]
        [InlineData(nameof(SingleConditionBuilderExtension.Length), "LENGTH")]
        [InlineData(nameof(SingleConditionBuilderExtension.Max), "MAX")]
        [InlineData(nameof(SingleConditionBuilderExtension.Min), "MIN")]
        [InlineData(nameof(SingleConditionBuilderExtension.Avg), "AVG")]
        public void WrapViaExension(string function, string expectedFunction, object additionalArg = null)
        {
            var builder = new ConditionBuilder(mProvider);

            var m = typeof(SingleConditionBuilderExtension).GetMethod(function);
            m.Should().NotBeNull()
                .And.Subject.GetParameters()
                    .Should().HaveCount(additionalArg == null ? 1 : 2)
                    .And.Subject.As<ParameterInfo[]>()[0].ParameterType
                        .Should().Be(typeof(SingleConditionBuilder));

            var sb = builder.And().Property(mTable1[1]);
            sb = (SingleConditionBuilder)m.Invoke(null, additionalArg == null ? new object[] { sb } : new object[] { sb, additionalArg });
            sb.Gt().Value(2);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.ExprOp().Should().Be("GT_OP");

            var l = expr.ExprOpArg(0);

            l.Should().BeCallExpression(expectedFunction);

            var a = l.ExprFnCallArg(0);

            a.Should().BeFieldExpression()
                .And.HaveFieldAlias("table1")
                .And.HaveFieldName("col2");

            expr.ExprOpArg(1)
                .Should().BeConstant(2);
        }

        [Fact]
        public void CountLeft()
        {
            var builder = new ConditionBuilder(mProvider);
            builder.And()
                .Count()
                .Gt().Value(2);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeOpExpression("GT_OP")
                .And.ItsParameter(0, p => p.Should().BeCountAllCall())
                .And.ItsParameter(1, p => p.Should().BeConstant(2));
        }

        [Fact]
        public void CountRight()
        {
            var builder = new ConditionBuilder(mProvider);
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = false;
            using var delayed = new DelayedAction(() => SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = true);

            builder.And()
                .Value("a")
                .Gt()
                .Count();

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should()
                .BeOpExpression("GT_OP")
                .And.ItsParameter(0, p => p.Should().BeConstant("a"))
                .And.ItsParameter(1, p => p.Should().BeCountAllCall());
        }

        private void Invoke(string name, ConditionBuilder builder)
        {
            var method = this.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            method.Should()
                .NotBeNull()
                .And.Subject.GetParameters().Should()
                    .HaveCount(1)
                    .And.Subject.As<ParameterInfo[]>()[0].ParameterType
                        .Should().Be(typeof(ConditionBuilder));
            method.Invoke(this, new object[] { builder });
        }

        private void And_IsDefault_Direct(ConditionBuilder builder) => builder.Expression(SqlExpressions.Gt(Letter("a"), Letter("b")));
        private void And_IsDefault_Extension(ConditionBuilder builder) => builder.Expression(Letter("a")).Is(CmpOp.Gt).Expression(Letter("b"));

        [Theory]
        [InlineData(nameof(And_IsDefault_Direct))]
        [InlineData(nameof(And_IsDefault_Extension))]
        public void LogOp_And_IsDefault(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.ExprOp().Should().Be("GT_OP");

            builder.Expression(SqlExpressions.Le(Letter("c"), Letter("d")));
            expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression("AND_OP")
                .And.ItsParameter(0, p =>
                    p.Should().BeOpExpression("GT_OP")
                        .And.ItsParameter(0, p => p.Should().BeFieldExpression().And.HaveFieldName("a"))
                        .And.ItsParameter(1, p => p.Should().BeFieldExpression().And.HaveFieldName("b")))
                .And.ItsParameter(1, p =>
                    p.Should().BeOpExpression("LE_OP")
                        .And.ItsParameter(0, p => p.Should().BeFieldExpression().And.HaveFieldName("c"))
                        .And.ItsParameter(1, p => p.Should().BeFieldExpression().And.HaveFieldName("d")));
        }

        private void FirstAnd_ShouldBeIgnored_Direct(ConditionBuilder builder) => builder.Add(LogOp.And, True);
        private void FirstAnd_ShouldBeIgnored_Extension(ConditionBuilder builder) => builder.And().Expression(True);
        private void FirstOr_ShouldBeIgnored_Direct(ConditionBuilder builder) => builder.Add(LogOp.Or, True);
        private void FirstOr_ShouldBeIgnored_Extension(ConditionBuilder builder) => builder.Or().Expression(True);

        [Theory]
        [InlineData(nameof(FirstAnd_ShouldBeIgnored_Direct))]
        [InlineData(nameof(FirstAnd_ShouldBeIgnored_Extension))]
        [InlineData(nameof(FirstOr_ShouldBeIgnored_Direct))]
        [InlineData(nameof(FirstOr_ShouldBeIgnored_Extension))]
        public void First_ShouldBeIgnored(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();
            expr.Should().BeOpExpression("EQ_OP");
        }

        private void SecondAnd_ShouldBeAdded_Direct(ConditionBuilder builder)
        {
            builder.Add(LogOp.And, False);
            builder.Add(LogOp.And, True);
        }

        private void SecondAnd_ShouldBeAdded_Extension1(ConditionBuilder builder)
        {
            builder.And().Expression(False);
            builder.And().Expression(True);
        }

        private void SecondAnd_ShouldBeAdded_Extension2(ConditionBuilder builder)
        {
            builder.And()
                .Expression(False)
                .And().Expression(True);
        }

        private void SecondAnd_ShouldBeAdded_Extension3(ConditionBuilder builder)
        {
            builder.And()
                .Expression(False)
                .And(g => g.Expression(True));
        }

        [Theory]
        [InlineData(nameof(SecondAnd_ShouldBeAdded_Direct))]
        [InlineData(nameof(SecondAnd_ShouldBeAdded_Extension1))]
        [InlineData(nameof(SecondAnd_ShouldBeAdded_Extension2))]
        [InlineData(nameof(SecondAnd_ShouldBeAdded_Extension3))]
        public void SecondAnd_ShouldBeAdded(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression("AND_OP")
                .And.ItsParameter(0, p => p.Should().BeOpExpression("NEQ_OP"))
                .And.ItsParameter(1, p => p.Should().BeOpExpression("EQ_OP"));
        }

        private void SecondOr_ShouldBeAdded_Direct(ConditionBuilder builder)
        {
            builder.Add(LogOp.Or, False);
            builder.Add(LogOp.Or, True);
        }

        private void SecondOr_ShouldBeAdded_Extension1(ConditionBuilder builder)
        {
            builder.Or().Expression(False);
            builder.Or().Expression(True);
        }

        private void SecondOr_ShouldBeAdded_Extension2(ConditionBuilder builder)
        {
            builder.Or().Expression(False)
                .Or().Expression(True);
        }

        private void SecondOr_ShouldBeAdded_Extension3(ConditionBuilder builder)
        {
            builder.Or().Expression(False)
                .Or(g => g.Expression(True));
        }

        [Theory]
        [InlineData(nameof(SecondOr_ShouldBeAdded_Direct))]
        [InlineData(nameof(SecondOr_ShouldBeAdded_Extension1))]
        [InlineData(nameof(SecondOr_ShouldBeAdded_Extension2))]
        [InlineData(nameof(SecondOr_ShouldBeAdded_Extension3))]
        public void SecondOr_ShouldBeAdded(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();
            expr.Should().BeOpExpression("OR_OP")
                .And.ItsParameter(0, p => p.Should().BeOpExpression("NEQ_OP"))
                .And.ItsParameter(1, p => p.Should().BeOpExpression("EQ_OP"));
        }

        private void Not_FirstArg1_Direct(ConditionBuilder builder) => builder.Add(LogOp.Not, True);
        private void Not_FirstArg1_Extension(ConditionBuilder builder) => builder.Not().Expression(True);
        private void Not_FirstArg1_ViaGroup(ConditionBuilder builder) => builder.Add(LogOp.Not, g => g.Expression(True));
        private void Not_FirstArg2_Direct(ConditionBuilder builder) => builder.Add(LogOp.Not | LogOp.And, True);
        private void Not_FirstArg2_Extension1(ConditionBuilder builder) => builder.AndNot().Expression(True);
        private void Not_FirstArg2_Extension2(ConditionBuilder builder) => builder.OrNot().Expression(True);

        [Theory]
        [InlineData(nameof(Not_FirstArg1_Direct))]
        [InlineData(nameof(Not_FirstArg1_Extension))]
        [InlineData(nameof(Not_FirstArg1_ViaGroup))]
        [InlineData(nameof(Not_FirstArg2_Direct))]
        [InlineData(nameof(Not_FirstArg2_Extension1))]
        [InlineData(nameof(Not_FirstArg2_Extension2))]

        public void Not_FirstArg1(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression("NOT_OP")
                .And.ItsParameter(0, p => p.Should().BeOpExpression("EQ_OP"));
        }

        private void Not_FirstArg3_Direct(ConditionBuilder builder)
        {
            builder.Add(LogOp.And | LogOp.Not, True);
            builder.Add(LogOp.And, False);
        }

        private void Not_FirstArg3_Extension(ConditionBuilder builder)
        {
            builder.Not().Expression(True)
                .And().Expression(False);
        }

        [Theory]
        [InlineData(nameof(Not_FirstArg3_Direct))]
        [InlineData(nameof(Not_FirstArg3_Extension))]
        public void LogOp_Not_FirstArg3(string method)
        {
            var builder = new ConditionBuilder(mProvider);

            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression("AND_OP")
                .And.ItsParameter(0, p =>
                        p.Should().BeOpExpression("NOT_OP")
                                  .And.ItsParameter(0, p => p.Should().BeOpExpression("EQ_OP")))
                .And.ItsParameter(1, p => p.Should().BeOpExpression("NEQ_OP"));
        }

        private void Not_SecondArg1_Direct(ConditionBuilder builder)
        {
            builder.Add(LogOp.And, True);
            builder.Add(LogOp.And | LogOp.Not, False);
        }

        private void Not_SecondArg1_Extension(ConditionBuilder builder)
        {
            builder.Expression(True)
                .AndNot().Expression(False);
        }

        private void Not_SecondArg2_Direct(ConditionBuilder builder)
        {
            builder.Add(LogOp.And, True);
            builder.Add(LogOp.Or | LogOp.Not, False);
        }

        private void Not_SecondArg2_Extension(ConditionBuilder builder)
        {
            builder.Expression(True)
                .OrNot().Expression(False);
        }

        private void Not_SecondArg2_ViaGroup(ConditionBuilder builder)
        {
            builder.Expression(True)
                .AndNot(g => g.Expression(False));
        }

        [Theory]
        [InlineData(nameof(Not_SecondArg1_Direct), "AND_OP")]
        [InlineData(nameof(Not_SecondArg1_Extension), "AND_OP")]
        [InlineData(nameof(Not_SecondArg2_ViaGroup), "AND_OP")]
        [InlineData(nameof(Not_SecondArg2_Direct), "OR_OP")]
        [InlineData(nameof(Not_SecondArg2_Extension), "OR_OP")]
        public void Not_SecondArg1(string method, string op)
        {
            var builder = new ConditionBuilder(mProvider);
            Invoke(method, builder);

            var expr = ("DEBUG " + builder.ToString()).ParseSql().Statement(0).DebugExpr();

            expr.Should().BeOpExpression(op)
                .And.ItsParameter(0, p => p.Should().BeOpExpression("EQ_OP"))
                .And.ItsParameter(1, p =>
                    p.Should().BeOpExpression("NOT_OP")
                              .And.ItsParameter(0, p => p.Should().BeOpExpression("NEQ_OP")));
        }

        [Fact]
        public void ClosingEmptyGroup()
        {
            var builder = new ConditionBuilder(mProvider);
            ((Action)(() => builder.And(g => { }))).Should().Throw<EfSqlException>();
        }

        [Fact]
        public void Terminate_SingleBuilder_ByQueryDirectUsage()
        {
            using var connection = new DummySqlConnection();
            var builder = connection.GetSelectQueryBuilder(mTable1);
            builder.Where.Expression(True);

            builder.PrepareQuery();
            var select = (builder.Query).ParseSql().SelectStatement();
            select.SelectWhere().Should().NotBeNull();
            select.SelectWhere().ClauseCondition().ExprOp().Should().Be("EQ_OP");
        }

        [Fact]
        public void Terminate_SingleBuilder_BySubQueryUsage()
        {
            using var connection = new DummySqlConnection();
            var builder1 = connection.GetSelectQueryBuilder(mTable1);
            builder1.Where.Expression(True);
            var builder2 = connection.GetSelectQueryBuilder(mTable2);
            builder2.Where.Exists().Query(builder1);
            builder2.PrepareQuery();

            var select = (builder2.Query).ParseSql().SelectStatement();
            select.SelectWhere().Should().NotBeNull();

            select.SelectWhere().Should().NotBeNull();
            select.SelectWhere().ClauseCondition().ExprOp().Should().Be("EXISTS_OP");

            var subselect = select.SelectWhere().ClauseCondition().ExprOpArg(0);
            subselect.SelectWhere().ClauseCondition().ExprOp().Should().Be("EQ_OP");
        }

        [Fact]
        public void Terminate_SingleBuilder_ByAnotherCondition()
        {
            using var connection = new DummySqlConnection();
            var builder = connection.GetSelectQueryBuilder(mTable1);

            builder.Where.Expression(True)
                .And().Expression(False);

            builder.PrepareQuery();
            var select = (builder.Query).ParseSql().SelectStatement();

            select.SelectWhere().Should().NotBeNull();
            var expr = select.SelectWhere().ClauseCondition();

            expr.ExprOp().Should().Be("AND_OP");
            expr.ExprOpArg(0).ExprOp().Should().Be("EQ_OP");
            expr.ExprOpArg(1).ExprOp().Should().Be("NEQ_OP");
        }

        [Fact]
        public void Terminate_SingleBuilder_ByGroups()
        {
            using var connection = new DummySqlConnection();
            var builder = connection.GetSelectQueryBuilder(mTable1);
            builder.Where.Expression(True)
                .OrNot(g => g.Expression(False));
            builder.PrepareQuery();
            var select = (builder.Query).ParseSql().SelectStatement();

            select.SelectWhere().Should().NotBeNull();
            var expr = select.SelectWhere().ClauseCondition();

            expr.ExprOp().Should().Be("OR_OP");
            expr.ExprOpArg(0).ExprOp().Should().Be("EQ_OP");
            expr.ExprOpArg(1).ExprOp().Should().Be("NOT_OP");
            expr.ExprOpArg(1).ExprOpArg(0).ExprOp().Should().Be("NEQ_OP");
        }
    }
}



