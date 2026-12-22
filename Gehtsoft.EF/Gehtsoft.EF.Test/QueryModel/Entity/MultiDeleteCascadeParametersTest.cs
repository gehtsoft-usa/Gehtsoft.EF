using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    [Entity(Scope = "qm_mdel_params", Table = "qmmp_owner")]
    [DynamicProperties]
    public class QmmpOwner : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    /// <summary>
    /// Phase 4 gate (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the multi-delete of an owner of dynamic properties by a
    /// regular column runs one command of two statements that both read the owner condition. Its value is one parameter
    /// of the command, and the command carries no parameter its text does not use (the owner delete compiled alone
    /// before the cascade bound one), also when it runs again.
    /// </summary>
    public sealed class MultiDeleteCascadeParametersTest : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public MultiDeleteCascadeParametersTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static void Insert(SqlDbConnection connection, string name)
        {
            var owner = new QmmpOwner { Name = name };
            owner.InitializeDynamicProperties().Set("color", "red");
            using (var query = connection.GetInsertEntityQuery<QmmpOwner>())
                query.Execute(owner);
        }

        private static int Count(SqlDbConnection connection)
        {
            using (var query = connection.GetSelectEntitiesCountQuery<QmmpOwner>())
                return query.RowCount;
        }

        private static void Recreate(SqlDbConnection connection)
        {
            using (var query = connection.GetDropEntityQuery<QmmpOwner>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmmpOwner>())
                query.Execute();
        }

        private static void Drop(SqlDbConnection connection)
        {
            using (var query = connection.GetDropEntityQuery<QmmpOwner>())
                query.Execute();
        }

        private static void ShouldUseEveryParameterOnce(SqlDbQuery query)
        {
            var names = query.ObservedParameters().Select(p => p.Name).ToList();
            names.Should().HaveCount(1, "the value of the owner condition is one parameter of the command");
            query.CommandText.Should().Contain(names[0], "the command uses every parameter it carries");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheValueOfTheOwnerCondition_IsOneParameter_OfTheCascade(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                Insert(connection, "a");
                Insert(connection, "b");
                Insert(connection, "b");

                using (var query = connection.GetMultiDeleteEntityQuery<QmmpOwner>())
                {
                    query.Where.Property(nameof(QmmpOwner.Name)).Eq("b");
                    // the count the one command reports is the driver's (both statements, or none for a block)
                    query.Execute();
                    ShouldUseEveryParameterOnce(query.Query);
                    Count(connection).Should().Be(1);

                    query.Execute();
                    ShouldUseEveryParameterOnce(query.Query);
                    Count(connection).Should().Be(1);
                }
            }
            finally
            {
                Drop(connection);
            }
        }
    }
}
