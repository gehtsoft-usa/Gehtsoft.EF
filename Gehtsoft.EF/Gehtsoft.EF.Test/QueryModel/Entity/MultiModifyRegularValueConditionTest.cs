using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    [Entity(Scope = "qm_multi_value", Table = "qmmv_owner")]
    [DynamicProperties]
    public class QmmvOwner : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    /// <summary>
    /// Phase 4 step 3 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): a value of the condition has no name until the query
    /// is compiled. The multi-row update and delete of an owner of dynamic properties copy their condition into other
    /// commands (the matched-ids select) before or without compiling the query; the values of a condition on a regular
    /// column must reach those commands too.
    /// </summary>
    public sealed class MultiModifyRegularValueConditionTest : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public MultiModifyRegularValueConditionTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static QmmvOwner Insert(SqlDbConnection connection, string name, string color)
        {
            var owner = new QmmvOwner { Name = name };
            owner.InitializeDynamicProperties().Set("color", color);
            using (var query = connection.GetInsertEntityQuery<QmmvOwner>())
                query.Execute(owner);
            return owner;
        }

        private static int Scalar(SqlDbConnection connection, string sql)
        {
            using (var query = connection.GetQuery(sql, true))
            {
                query.ExecuteReader();
                query.ReadNext();
                return query.GetValue<int>(0);
            }
        }

        private static string NameOf(SqlDbConnection connection, int id)
        {
            using (var query = connection.GetSelectEntitiesQuery<QmmvOwner>())
            {
                query.Where.Property(nameof(QmmvOwner.Id)).Eq(id);
                return query.ReadOne<QmmvOwner>()?.Name;
            }
        }

        private static void Recreate(SqlDbConnection connection)
        {
            using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmmvOwner>())
                query.Execute();
        }

        private static void Drop(SqlDbConnection connection)
        {
            using (var query = connection.GetDropEntityQuery<QmmvOwner>())
                query.Execute();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void APropertyChange_ByAValueOfARegularColumn(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                var a = Insert(connection, "a", "red");
                var b = Insert(connection, "b", "red");

                using (var query = connection.GetMultiUpdateEntityQuery<QmmvOwner>())
                {
                    query.SetDynamicProperty("status", "on");
                    query.Where.Property(nameof(QmmvOwner.Name)).Eq("a");
                    query.Execute().Should().Be(1);
                }

                Scalar(connection, $"SELECT COUNT(*) FROM qmmv_owner_props WHERE owner = {a.Id} AND name = 'status'").Should().Be(1);
                Scalar(connection, $"SELECT COUNT(*) FROM qmmv_owner_props WHERE owner = {b.Id} AND name = 'status'").Should().Be(0);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AColumnAndAPropertyChange_ByAValueOfARegularColumn(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                var a = Insert(connection, "a", "red");
                var b = Insert(connection, "b", "red");

                using (var query = connection.GetMultiUpdateEntityQuery<QmmvOwner>())
                {
                    query.AddUpdateColumn(nameof(QmmvOwner.Name), "upd");
                    query.SetDynamicProperty("status", "on");
                    query.Where.Property(nameof(QmmvOwner.Name)).Eq("b");
                    query.Execute().Should().Be(1);
                }

                NameOf(connection, a.Id).Should().Be("a");
                NameOf(connection, b.Id).Should().Be("upd");
                Scalar(connection, $"SELECT COUNT(*) FROM qmmv_owner_props WHERE owner = {b.Id} AND name = 'status'").Should().Be(1);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADelete_ByAValueOfARegularColumnAndAProperty(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                var a = Insert(connection, "a", "red");
                var b = Insert(connection, "b", "red");
                var c = Insert(connection, "c", "blue");

                using (var query = connection.GetMultiDeleteEntityQuery<QmmvOwner>())
                {
                    query.Where.Property(nameof(QmmvOwner.Name)).Neq("a");
                    query.Where.And().DynamicPropertyOf<QmmvOwner>("color").Eq("red");
                    query.Execute().Should().Be(1);
                }

                NameOf(connection, a.Id).Should().Be("a");
                NameOf(connection, b.Id).Should().BeNull();
                NameOf(connection, c.Id).Should().Be("c");
                Scalar(connection, $"SELECT COUNT(*) FROM qmmv_owner_props WHERE owner = {b.Id}").Should().Be(0);
                Scalar(connection, "SELECT COUNT(*) FROM qmmv_owner_props").Should().Be(2);
            }
            finally
            {
                Drop(connection);
            }
        }
    }
}
