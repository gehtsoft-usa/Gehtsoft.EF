using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.DynamicProperties.DataManagement
{
    /// <summary>
    /// Deleting an entity with dynamic properties removes the property rows and the entity row together:
    /// when the entity row cannot be deleted (another table references it), the property rows stay. They
    /// used to be deleted first with no transaction, so they were lost while the entity stayed.
    /// </summary>
    public class DynamicPropertiesDeleteAtomicTest : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public static TheoryData<string> ConnectionNames(string flags = null) => SqlConnectionSources.SqlConnectionNames(flags);

        public DynamicPropertiesDeleteAtomicTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        [Entity(Scope = "dp_del_atomic", Table = "dp_dela_owner")]
        [DynamicProperties]
        public class Owner : IDynamicPropertiesOwner
        {
            [AutoId]
            public int Id { get; set; }

            [EntityProperty(Size = 32, Nullable = true)]
            public string Name { get; set; }

            public DynamicPropertyBag DynamicProperties { get; private set; }
        }

        [Entity(Scope = "dp_del_atomic", Table = "dp_dela_child")]
        public class Child
        {
            [AutoId]
            public int Id { get; set; }

            [ForeignKey]
            public Owner Owner { get; set; }
        }

        private static void Recreate(SqlDbConnection connection)
        {
            using (var q = connection.GetDropEntityQuery<Child>())
                q.Execute();
            using (var q = connection.GetDropEntityQuery<Owner>())
                q.Execute();
            using (var q = connection.GetCreateEntityQuery<Owner>())
                q.Execute();
            using (var q = connection.GetCreateEntityQuery<Child>())
                q.Execute();
        }

        private static void Drop(SqlDbConnection connection)
        {
            using (var q = connection.GetDropEntityQuery<Child>())
                q.Execute();
            using (var q = connection.GetDropEntityQuery<Owner>())
                q.Execute();
        }

        // An owner with two property rows, referenced by a child row so it cannot be deleted.
        private static Owner SeedReferencedOwner(SqlDbConnection connection)
        {
            var owner = new Owner { Name = "owner" };
            var bag = owner.InitializeDynamicProperties();
            bag.Set("color", "red");
            bag.Set("size", 10);
            using (var q = connection.GetInsertEntityQuery<Owner>())
                q.Execute(owner);
            using (var q = connection.GetInsertEntityQuery<Child>())
                q.Execute(new Child { Owner = owner });
            return owner;
        }

        private static int PropRows(SqlDbConnection connection)
        {
            using (var q = connection.GetQuery("SELECT COUNT(*) FROM dp_dela_owner_props", true))
            {
                q.ExecuteReader();
                q.ReadNext();
                return q.GetValue<int>(0);
            }
        }

        private static int Owners(SqlDbConnection connection)
        {
            using (var q = connection.GetSelectEntitiesQuery<Owner>())
                return q.ReadAll<Owner>().Count;
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public async Task Delete_EntityRowFails_PropertyRowsStay(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                Owner owner = SeedReferencedOwner(connection);

                Action act = () =>
                {
                    using (var q = connection.GetDeleteEntityQuery<Owner>())
                        q.Execute(owner);
                };
                act.Should().Throw<Exception>();
                Owners(connection).Should().Be(1);
                PropRows(connection).Should().Be(2);

                Func<Task> actAsync = async () =>
                {
                    using (var q = connection.GetDeleteEntityQuery<Owner>())
                        await q.ExecuteAsync(owner);
                };
                await actAsync.Should().ThrowAsync<Exception>();
                Owners(connection).Should().Be(1);
                PropRows(connection).Should().Be(2);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void Delete_InsideTransaction_FailureKeepsTheOuterTransaction(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                Owner owner = SeedReferencedOwner(connection);

                using (SqlDbTransaction outer = connection.BeginTransaction())
                {
                    using (var q = connection.GetInsertEntityQuery<Owner>())
                        q.Execute(new Owner { Name = "second" });

                    Action act = () =>
                    {
                        using (var q = connection.GetDeleteEntityQuery<Owner>())
                            q.Execute(owner);
                    };
                    act.Should().Throw<Exception>();

                    outer.Commit();
                }

                Owners(connection).Should().Be(2);
                PropRows(connection).Should().Be(2);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void Delete_NotReferenced_DeletesEntityAndPropertyRows(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            Recreate(connection);
            try
            {
                var owner = new Owner { Name = "free" };
                owner.InitializeDynamicProperties().Set("color", "blue");
                using (var q = connection.GetInsertEntityQuery<Owner>())
                    q.Execute(owner);

                // the delete query is created before the outer transaction begins
                using (var q = connection.GetDeleteEntityQuery<Owner>())
                using (SqlDbTransaction outer = connection.BeginTransaction())
                {
                    q.Execute(owner);
                    outer.Commit();
                }

                Owners(connection).Should().Be(0);
                PropRows(connection).Should().Be(0);
            }
            finally
            {
                Drop(connection);
            }
        }
    }
}
