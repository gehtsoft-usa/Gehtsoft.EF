using System;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqliteDb;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// The library classes own no unmanaged resources directly, so they must not have finalizers: a finalizer
    /// runs on the GC thread at a random moment and used to dispose connections/commands and even execute
    /// ROLLBACK TO SAVEPOINT on a connection that the application was still using.
    /// </summary>
    public class NoFinalizersTest
    {
        [Theory]
        [InlineData(typeof(SqlDbConnection))]                                   // Gehtsoft.EF.Db.SqlDb
        [InlineData(typeof(SqliteDbConnection))]                                // Gehtsoft.EF.Db.SqliteDb
        [InlineData(typeof(Gehtsoft.EF.Db.PostgresDb.PostgresDbConnection))]
        [InlineData(typeof(Gehtsoft.EF.Db.MssqlDb.MssqlDbConnection))]
        [InlineData(typeof(Gehtsoft.EF.Db.MysqlDb.MysqlDbConnection))]
        [InlineData(typeof(Gehtsoft.EF.Db.OracleDb.OracleDbConnection))]
        [InlineData(typeof(Gehtsoft.EF.MongoDb.MongoConnection))]
        [InlineData(typeof(Gehtsoft.EF.Utils.HashCreator))]
        public void Assembly_HasNoFinalizers(Type typeFromAssembly)
        {
            var withFinalizers = typeFromAssembly.Assembly.GetTypes()
                .Where(t => t.GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null) != null)
                .Select(t => t.FullName)
                .ToArray();

            withFinalizers.Should().BeEmpty();
        }

        [Fact]
        public void SqliteSavepoint_DisposeFromFinalizerPath_DoesNotRollBack()
        {
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            using (var q = connection.GetQuery("create table fint(id integer)"))
                q.ExecuteNoData();

            int Count()
            {
                using var q = connection.GetQuery("select count(*) from fint");
                q.ExecuteReader();
                q.ReadNext();
                return q.GetValue<int>(0);
            }

            void Insert(int id)
            {
                using var q = connection.GetQuery("insert into fint(id) values (@id)");
                q.BindParam("id", id);
                q.ExecuteNoData();
            }

            using var outer = connection.BeginTransaction();
            Insert(1);
            var inner = connection.BeginTransaction();      // a savepoint
            Insert(2);

            // Dispose(false) is what a finalizer would call: it must not touch the connection
            typeof(SqlDbTransaction)
                .GetMethod("Dispose", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(bool) }, null)
                .Invoke(inner, new object[] { false });
            Count().Should().Be(2);

            // an explicit Dispose without Commit still rolls the savepoint back
            inner.Dispose();
            Count().Should().Be(1);

            outer.Commit();
        }
    }
}
