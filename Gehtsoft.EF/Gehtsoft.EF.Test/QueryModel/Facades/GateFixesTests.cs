using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Moq;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>Phase 2 gate: the scalar guard on parameter names, groups of one condition with caller text, correlated columns.</summary>
    public class GateFixesTests
    {
        private static ConditionBuilder NewCondition()
        {
            var provider = new Mock<IConditionBuilderInfoProvider>();
            provider.Setup(m => m.Specifics).Returns(new Sql92LanguageSpecifics());
            provider.Setup(m => m.GetAlias(It.IsAny<TableDescriptor.ColumnInfo>(), It.IsAny<QueryBuilderEntity>()))
                .Returns<TableDescriptor.ColumnInfo, QueryBuilderEntity>((c, e) => $"{e?.Alias ?? c.Table.Name}.{c.Name}");
            return new ConditionBuilder(provider.Object);
        }

        [Fact]
        public void ParameterNames_AreGuarded_AsWhenTheyWentThroughRaw()
        {
            if (!SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                Assert.Skip("The scalar guard is off in this configuration");
            Action one = () => NewCondition().Property(Price).Eq().Parameter("p'1");
            one.Should().Throw<ArgumentException>();
            Action list = () => NewCondition().Property(Price).In().Parameters("a", "b'");
            list.Should().Throw<ArgumentException>();
            Action fine = () => NewCondition().Property(Price).In().Parameters("a", "b");
            fine.Should().NotThrow();
        }

        [Fact]
        public void AGroupOfOneCondition_WithCallerText_KeepsItsParentheses()
        {
            ConditionBuilder c = NewCondition();
            c.Add(LogOp.And, "t.a = 1");
            c.And(g => g.Property(Price).Eq().Raw("1 OR 1 = 1"));
            c.ToString().Should().Be($"t.a = 1 AND ({Products.Name}.{Price.Name} = 1 OR 1 = 1)", "the OR stays inside the group, as before");
        }

        [Fact]
        public void AGroupOfOneCondition_WithANameOnly_NeedsNoParentheses()
        {
            ConditionBuilder c = NewCondition();
            c.Add(LogOp.And, "t.a = 1");
            c.Or(g => g.Property(Price).Gt().Parameter("p"));
            c.ToString().Should().Be($"t.a = 1 OR {Products.Name}.{Price.Name} > @p");
        }

        [Fact]
        public void ACorrelatedColumnWithoutAlias_GetsNoGeneratedName()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder outer = connection.GetSelectQueryBuilder(Categories);
            SelectQueryBuilder inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(CategoryName, outer.Entities[0]);
            // alone it refers to a table of another query, which throws (Phase 4, step 7); inside its query it compiles
            ((Action)(() => inner.PrepareQuery())).Should().Throw<InvalidOperationException>();
            outer.AddToResultset(inner, System.Data.DbType.String, "cn");
            outer.PrepareQuery();
            outer.Query.Should().Contain($"(SELECT {outer.Entities[0].Alias}.{CategoryName.Name} FROM ").And.NotContain(" AS column");
            inner.Resultset[0].Expression.Should().Be($"{outer.Entities[0].Alias}.{CategoryName.Name}");
        }
    }
}
