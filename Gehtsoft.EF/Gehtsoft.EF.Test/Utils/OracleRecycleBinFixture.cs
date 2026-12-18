using System;
using System.Diagnostics;
using Gehtsoft.EF.Db.SqlDb;

[assembly: Xunit.AssemblyFixture(typeof(Gehtsoft.EF.Test.Utils.OracleRecycleBinFixture))]

namespace Gehtsoft.EF.Test.Utils
{
    /// <summary>
    /// Empties the recycle bin of the test user on every Oracle connection before and after the run.
    /// </summary>
    /// <remarks>
    /// The Oracle driver drops a table without PURGE, so Oracle keeps every table the tests drop, with its LOB
    /// segments and indexes, in the user's recycle bin. Run after run that filled the 12 GB of the test server
    /// (202,400 objects, 2026-12-18). The purge removes only tables already dropped by the tests. A server that
    /// cannot be reached is left to the tests to report.
    /// </remarks>
    public sealed class OracleRecycleBinFixture : IDisposable
    {
        public OracleRecycleBinFixture() => Purge();

        public void Dispose() => Purge();

        private static void Purge()
        {
            foreach (AppConfiguration.ConnectionInfo info in SqlConnectionSources.SqlConnections())
            {
                if (info.Driver != UniversalSqlDbFactory.ORACLE)
                    continue;
                try
                {
                    using SqlDbConnection connection = UniversalSqlDbFactory.Create(info.Driver, info.ConnectionString);
                    using SqlDbQuery query = connection.GetQuery("PURGE RECYCLEBIN");
                    query.ExecuteNoData();
                }
                catch (Exception e)
                {
                    Trace.WriteLine($"The recycle bin of {info.Name} is not purged: {e.Message}");
                }
            }
        }
    }
}
