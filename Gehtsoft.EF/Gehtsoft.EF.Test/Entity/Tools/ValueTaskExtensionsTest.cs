using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.Entity.Tools
{
    public class ValueTaskExtensionsTest
    {
#pragma warning disable CS1998 // async method lacks await: it must complete synchronously, like the ...Core(sync) methods
        private static async ValueTask ThrowsSynchronously(Exception e)
        {
            throw e;
        }
#pragma warning restore CS1998

        [Fact]
        public void SyncOp_Faulted_RethrowsOriginalException()
        {
            var e = new InvalidOperationException("sync op failure");

            ((Action)(() => ThrowsSynchronously(e).SyncOp()))
                .Should().Throw<InvalidOperationException>()
                .Which.Should().BeSameAs(e);
        }
    }
}
