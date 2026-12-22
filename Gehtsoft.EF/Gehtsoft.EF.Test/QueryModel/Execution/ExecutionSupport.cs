using System;
using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Test.QueryModel.Execution
{
    // Entities of the Phase 1 execution tests (own tables, prefix qm1_).

    [Entity(Scope = "qm1", Table = "qm1_group")]
    public class Qm1Group
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }

        [EntityProperty(ForeignKey = true, Nullable = true)]
        public Qm1Group Parent { get; set; }
    }

    [Entity(Scope = "qm1", Table = "qm1_item")]
    public class Qm1Item
    {
        [AutoId]
        public int Id { get; set; }

        // "group" is a keyword: the column gets another name
        [EntityProperty(Field = "grp", ForeignKey = true)]
        public Qm1Group Group { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }

        [EntityProperty]
        public int Qty { get; set; }

        [EntityProperty]
        public double Price { get; set; }

        [EntityProperty]
        public bool Flag { get; set; }

        [EntityProperty(Nullable = true)]
        public DateTime? Sold { get; set; }
    }

    [Entity(Scope = "qm1_json", Table = "qm1_json")]
    public class Qm1Json
    {
        [AutoId]
        public int Id { get; set; }

        [JsonEntityProperty(Field = "data", Nullable = true)]
        public Qm1Payload Data { get; set; }
    }

    public class Qm1Payload
    {
        public int Age { get; set; }
        public string City { get; set; }
    }

    internal static class ExecutionSupport
    {
        public static readonly (string Group, string Name, int Qty, double Price, bool Flag, DateTime? Sold)[] Items =
        {
            ("A", "apple", 3, 1.5, true, new DateTime(2024, 3, 15)),
            ("A", "avocado", 1, 2.5, false, null),
            ("B", "banana", 5, 0.5, true, new DateTime(2025, 7, 1)),
            ("B", "blueberry", 2, 4.0, false, new DateTime(2023, 11, 30)),
            ("C", "cherry", 7, 3.0, true, null),
        };

        // A, B and C; B and C are children of A.
        public static readonly string[] Groups = { "A", "B", "C" };

        public static void Create(SqlDbConnection connection)
        {
            Drop(connection);
            using (var q = connection.GetCreateEntityQuery<Qm1Group>())
                q.Execute();
            using (var q = connection.GetCreateEntityQuery<Qm1Item>())
                q.Execute();

            var groups = new Dictionary<string, Qm1Group>();
            foreach (string name in Groups)
            {
                var group = new Qm1Group { Name = name, Parent = name == "A" ? null : groups["A"] };
                using (var insert = connection.GetInsertEntityQuery<Qm1Group>())
                    insert.Execute(group);
                groups[name] = group;
            }
            foreach (var (group, name, qty, price, flag, sold) in Items)
            {
                var item = new Qm1Item { Group = groups[group], Name = name, Qty = qty, Price = price, Flag = flag, Sold = sold };
                using (var insert = connection.GetInsertEntityQuery<Qm1Item>())
                    insert.Execute(item);
            }
        }

        public static void Drop(SqlDbConnection connection)
        {
            if (connection.DoesObjectExist("qm1_item", null, "table"))
                using (var q = connection.GetDropEntityQuery<Qm1Item>())
                    q.Execute();
            if (connection.DoesObjectExist("qm1_group", null, "table"))
                using (var q = connection.GetDropEntityQuery<Qm1Group>())
                    q.Execute();
            if (connection.DoesObjectExist("qm1_json", null, "table"))
                using (var q = connection.GetDropEntityQuery<Qm1Json>())
                    q.Execute();
        }

        /// <summary>Compiles in transitional mode (the mode of Phases 2–8), runs, and reads every row as the given types.</summary>
        public static List<object[]> Rows(SqlDbConnection connection, SqlStatement statement, Type[] types, Action<SqlDbQuery> bind = null)
        {
            CompiledCommand command = connection.GetLanguageSpecifics().Generator.Compile(statement);
            var rows = new List<object[]>();
            using (SqlDbQuery query = connection.GetQuery(command))
            {
                bind?.Invoke(query);
                query.ExecuteReader();
                while (query.ReadNext())
                {
                    var row = new object[types.Length];
                    for (int i = 0; i < types.Length; i++)
                        row[i] = query.IsNull(i) ? null : query.GetValue(i, types[i]);
                    rows.Add(row);
                }
            }
            return rows;
        }

        public static int Execute(SqlDbConnection connection, SqlStatement statement, Action<SqlDbQuery> bind = null)
        {
            CompiledCommand command = connection.GetLanguageSpecifics().Generator.Compile(statement);
            using (SqlDbQuery query = connection.GetQuery(command))
            {
                bind?.Invoke(query);
                return query.ExecuteNoData();
            }
        }
    }
}
