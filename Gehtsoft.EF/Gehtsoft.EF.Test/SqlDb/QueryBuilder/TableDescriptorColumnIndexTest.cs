using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb.QueryBuilder
{
    public class TableDescriptorColumnIndexTest
    {
        [Theory]
        [InlineData("Name")]
        [InlineData("name")]
        [InlineData("NAME")]
        [InlineData("nAmE")]
        public void ColumnLookup_IgnoresCase(string id)
        {
            var column = new TableDescriptor.ColumnInfo() { Name = "Name" };
            var td = new TableDescriptor("table") { column };

            td.HasColumn(id).Should().BeTrue();
            td[id].Should().BeSameAs(column);
            td.TryGetValue(id, out var found).Should().BeTrue();
            found.Should().BeSameAs(column);
        }

        [Fact]
        public void ColumnLookup_UnknownColumn()
        {
            var td = new TableDescriptor("table") { new TableDescriptor.ColumnInfo() { Name = "Name" } };

            td.HasColumn("Name1").Should().BeFalse();
            td.TryGetValue("Name1", out _).Should().BeFalse();
        }
    }
}
