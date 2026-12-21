using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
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
    /// on every connection; and, as the main source, by <see cref="SqlDbConnection.GetSelectQueryBuilder(AQueryBuilder)"/>.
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

            // the level is read on Oracle too: the walk names its pseudo-column LEVEL "LEVEL"
            var select = s.Connection.GetSelectQueryBuilder(Nodes);
            select.AddToResultset(Nodes[nameof(Qm8Node.Name)], "name");
            var entity = select.AddTable(hierarchy, TableJoinType.Inner);
            entity.On.Property(entity.Table["id"], entity).Eq().Property(Nodes.PrimaryKey);
            select.AddToResultset(entity.Table["level"], entity, "lvl");
            select.AddOrderBy(Nodes[nameof(Qm8Node.Name)]);

            if (s.Connection.ConnectionType == UniversalSqlDbFactory.MYSQL)
            {
                // no hierarchical select on MySQL and MariaDB, as before
                Action act = () => Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id));
                act.Should().Throw<EfSqlException>();
                return;
            }
            Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id)).Should().Equal("r 1", "x 2", "y 3");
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

        // ---- a query joined as a source: the cases the tests above do not show

        [Theory]
        [MemberData(nameof(Connections))]
        public void AJoinedSource_WithANamedParameter_IsBoundOnTheOuterQuery(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var totals = Totals(s.Connection, false);
            totals.Where.Property(Items[nameof(Qm8Item.Kind)]).Eq().Parameter("kind");
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(totals, TableJoinType.Left);
            entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.AddToResultset(entity.Table["total"], entity, "total");
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select, q => q.BindParam("kind", 2)).Should().Equal("a 7", "b 3", "c null");
            Rows(s.Connection, select, q => q.BindParam("kind", 1)).Should().Equal("a 15", "b null", "c null");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AJoinedSource_AndTheOuterQuery_BothWithValues_KeepEachTheirOwn(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var totals = Totals(s.Connection, false);
            totals.Where.Property(Items[nameof(Qm8Item.Kind)]).Eq().Value(1);
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(totals, TableJoinType.Inner);
            entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
            select.Where.Property(Groups[nameof(Qm8Group.Name)]).Eq().Value("a", System.Data.DbType.String);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.AddToResultset(entity.Table["total"], entity, "total");

            Rows(s.Connection, select).Should().Equal("a 15");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ALeftJoinedSource_WithoutAMatch_GivesNulls_ThatAConditionFinds(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(Totals(s.Connection, false), TableJoinType.Left);
            entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
            select.Where.Property(entity.Table["total"], entity).IsNull();
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");

            Rows(s.Connection, select).Should().Equal("c");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AJoinedSource_WithItsOwnOrderAndPage_GivesItsTopRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var top = Totals(s.Connection, false);
            top.AddOrderBy(SqlExpr.Aggregate(AggFn.Sum, top.Column(Items[nameof(Qm8Item.Amount)])), SortDir.Desc);
            top.Limit = 1;
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(top, TableJoinType.Inner);
            entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");

            Rows(s.Connection, select).Should().Equal("a");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AJoinedSource_WithItsOwnOrder_AndNoPage_GivesAllItsRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var ordered = Totals(s.Connection, false);
            ordered.AddOrderBy(Items[nameof(Qm8Item.Group)]);
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var entity = select.AddTable(ordered, TableJoinType.Inner);
            entity.On.Property(entity.Table["grp"], entity).Eq().Property(Groups.PrimaryKey);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a", "b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASubqueryOfIn_WithItsOwnOrder_AndNoPage_GivesItsRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var ids = s.Connection.GetSelectQueryBuilder(Items);
            ids.AddToResultset(Items[nameof(Qm8Item.Group)]);
            ids.AddOrderBy(Items[nameof(Qm8Item.Amount)], SortDir.Desc);
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.Where.Property(Groups.PrimaryKey).In().Query(ids);
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a", "b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASubqueryOfIn_WithItsOwnOrderAndPage_GivesItsTopRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var ids = s.Connection.GetSelectQueryBuilder(Items);
            ids.AddToResultset(Items[nameof(Qm8Item.Group)]);
            ids.AddOrderBy(Items[nameof(Qm8Item.Amount)], SortDir.Asc);
            ids.Limit = 1;
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.Where.Property(Groups.PrimaryKey).In().Query(ids);

            if (s.Connection.ConnectionType == UniversalSqlDbFactory.MYSQL)
            {
                // MySQL and MariaDB take no LIMIT in the query of IN: a limit of the server
                Action act = () => Rows(s.Connection, select);
                act.Should().Throw<Exception>().Which.Message.Should().Contain("LIMIT & IN");
                return;
            }
            // the least amount, 3, is of b
            Rows(s.Connection, select).Should().Equal("b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASubqueryOfExists_WithItsOwnOrder_AndNoPage_GivesItsRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var items = s.Connection.GetSelectQueryBuilder(Items);
            items.AddToResultset(Items[nameof(Qm8Item.Kind)]);
            items.Where.Property(Items[nameof(Qm8Item.Group)]).Eq().Expression(select.Column(Groups.PrimaryKey));
            items.AddOrderBy(Items[nameof(Qm8Item.Amount)], SortDir.Desc);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.Where.Exists().Query(items);
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a", "b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AScalarSubquery_WithItsOwnOrder_AndNoPage_GivesItsValue(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Groups);
            var total = s.Connection.GetSelectQueryBuilder(Items);
            total.AddToResultset(AggFn.Sum, Items[nameof(Qm8Item.Amount)]);
            total.Where.Property(Items[nameof(Qm8Item.Group)]).Eq().Expression(select.Column(Groups.PrimaryKey));
            total.AddGroupBy(Items[nameof(Qm8Item.Group)]);
            total.AddOrderBy(Items[nameof(Qm8Item.Group)]);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            select.AddToResultset(SqlExpr.Subquery(total), "total");
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)]);

            Rows(s.Connection, select).Should().Equal("a 22", "b 3", "c null");
        }

        // ---- a query as the main source: SqlDbConnection.GetSelectQueryBuilder(AQueryBuilder)

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASelect_AsTheMainSource_CountsItsRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Totals(s.Connection, true));
            select.AddToResultset(AggFn.Count);

            // a kind 1, a kind 2, b kind 2: the count of the groups, not of the items
            Rows(s.Connection, select).Should().Equal("3");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_IsFilteredOrderedAndPaged_ByItsColumns(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            List<string> Page(int skip, int limit)
            {
                var select = s.Connection.GetSelectQueryBuilder(Totals(s.Connection, true));
                var totals = select.Entities[0];
                select.AddToResultset(totals.Table["kind"], "kind");
                select.AddToResultset(totals.Table["total"], "total");
                select.Where.Property(totals.Table["total"]).Gt().Value(4.0);
                select.AddOrderBy(totals.Table["total"], SortDir.Desc);
                select.Skip = skip;
                select.Limit = limit;
                return Rows(s.Connection, select);
            }

            Page(0, 0).Should().Equal("1 15", "2 7");
            Page(1, 1).Should().Equal("2 7");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_IsGroupedAgain(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Totals(s.Connection, true));
            var totals = select.Entities[0];
            select.AddToResultset(totals.Table["kind"], "kind");
            select.AddToResultset(AggFn.Max, totals.Table["total"], "most");
            select.AddGroupBy(totals.Table["kind"]);
            select.Having.Property(AggFn.Max, totals.Table["total"]).Gt().Value(5.0);
            select.AddOrderBy(totals.Table["kind"]);

            Rows(s.Connection, select).Should().Equal("1 15", "2 7");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ATable_JoinedToTheMainSource_GivesItsColumns(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var select = s.Connection.GetSelectQueryBuilder(Totals(s.Connection, false));
            var totals = select.Entities[0];
            var groups = select.AddTable(Groups, false);
            groups.JoinType = TableJoinType.Inner;
            groups.On.Property(Groups.PrimaryKey, groups).Eq().Property(totals.Table["grp"], totals);
            select.AddToResultset(Groups[nameof(Qm8Group.Name)], groups, "name");
            select.AddToResultset(totals.Table["total"], totals, "total");
            select.AddOrderBy(Groups[nameof(Qm8Group.Name)], groups);

            Rows(s.Connection, select).Should().Equal("a 22", "b 3");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AQuery_JoinedToTheMainSource_GivesTheRowsSideBySide(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var all = Totals(s.Connection, false);
            var kind2 = Totals(s.Connection, false);
            kind2.Where.Property(Items[nameof(Qm8Item.Kind)]).Eq().Value(2);
            var select = s.Connection.GetSelectQueryBuilder(all);
            var first = select.Entities[0];
            var second = select.AddTable(kind2, TableJoinType.Left);
            second.On.Property(second.Table["grp"], second).Eq().Property(first.Table["grp"], first);
            select.AddToResultset(first.Table["total"], first, "total");
            select.AddToResultset(second.Table["total"], second, "kind2");
            select.AddOrderBy(first.Table["total"], first, SortDir.Desc);

            Rows(s.Connection, select).Should().Equal("22 7", "3 3");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_WithANamedParameter_IsBoundOnTheOuterQuery(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var totals = Totals(s.Connection, true);
            totals.Where.Property(Items[nameof(Qm8Item.Kind)]).Eq().Parameter("kind");
            var select = s.Connection.GetSelectQueryBuilder(totals);
            select.AddToResultset(AggFn.Count);

            Rows(s.Connection, select, q => q.BindParam("kind", 2)).Should().Equal("2");
            Rows(s.Connection, select, q => q.BindParam("kind", 1)).Should().Equal("1");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_AndTheOuterQuery_BothWithValues_KeepEachTheirOwn(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var totals = Totals(s.Connection, true);
            totals.Where.Property(Items[nameof(Qm8Item.Kind)]).Eq().Value(2);
            var select = s.Connection.GetSelectQueryBuilder(totals);
            select.Where.Property(select.Entities[0].Table["total"]).Gt().Value(5.0);
            select.AddToResultset(select.Entities[0].Table["total"], "total");

            Rows(s.Connection, select).Should().Equal("7");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntityQuery_AsTheMainSource_CountsItsRows_WithAParameterBoundOnTheOuterQuery(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var items = s.Connection.GetGenericSelectEntityQuery<Qm8Item>();
            items.Where.Property(nameof(Qm8Item.Kind)).Is(CmpOp.Eq).Parameter("kind");
            var select = s.Connection.GetSelectQueryBuilder(items.SelectBuilder);
            select.AddToResultset(AggFn.Count);

            Rows(s.Connection, select, q => q.BindParam("kind", 2)).Should().Equal("2");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntityQueryWithAGroup_AsTheMainSource_CountsTheGroups(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var items = s.Connection.GetSelectEntitiesQueryBase<Qm8Item>();
            items.AddToResultset(nameof(Qm8Item.Group), "grp");
            items.AddToResultset(AggFn.Sum, nameof(Qm8Item.Amount), "total");
            items.AddGroupBy(nameof(Qm8Item.Group));
            var select = s.Connection.GetSelectQueryBuilder(items.SelectBuilder);
            select.AddToResultset(AggFn.Count);

            Rows(s.Connection, select).Should().Equal("2");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AUnion_AsTheMainSource_GivesTheRowsOfEveryPart(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var first = s.Connection.GetSelectQueryBuilder(Groups);
            first.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            first.Where.Property(Groups[nameof(Qm8Group.Name)]).Eq().Value("a", System.Data.DbType.String);
            var second = s.Connection.GetSelectQueryBuilder(Groups);
            second.AddToResultset(Groups[nameof(Qm8Group.Name)], "name");
            second.Where.Property(Groups[nameof(Qm8Group.Name)]).Neq().Value("a", System.Data.DbType.String);
            var union = s.Connection.GetUnionQueryBuilder(first);
            union.AddQuery(second, false);

            var select = s.Connection.GetSelectQueryBuilder(union);
            var names = select.Entities[0];
            select.AddToResultset(names.Table["name"], "name");
            select.Where.Property(names.Table["name"]).Neq().Value("b", System.Data.DbType.String);
            select.AddOrderBy(names.Table["name"], SortDir.Desc);

            Rows(s.Connection, select).Should().Equal("c", "a");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AHierarchy_AsTheMainSource_CountsTheNodesUnderTheRoot(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var hierarchy = s.Connection.GetHierarchicalSelectQueryBuilder(Nodes, Nodes[nameof(Qm8Node.Parent)], "root");
            var select = s.Connection.GetSelectQueryBuilder(hierarchy);
            select.AddToResultset(AggFn.Count);

            if (s.Connection.ConnectionType == UniversalSqlDbFactory.MYSQL)
            {
                // no hierarchical select on MySQL and MariaDB, as before
                Action act = () => Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id));
                act.Should().Throw<EfSqlException>();
                return;
            }
            Rows(s.Connection, select, q => q.BindParam("root", s.Root.Id)).Should().Equal("3");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_WithItsOwnOrderAndPage_GivesItsTopRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var top = Totals(s.Connection, true);
            top.AddOrderBy(SqlExpr.Aggregate(AggFn.Sum, top.Column(Items[nameof(Qm8Item.Amount)])), SortDir.Desc);
            top.Limit = 2;
            var select = s.Connection.GetSelectQueryBuilder(top);
            select.AddToResultset(AggFn.Sum, select.Entities[0].Table["total"], "total");

            // 15 and 7; 3 is not in the page
            Rows(s.Connection, select).Should().Equal("22");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TheMainSource_WithItsOwnOrder_AndNoPage_GivesAllItsRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var ordered = Totals(s.Connection, true);
            ordered.AddOrderBy(Items[nameof(Qm8Item.Kind)]);
            var select = s.Connection.GetSelectQueryBuilder(ordered);
            select.AddToResultset(AggFn.Count);

            Rows(s.Connection, select).Should().Equal("3");
        }
    }
}
