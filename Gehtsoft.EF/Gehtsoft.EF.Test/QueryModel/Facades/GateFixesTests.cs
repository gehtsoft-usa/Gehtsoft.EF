using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Moq;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>Phase 2 gate: the scalar guard on parameter names, groups of one condition, correlated columns.</summary>
    public class GateFixesTests
    {
        private static ConditionBuilder NewCondition()
        {
            var provider = new Mock<IConditionBuilderInfoProvider>();
            provider.Setup(m => m.Specifics).Returns(new Sql92LanguageSpecifics());
            provider.As<ISqlColumnSource>()
                .Setup(m => m.ColumnReference(It.IsAny<TableDescriptor.ColumnInfo>(), It.IsAny<QueryBuilderEntity>()))
                .Returns<TableDescriptor.ColumnInfo, QueryBuilderEntity>((c, e) =>
                    new SqlColumnRef(new SqlTableSource(c.Table, e?.Source?.TransitionalName ?? c.Table.Name), c));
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
        public void AGroupOfOneCondition_WithANameOnly_NeedsNoParentheses()
        {
            ConditionBuilder c = NewCondition();
            c.Property(Price).Eq().Parameter("a");
            c.Or(g => g.Property(Price).Gt().Parameter("p"));
            c.ToString().Should().Be($"{Products.Name}.{Price.Name} = @a OR {Products.Name}.{Price.Name} > @p");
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
            outer.Query.Should().Contain($"(SELECT {outer.SourceName(0)}.{CategoryName.Name} FROM ").And.NotContain(" AS column");
            inner.ResultColumn(0).Node.Should().Be(outer.Column(CategoryName));
        }
    }
}
