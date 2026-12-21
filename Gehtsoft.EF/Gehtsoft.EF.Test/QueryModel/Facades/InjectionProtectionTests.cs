using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.PublicApi;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 9 step 5 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md, design §12): the builders take no text, so the
    /// check of string literals applies to a query made from text only. The names a caller gives (a result column, a
    /// parameter) must be identifiers whatever the policy; a statement gets only the caller's parameters it uses.
    /// </summary>
    [Collection(nameof(InjectionPolicyCollection))]
    public sealed class InjectionProtectionTests : IDisposable
    {
        private readonly bool mPolicy = SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries;

        public void Dispose() => SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = mPolicy;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AResultColumnName_ThatIsNotAnIdentifier_IsRefused_WhateverThePolicy(bool policy)
        {
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = policy;
            using var connection = new DummySqlConnection();
            SelectQueryBuilder Select() => connection.GetSelectQueryBuilder(Products);
            ((Action)(() => Select().AddToResultset(Price, "a'b"))).Should().Throw<ArgumentException>();
            ((Action)(() => Select().AddToResultset(Price, "a; drop table x"))).Should().Throw<ArgumentException>();
            ((Action)(() => Select().AddToResultset(AggFn.Count, "c\"d"))).Should().Throw<ArgumentException>();
            ((Action)(() => Select().AddToResultset(Products, "p--"))).Should().Throw<ArgumentException>();
            ((Action)(() => Select().AddToResultset(Db.SqlDb.QueryModel.SqlExpressions.Number(1), "1x"))).Should().Throw<ArgumentException>();
            // a modifier letter that looks like an apostrophe
            ((Action)(() => Select().AddToResultset(Price, "a\u02BCb"))).Should().Throw<ArgumentException>();
            ((Action)(() => Select().AddToResultset(Price, "[my col]"))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void AResultColumnName_WithDollarSigns_IsAnIdentifier()
        {
            // the names OData makes for the columns of an expanded entity
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            select.AddToResultset(Price, "Product$$$unitPrice");
            select.AddToResultset(Products, "_$0_$1_Product$$$");
            select.AddToResultset(ProductName, "\u0438\u043c\u044f");    // a word of another alphabet
            select.PrepareQuery();
            select.Query.Should().Contain("Product$$$unitPrice");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AParameterName_ThatIsNotAnIdentifier_IsRefused_WhateverThePolicy(bool policy)
        {
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = policy;
            using var connection = new DummySqlConnection();
            ((Action)(() => connection.GetSelectQueryBuilder(Products).Where.Property(Price).Eq().Parameter("p'1"))).Should().Throw<ArgumentException>();
            ((Action)(() => connection.GetSelectQueryBuilder(Products).Where.Property(Price).In().Parameters("a", "b c"))).Should().Throw<ArgumentException>();
            ((Action)(() => connection.GetUpdateQueryBuilder(Products).AddUpdateColumn(Price, "p;"))).Should().Throw<ArgumentException>();

            Action entity = () =>
            {
                using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
                query.Where.Property(nameof(QmxaRow.Name)).Eq().Parameter("n'");
            };
            entity.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void AParameterName_MayCarryThePrefixOfTheDialect()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            select.Where.Property(Price).Eq().Parameter("@p");
            select.PrepareQuery();
            select.Query.Should().Contain("@p");
        }

        [Fact]
        public void ASubqueryWithAStringLiteralOfTheLibrary_IsEmbedded()
        {
            // the text of the subquery has the JSON path as a literal; it was refused when its text was checked
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            var inner = connection.GetSelectQueryBuilder(Products);
            inner.AddToResultset(Price);
            inner.Where.JsonValue(ProductName, "$.a", DbType.Int32).Eq().Parameter("a");
            var outer = connection.GetSelectQueryBuilder(Products);
            outer.Where.Property(Price).In().Query(inner);
            outer.PrepareQuery();
            outer.Query.Should().Contain("'$.a'");
        }

        [Fact]
        public void TheQueryAsText_IsStillChecked_UnderThePolicy()
        {
            using var connection = new DummySqlConnection();
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = true;
            ((Action)(() => connection.GetQuery("select * from a where a.a = 'x'"))).Should().Throw<ArgumentException>();
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = false;
            ((Action)(() => connection.GetQuery("select * from a where a.a = 'x'"))).Should().NotThrow();
        }

        [Fact]
        public void AnEmbeddedSelect_BringsOnlyTheParametersItUses()
        {
            using var connection = new DummySqlConnection();
            using var inner = connection.GetSelectEntitiesQueryBase<QmxaRow>();
            inner.AddToResultset(nameof(QmxaRow.Id));
            inner.Where.Property(nameof(QmxaRow.Name)).Eq().Parameter("used");
            inner.BindParam("used", "a");
            inner.BindParam("unused", "b");

            using var outer = connection.GetSelectEntitiesQuery<QmxaRow>();
            outer.Where.Property(nameof(QmxaRow.Id)).In().Query(inner);

            outer.Query.ObservedParameters().Select(p => p.Name).Should().Equal("used");
        }

        [Fact]
        public void AStatementOfAPlan_BindsOnlyTheCallersParametersItNames()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Products);
            select.Where.Property(Price).Eq().Parameter("used");
            using var statement = connection.GetQuery(select);

            using var caller = connection.GetQuery("command");
            caller.BindParam("unused", 1);
            caller.BindParam("used", 2);

            statement.BindParametersItUses(caller);
            statement.ObservedParameters().Select(p => p.Name).Should().Equal("used");
        }
    }

    // the tests that change the injection policy, a singleton, do not run alongside each other
    [CollectionDefinition(nameof(InjectionPolicyCollection), DisableParallelization = true)]
    public sealed class InjectionPolicyCollection
    {
    }
}
