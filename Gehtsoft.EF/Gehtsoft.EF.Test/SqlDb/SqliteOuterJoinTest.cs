using System.Collections.Generic;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// RIGHT and FULL OUTER joins must keep the unmatched rows; on SQLite they used to be replaced
    /// with an INNER JOIN, which silently lost them.
    /// </summary>
    public class SqliteOuterJoinTest
    {
        private static List<(int? a, int? b)> Join(TableJoinType joinType)
        {
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            foreach (var sql in new[]
            {
                "create table foja(id integer)",
                "create table fojb(id integer)",
                "insert into foja(id) values (1), (2)",
                "insert into fojb(id) values (2), (3)",
            })
            {
                using var q = connection.GetQuery(sql);
                q.ExecuteNoData();
            }

            var ta = new TableDescriptor("foja") { new TableDescriptor.ColumnInfo() { Name = "id", DbType = DbType.Int32 } };
            var tb = new TableDescriptor("fojb") { new TableDescriptor.ColumnInfo() { Name = "id", DbType = DbType.Int32 } };

            var builder = connection.GetSelectQueryBuilder(ta);
            var a = builder.Entities[0];
            var b = builder.AddTable(tb, false);
            b.JoinType = joinType;
            b.On.Property(ta["id"], a).Eq().Property(tb["id"], b);
            builder.AddToResultset(ta["id"], a, "aid");
            builder.AddToResultset(tb["id"], b, "bid");

            var rows = new List<(int? a, int? b)>();
            using (var query = connection.GetQuery(builder))
            {
                query.ExecuteReader();
                while (query.ReadNext())
                    rows.Add((query.GetValue<int?>("aid"), query.GetValue<int?>("bid")));
            }
            return rows;
        }

        [Fact]
        public void RightJoin_KeepsUnmatchedRowsOfRightSide()
        {
            Join(TableJoinType.Right)
                .Should().BeEquivalentTo(new (int?, int?)[] { (2, 2), (null, 3) });
        }

        [Fact]
        public void FullOuterJoin_KeepsUnmatchedRowsOfBothSides()
        {
            Join(TableJoinType.Outer)
                .Should().BeEquivalentTo(new (int?, int?)[] { (1, null), (2, 2), (null, 3) });
        }
    }
}
