using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>A group of items, for the Phase 8 tests of a query as a source.</summary>
    [Entity(Scope = "qm8", Table = "qm8_group")]
    public class Qm8Group
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }
    }

    /// <summary>An item of a group: a kind and an amount.</summary>
    [Entity(Scope = "qm8", Table = "qm8_item")]
    public class Qm8Item
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey(Field = "grp_id")]
        public Qm8Group Group { get; set; }

        [EntityProperty]
        public int Kind { get; set; }

        [EntityProperty]
        public double Amount { get; set; }
    }

    /// <summary>A node of a tree.</summary>
    [Entity(Scope = "qm8", Table = "qm8_node")]
    public class Qm8Node
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey(Nullable = true)]
        public Qm8Node Parent { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }
    }

    /// <summary>
    /// Phase 8 step 1 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md, decision 5 b): the rows of a select, a union and a
    /// hierarchical select used as a source by <see cref="SelectQueryBuilder.AddTable(AQueryBuilder, TableJoinType)"/>,
    /// on every connection.
    ///
    /// Groups a, b, c. Items: a kind 1 10 and 5, a kind 2 7, b kind 2 3. Nodes: r, x under r, y under x, z.
    /// </summary>
    public sealed class QueryAsSourceRowsDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public QueryAsSourceRowsDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static TableDescriptor Groups => AllEntities.Get<Qm8Group>().TableDescriptor;
        private static TableDescriptor Items => AllEntities.Get<Qm8Item>().TableDescriptor;
        private static TableDescriptor Nodes => AllEntities.Get<Qm8Node>().TableDescriptor;

        private sealed class Seeded : IDisposable
        {
            public SqlDbConnection Connection { get; }
            public Qm8Node Root { get; }

            public Seeded(SqlDbConnection connection)
            {
                Connection = connection;
                Drop(connection);
                using (var query = connection.GetCreateEntityQuery<Qm8Group>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<Qm8Item>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<Qm8Node>())
                    query.Execute();

                var a = Insert(new Qm8Group { Name = "a" });
                var b = Insert(new Qm8Group { Name = "b" });
                Insert(new Qm8Group { Name = "c" });
                Insert(new Qm8Item { Group = a, Kind = 1, Amount = 10 });
                Insert(new Qm8Item { Group = a, Kind = 1, Amount = 5 });
                Insert(new Qm8Item { Group = a, Kind = 2, Amount = 7 });
                Insert(new Qm8Item { Group = b, Kind = 2, Amount = 3 });
                Root = Insert(new Qm8Node { Name = "r" });
                var x = Insert(new Qm8Node { Name = "x", Parent = Root });
                Insert(new Qm8Node { Name = "y", Parent = x });
                Insert(new Qm8Node { Name = "z" });
            }

            private T Insert<T>(T entity)
            {
                using (var query = Connection.GetInsertEntityQuery<T>())
                    query.Execute(entity);
                return entity;
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<Qm8Node>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<Qm8Item>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<Qm8Group>())
                    query.Execute();
            }

            public void Dispose() => Drop(Connection);
        }

        // the total amount per group (and kind)
        private static SelectQueryBuilder Totals(SqlDbConnection connection, bool byKind)
        {
            var totals = connection.GetSelectQueryBuilder(Items);
            totals.AddToResultset(Items[nameof(Qm8Item.Group)], "grp");
            totals.AddGroupBy(Items[nameof(Qm8Item.Group)]);
            if (byKind)
            {
                totals.AddToResultset(Items[nameof(Qm8Item.Kind)], "kind");
                totals.AddGroupBy(Items[nameof(Qm8Item.Kind)]);
            }
            totals.AddToResultset(AggFn.Sum, Items[nameof(Qm8Item.Amount)], "total");
            return totals;
        }

        private static List<string> Rows(SqlDbConnection connection, AQueryBuilder builder, Action<SqlDbQuery> bind = null)
        {
            var rows = new List<string>();
            using var query = connection.GetQuery(builder);
            bind?.Invoke(query);
            query.ExecuteReader();
            while (query.ReadNext())
            {
                var cells = new List<string>();
                for (int i = 0; i < query.FieldCount; i++)
                {
                    object value = query.IsNull(i) ? null : query.GetValue<object>(i);
                    // a number as the drivers give it (double, decimal, long …), written alike
                    cells.Add(value switch
                    {
                        null => "null",
                        string text => text,
                        _ => Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                    });
                }
                rows.Add(string.Join(" ", cells));
            }
            return rows;
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSameSelect_JoinedTwice_GivesTheTotalsSideBySide(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var totals = Totals(s.Connection, true);
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            for (int kind = 1; kind <= 2; kind++)
            {
                var entity = select.AddTable(totals, TableJoinType.Left);
                entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey)
                    .And().Property(entity.Table["kind"], entity).Eq().Value(kind);
                select.AddToResultset(entity.Table["total"], entity, $"k{kind}");
            }
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a 15 7", "b null 3", "c null null");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AUnion_AsASource_GivesTheRowsOfEveryPart(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var first = s.Connection.GetSelectQueryBuilder(Groups);
            first.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            first.Where.Property(Groups[nameof(Qm8Group.Name)]).Eq().Value("a", System.Data.DbType.String);
            var second = s.Connection.GetSelectQueryBuilder(Groups);
            second.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            second.Where.Property(Groups[nameof(Qm8Group.Name)]).Eq().Value("c", System.Data.DbType.String);
            var union = s.Connection.GetUnionQueryBuilder(first);
            union.AddQuery(second, false);

            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(union, TableJoinType.Inner);
            entity.On.Property(entity.Table["name"], entity).Eq().Property(Groups[nameof(Qm8Group.Name)]);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a", "c");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AHierarchy_AsASource_GivesTheNodesUnderTheRoot(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var hierarchy = s.Connection.GetHierarchicalSelectQueryBuilder(Nodes, Nodes[nameof(Qm8Node.Parent)], "root");
            hierarchy.IdOnlyMode = false;

            // The level of an Oracle hierarchy is its pseudo-column LEVEL, which a query around it cannot name (ORA-01747),
            // with the old text as with the new: on Oracle only the nodes are read.
            bool level = s.Connection.ConnectionType != UniversalSqlDbFactory.ORACLE;
            var select = s.Connection.GetSelectQueryBuilder(Nodes);
            select.AddToResultset(Nodes[nameof(Qm8Node.Name)], "name");
            var entity = select.AddTable(hierarchy, TableJoinType.Inner);
            entity.On.Property(entity.Table["id"], entity).Eq().Property(Nodes.PrimaryKey);
            if (level)
                select.AddToResultset(entity.Table["level"], entity, "lvl");
            select.AddOrderBy(Nodes[nameof(Qm8Node.Name)]);

            if (s.Connection.ConnectionType == UniversalSqlDbFactory.MYSQL)
            {
                // no hierarchical select on MySQL and MariaDB, as before
                Action act = () => Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id));
                act.Should().Throw<EfSqlException>();
                return;
            }
            Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id)).Should().Equal(level ? new[] { "r 1", "x 2", "y 3" } : new[] { "r", "x", "y" });
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void APagedSelect_OfADerivedTable_GivesItsPage(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            List<string> Page(int skip)
            {
                var select = s.Connection.GetSelectQueryBuilder(Groups);
                var entity = select.AddTable(Totals(s.Connection, false), TableJoinType.Inner);
                entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
                select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
                select.AddOrderBy(entity.Table["total"], entity, SortDir.Desc);
                select.Skip = skip;
                select.Limit = 1;
                return Rows(s.Connection, select);
            }

            Page(0).Should().Equal("a");
            Page(1).Should().Equal("b");
            Page(2).Should().BeEmpty();
        }
    }
}
