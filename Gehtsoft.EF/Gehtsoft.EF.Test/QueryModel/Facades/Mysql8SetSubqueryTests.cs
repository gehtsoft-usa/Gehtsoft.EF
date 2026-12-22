using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 2, step 5: the MySQL 8 wrap of a SET subquery that reads the update target is the MySQL 8 generator's; the
    /// live matrix runs mysql8@25 and mariadb@25, this pins the text the wrap must match.
    /// </summary>
    public class Mysql8SetSubqueryTests
    {
        private static readonly TableDescriptor gTable = CreateTable();

        private static TableDescriptor CreateTable()
        {
            var table = new TableDescriptor { Name = "qm_upd" };
            table.Add(new TableDescriptor.ColumnInfo { Name = "id", PrimaryKey = true, DbType = DbType.Int32 });
            table.Add(new TableDescriptor.ColumnInfo { Name = "total", DbType = DbType.Int32 });
            return table;
        }

        private static string Update(SqlDbLanguageSpecifics specifics, out string subqueryText)
        {
            var subquery = new SelectQueryBuilder(specifics, gTable);
            subquery.AddToResultset(AggFn.Max, gTable["total"]);
            var update = new UpdateQueryBuilder(specifics, gTable);
            update.AddUpdateColumnSubquery(gTable["total"], subquery);
            update.PrepareQuery();
            subqueryText = subquery.Query;
            return update.Query;
        }

        [Fact]
        public void Mysql8_WrapsTheTargetInADerivedTable()
        {
            string text = Update(new MySql8LanguageSpecifics(), out string subquery);
            subquery.Should().Contain("FROM qm_upd AS ");
            text.Should().Contain("FROM (SELECT * FROM qm_upd) AS ").And.NotContain("FROM qm_upd AS ");
        }

        [Fact]
        public void MariaDb_LeavesTheSubqueryAsItIs()
        {
            string text = Update(new MariaDbLanguageSpecifics(), out string subquery);
            text.Should().Be($"UPDATE qm_upd SET total=({subquery})");
        }
    }
}
