using System;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Moq;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>Phase 4 step 5: a rule of the binder holds the column it reads; the compiled command gives its ordinal.</summary>
    public class ResultColumnBindingTests
    {
        private static IPropertyAccessor Property(string name) => AllEntities.Get<QmmvOwner>().TableDescriptor[name].PropertyAccessor;

        [Fact]
        public void TheRulesOfAnEntitySelect_HoldTheColumnsOfTheResult()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmmvOwner>();
            query.PrepareQuery();

            var builder = (SelectEntityQueryBuilder)query.EntityQueryBuilder;
            CompiledCommand command = builder.QueryBuilder.Compiled;
            builder.Binder.Rules.Should().NotBeEmpty();
            builder.Binder.Rules.Should().AllSatisfy(rule => rule.Column.Should().NotBeNull());

            builder.Binder.Resolve(command);
            foreach (var rule in builder.Binder.Rules)
                rule.ColumnIndex.Should().Be(command.ResultColumns.Single(c => ReferenceEquals(c.Root, rule.Column)).Ordinal);
        }

        [Fact]
        public void AColumnOfTheBuilder_IsOneObject_InEveryStatementBuiltFromIt()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmmvOwner>();
            var select = query.SelectBuilder;

            select.BuildStatement(true).Columns[0].Should().BeSameAs(select.BuildStatement(false).Columns[0]);
            select.BuildStatement(true).Columns[0].Should().BeSameAs(select.Resultset[0].Column);
        }

        [Fact]
        public void TheOrdinal_ComesFromTheCommand_NotFromTheOrderOfTheRules()
        {
            var id = new SqlResultColumn(null, "id", DbType.Int32);
            var name = new SqlResultColumn(null, "name", DbType.String);
            var binder = new SelectQueryResultBinder(typeof(QmmvOwner));
            binder.AddBinding(id, "id", Property(nameof(QmmvOwner.Id)), true);
            binder.AddBinding(name, "name", Property(nameof(QmmvOwner.Name)), false);

            // the command puts the columns the other way round
            var command = new CompiledCommand("SELECT name, id FROM t", SqlCommandKind.Select, Array.Empty<CompiledParameter>(),
                new[] { new CompiledResultColumn(0, "name", DbType.String, null, name), new CompiledResultColumn(1, "id", DbType.Int32, null, id) },
                SqlGeneratedKeyStyle.None, null, Array.Empty<string>());

            var reader = new Mock<IDbQuery>();
            reader.Setup(q => q.CanRead).Returns(true);
            reader.Setup(q => q.IsNull(It.IsAny<int>())).Returns(false);
#pragma warning disable CA2263 // the binder calls the overload that takes the type, so the mock sets that one up
            reader.Setup(q => q.GetValue(0, typeof(string))).Returns("x");
            reader.Setup(q => q.GetValue(1, typeof(int))).Returns(7);
#pragma warning restore CA2263

            binder.Resolve(command);
            var owner = (QmmvOwner)binder.Read(reader.Object);
            owner.Id.Should().Be(7);
            owner.Name.Should().Be("x");
        }

        [Fact]
        public void ARuleByColumn_IsNotRead_BeforeItIsResolved()
        {
            var binder = new SelectQueryResultBinder(typeof(QmmvOwner));
            binder.AddBinding(new SqlResultColumn(null, "id", DbType.Int32), "id", Property(nameof(QmmvOwner.Id)), true);
            var reader = new Mock<IDbQuery>();
            reader.Setup(q => q.CanRead).Returns(true);

            Action read = () => binder.Read(reader.Object);
            read.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void AColumnNotInTheCommand_Throws()
        {
            var binder = new SelectQueryResultBinder(typeof(QmmvOwner));
            binder.AddBinding(new SqlResultColumn(null, "id", DbType.Int32), "id", Property(nameof(QmmvOwner.Id)), true);
            var command = new CompiledCommand("SELECT 1", SqlCommandKind.Select, Array.Empty<CompiledParameter>(),
                Array.Empty<CompiledResultColumn>(), SqlGeneratedKeyStyle.None, null, Array.Empty<string>());

            Action resolve = () => binder.Resolve(command);
            resolve.Should().Throw<InvalidOperationException>();
        }
    }

    /// <summary>
    /// Phase 4 step 5 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): rows are read through the result-column objects; the
    /// type a column is read as belongs to the column, not to a position in a list that the columns of the entity do
    /// not enter.
    /// </summary>
    public sealed class ResultColumnBindingDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public ResultColumnBindingDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        [Theory]
        [MemberData(nameof(Connections))]
        public void ExtraColumnsOfAnEntitySelect_AreReadAsTheirOwnTypes(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmmvOwner>())
                query.Execute();
            try
            {
                using (var query = connection.GetInsertEntityQuery<QmmvOwner>())
                    query.Execute(new QmmvOwner { Name = "a" });

                using (var query = connection.GetSelectEntitiesQuery<QmmvOwner>())
                {
                    // the entity's own columns come first; the extra ones follow them
                    query.AddToResultset(nameof(QmmvOwner.Id), "i1");
                    query.AddToResultset(nameof(QmmvOwner.Name), "n1");
                    query.AddToResultset(nameof(QmmvOwner.Name), "n2");

                    dynamic row = query.ReadOneDynamic();
                    object i1 = row.i1;
                    object n1 = row.n1;
                    i1.Should().BeOfType<int>();
                    n1.Should().Be("a");
                }
            }
            finally
            {
                using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                    query.Execute();
            }
        }
    }
}
