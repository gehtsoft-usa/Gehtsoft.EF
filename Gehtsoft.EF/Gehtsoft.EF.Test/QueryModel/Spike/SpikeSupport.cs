using System;
using System.Collections.Generic;
using System.Reflection;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Test.QueryModel.Spike
{
    // Throw-away support of the Phase 0 spikes. Deleted with the spikes.
    internal static class SpikeSupport
    {
        public static readonly Assembly Tests = typeof(SpikeSupport).Assembly;

        public static readonly (string Name, int Qty, double Price, bool Flag)[] Items =
        {
            ("alpha", 1, 10.5, true),
            ("beta", 5, 2.25, false),
            ("gamma", 3, 7.0, true),
            ("delta", 8, 1.0, false),
        };

        // Drops and creates the spike tables, then inserts the items and one tag per item.
        public static void Seed(SqlDbConnection connection)
        {
            Drop(connection);
            using (var create = connection.GetCreateEntityQuery<SpikeItem>())
                create.Execute();
            using (var create = connection.GetCreateEntityQuery<SpikeTag>())
                create.Execute();

            foreach (var (name, qty, price, flag) in Items)
            {
                var item = new SpikeItem { Name = name, Qty = qty, Price = price, Flag = flag };
                using (var insert = connection.GetInsertEntityQuery<SpikeItem>())
                    insert.Execute(item);
                var tag = new SpikeTag { Item = item, Tag = "tag-" + name };
                using (var insert = connection.GetInsertEntityQuery<SpikeTag>())
                    insert.Execute(tag);
            }
        }

        public static void Drop(SqlDbConnection connection)
        {
            if (connection.DoesObjectExist("qmsp_tag", null, "table"))
                using (var drop = connection.GetDropEntityQuery<SpikeTag>())
                    drop.Execute();
            if (connection.DoesObjectExist("qmsp_item", null, "table"))
                using (var drop = connection.GetDropEntityQuery<SpikeItem>())
                    drop.Execute();
        }

        public static List<object[]> ReadAll(SqlDbConnection connection, string sql, Action<SqlDbQuery> bind = null)
        {
            var rows = new List<object[]>();
            using (SqlDbQuery query = connection.GetQuery(sql, true))
            {
                bind?.Invoke(query);
                query.ExecuteReader();
                while (query.ReadNext())
                {
                    var row = new object[query.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                        row[i] = query.IsNull(i) ? null : query.GetValue(i);
                    rows.Add(row);
                }
            }
            return rows;
        }
    }
}
