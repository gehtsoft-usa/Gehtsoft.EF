using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// Phase 7 step 1 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md): the claim of the instance lock is built of nodes, so a
    /// dialect without the server clock (LinuxSeconds) still refuses it with FeatureNotSupported, now when the query is
    /// built instead of before.
    /// </summary>
    public sealed class InstanceLockNodeTests
    {
        [Fact]
        public void ADialectWithoutLinuxSeconds_RefusesTheClaim()
        {
            // the recording connection answers the reads of the lock as an empty table would; the dialect is the dummy's
            using var connection = new RecordingConnection("dummy", new DummyDbSpecifics());
            connection.GetLanguageSpecifics().GetSqlFunction(SqlFunctionId.LinuxSeconds, null).Should().BeNull();

            Action acquire = () => connection.AcquireInstanceLock("the-lock", TimeSpan.FromSeconds(1)).Dispose();

            acquire.Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }
    }
}
