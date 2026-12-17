using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Execution.ExecutionSupport;

namespace Gehtsoft.EF.Test.QueryModel.Execution
{
    /// <summary>
    /// Phase 1, step 7: hand-built models compiled by each dialect's generator and run on every connection. The
    /// expected rows are computed from the seeded data.
    /// </summary>
    public sealed class ExecutionTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private static readonly TableDescriptor gItems = AllEntities.Get<Qm1Item>().TableDescriptor;
        private static readonly TableDescriptor gGroups = AllEntities.Get<Qm1Group>().TableDescriptor;

        private static TableDescriptor.ColumnInfo I(string property) => gItems[property];
        private static TableDescriptor.ColumnInfo G(string property) => gGroups[property];

        private readonly SqlConnectionFixtureBase mFixture;

        public ExecutionTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private void Run(string connectionName, Action<SqlDbConnection> body)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            Create(connection);
            try
            {
                body(connection);
            }
            finally
            {
                Drop(connection);
            }
        }

        // items i INNER JOIN groups g ON i.grp = g.id
        private static (SqlSelect Select, SqlTableSource Items, SqlTableSource Groups) Joined()
        {
            var items = new SqlTableSource(gItems);
            var groups = new SqlTableSource(gGroups);
            var select = new SqlSelect(items);
            select.From.Add(new SqlFromItem(groups, TableJoinType.Inner,
                SqlFactory.Eq(SqlFactory.Column(items, I(nameof(Qm1Item.Group))), SqlFactory.Column(groups, G(nameof(Qm1Group.Id))))));
            return (select, items, groups);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void Select_Join_Where_GroupBy_Having_OrderBy(string connectionName) => Run(connectionName, connection =>
        {
            var (select, items, groups) = Joined();
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(groups, G(nameof(Qm1Group.Name))), "g"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "n"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(items, I(nameof(Qm1Item.Qty)))), "q"));
            select.Where = SqlFactory.Gt(SqlFactory.Column(items, I(nameof(Qm1Item.Price))), SqlFactory.Value(0.75, DbType.Double));
            select.GroupBy.Add(SqlFactory.Column(groups, G(nameof(Qm1Group.Name))));
            select.Having = SqlFactory.Ge(SqlFactory.Aggregate(AggFn.Count), SqlFactory.Number(1));
            select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(groups, G(nameof(Qm1Group.Name))), SortDir.Desc));

            var actual = Rows(connection, select, new[] { typeof(string), typeof(int), typeof(int) })
                .Select(r => ((string)r[0], (int)r[1], (int)r[2])).ToList();
            var expected = Items.Where(i => i.Price > 0.75).GroupBy(i => i.Group)
                .Select(g => (g.Key, g.Count(), g.Sum(i => i.Qty))).OrderByDescending(g => g.Key).ToList();
            actual.Should().Equal(expected);
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void Subqueries_In_Exists_Scalar(string connectionName) => Run(connectionName, connection =>
        {
            // groups that have an item with qty > 4, by IN and by a correlated EXISTS; and the max price per row
            var inner = new SqlSelect(new SqlTableSource(gItems));
            var innerItems = (SqlTableSource)inner.From[0].Source;
            inner.Columns.Add(new SqlResultColumn(SqlFactory.Column(innerItems, I(nameof(Qm1Item.Group)))));
            inner.Where = SqlFactory.Gt(SqlFactory.Column(innerItems, I(nameof(Qm1Item.Qty))), SqlFactory.Value(4, DbType.Int32));

            var groups = new SqlTableSource(gGroups);
            var byIn = new SqlSelect(groups) { Where = SqlFactory.In(SqlFactory.Column(groups, G(nameof(Qm1Group.Id))), inner) };
            byIn.Columns.Add(new SqlResultColumn(SqlFactory.Column(groups, G(nameof(Qm1Group.Name)))));
            byIn.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(groups, G(nameof(Qm1Group.Name)))));

            var expected = Items.Where(i => i.Qty > 4).Select(i => i.Group).Distinct().OrderBy(g => g).ToList();
            Rows(connection, byIn, new[] { typeof(string) }).Select(r => (string)r[0]).Should().Equal(expected);

            var groups2 = new SqlTableSource(gGroups);
            var correlatedItems = new SqlTableSource(gItems);
            var correlated = new SqlSelect(correlatedItems)
            {
                Where = SqlFactory.And(
                    SqlFactory.Eq(SqlFactory.Column(correlatedItems, I(nameof(Qm1Item.Group))), SqlFactory.Column(groups2, G(nameof(Qm1Group.Id)))),
                    SqlFactory.Gt(SqlFactory.Column(correlatedItems, I(nameof(Qm1Item.Qty))), SqlFactory.Value(4, DbType.Int32)))
            };
            var byExists = new SqlSelect(groups2) { Where = SqlFactory.Exists(correlated) };
            byExists.Columns.Add(new SqlResultColumn(SqlFactory.Column(groups2, G(nameof(Qm1Group.Name)))));
            byExists.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(groups2, G(nameof(Qm1Group.Name)))));
            Rows(connection, byExists, new[] { typeof(string) }).Select(r => (string)r[0]).Should().Equal(expected);

            var maxItems = new SqlTableSource(gItems);
            var max = new SqlSelect(maxItems);
            max.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Max, SqlFactory.Column(maxItems, I(nameof(Qm1Item.Price))))));
            var items = new SqlTableSource(gItems);
            var withScalar = new SqlSelect(items);
            withScalar.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            withScalar.Columns.Add(new SqlResultColumn(SqlFactory.Subquery(max), "m"));
            withScalar.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            Rows(connection, withScalar, new[] { typeof(string), typeof(double) })
                .Select(r => ((string)r[0], (double)r[1]))
                .Should().Equal(Items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => (i.Name, Items.Max(x => x.Price))));
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void Union(string connectionName) => Run(connectionName, connection =>
        {
            var cheap = new SqlSelect(new SqlTableSource(gItems));
            var cheapItems = (SqlTableSource)cheap.From[0].Source;
            var name = new SqlResultColumn(SqlFactory.Column(cheapItems, I(nameof(Qm1Item.Name))), "n");
            cheap.Columns.Add(name);
            cheap.Where = SqlFactory.Ls(SqlFactory.Column(cheapItems, I(nameof(Qm1Item.Price))), SqlFactory.Value(1.0, DbType.Double));

            var groups = new SqlSelect(new SqlTableSource(gGroups));
            groups.Columns.Add(new SqlResultColumn(SqlFactory.Column((SqlTableSource)groups.From[0].Source, G(nameof(Qm1Group.Name))), "n"));

            var union = new SqlUnion { Parts = { new SqlUnionPart(cheap, false), new SqlUnionPart(groups, true) } };
            union.OrderBy.Add(new SqlUnionOrder(name));

            // mixed-case names sort by the collation of the database: binary on SQLite and Oracle, case-insensitive elsewhere
            var names = Items.Where(i => i.Price < 1.0).Select(i => i.Name).Concat(Groups).ToList();
            var actual = Rows(connection, union, new[] { typeof(string) }).Select(r => (string)r[0]).ToList();
            actual.Should().BeEquivalentTo(names);
            (actual.SequenceEqual(names.OrderBy(n => n, StringComparer.Ordinal)) || actual.SequenceEqual(names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)))
                .Should().BeTrue("the union is ordered by name: [{0}]", string.Join(", ", actual));
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void Insert_Update_Delete(string connectionName) => Run(connectionName, connection =>
        {
            int groupB = Convert.ToInt32(Rows(connection, IdOfGroup("B"), new[] { typeof(int) }).Single()[0]);

            // Oracle's autoincrement is a sequence the insert must name; that is the dialect's work of Phase 2, so the
            // ids are given explicitly there for now
            bool explicitIds = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver == "oracle";

            // insert of values, one of them a NULL value
            var insert = new SqlInsert(new SqlTableSource(gItems));
            if (explicitIds)
                insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Id)), SqlFactory.Value(1000, DbType.Int32)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Group)), SqlFactory.Value(groupB, DbType.Int32)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Name)), SqlFactory.Value("date", DbType.String)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Qty)), SqlFactory.Param("qty", DbType.Int32)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Price)), SqlFactory.Value(9.25, DbType.Double)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Flag)), SqlFactory.Value(true, DbType.Boolean)));
            insert.Values.Add(new SqlAssignment(I(nameof(Qm1Item.Sold)), SqlFactory.Value(null, DbType.DateTime)));
            Execute(connection, insert, q => q.BindParam("qty", 11)).Should().Be(1);

            // update with a subquery: every item of group B gets the highest qty of all items
            var maxItems = new SqlTableSource(gItems);
            var max = new SqlSelect(maxItems);
            max.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Max, SqlFactory.Column(maxItems, I(nameof(Qm1Item.Qty))))));
            var target = new SqlTableSource(gItems);
            var update = new SqlUpdate(target) { Where = SqlFactory.Eq(SqlFactory.Column(target, I(nameof(Qm1Item.Group))), SqlFactory.Value(groupB, DbType.Int32)) };
            update.Set.Add(new SqlAssignment(I(nameof(Qm1Item.Price)), SqlFactory.Add(SqlFactory.Column(target, I(nameof(Qm1Item.Price))), SqlFactory.Number(1))));
            update.Set.Add(new SqlAssignment(I(nameof(Qm1Item.Qty)), SqlFactory.Subquery(max)));
            // MySQL and MariaDB refuse a subquery over the updated table; the derived-table wrap that makes it
            // valid there is Phase 2
            bool selfReference = connection.GetLanguageSpecifics().SelfReferenceInDeleteAllowed;
            if (!selfReference)
                update.Set.RemoveAt(1);
            Execute(connection, update).Should().Be(3);

            var items = new SqlTableSource(gItems);
            var check = new SqlSelect(items) { Where = SqlFactory.Eq(SqlFactory.Column(items, I(nameof(Qm1Item.Group))), SqlFactory.Value(groupB, DbType.Int32)) };
            check.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            check.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Qty)))));
            check.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Price)))));
            check.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Sold)))));
            check.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            var rows = Rows(connection, check, new[] { typeof(string), typeof(int), typeof(double), typeof(DateTime) });
            rows.Select(r => (string)r[0]).Should().Equal("banana", "blueberry", "date");
            rows.Select(r => (double)r[2]).Should().Equal(1.5, 5.0, 10.25);
            if (selfReference)
                rows.Select(r => (int)r[1]).Should().OnlyContain(q => q == 11);
            rows[2][3].Should().BeNull();

            // insert from a select: copy group names as items of group B
            var groups = new SqlTableSource(gGroups);
            var source = new SqlSelect(groups);
            if (explicitIds)
                source.Columns.Add(new SqlResultColumn(SqlFactory.Add(SqlFactory.Column(groups, G(nameof(Qm1Group.Id))), SqlFactory.Number(2000)), "i"));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Value(groupB, DbType.Int32), "g"));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Column(groups, G(nameof(Qm1Group.Name))), "n"));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Value(0, DbType.Int32), "q"));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Value(0.0, DbType.Double), "p"));
            source.Columns.Add(new SqlResultColumn(SqlFactory.Value(false, DbType.Boolean), "f"));
            var copy = new SqlInsert(new SqlTableSource(gItems)) { Source = source };
            if (explicitIds)
                copy.SourceColumns.Add(I(nameof(Qm1Item.Id)));
            copy.SourceColumns.AddRange(new[] { I(nameof(Qm1Item.Group)), I(nameof(Qm1Item.Name)), I(nameof(Qm1Item.Qty)), I(nameof(Qm1Item.Price)), I(nameof(Qm1Item.Flag)) });
            Execute(connection, copy).Should().Be(3);

            // delete with a condition
            var deleteTarget = new SqlTableSource(gItems);
            var delete = new SqlDelete(deleteTarget)
            {
                Where = SqlFactory.Or(
                    SqlFactory.Eq(SqlFactory.Column(deleteTarget, I(nameof(Qm1Item.Qty))), SqlFactory.Value(0, DbType.Int32)),
                    SqlFactory.IsNull(SqlFactory.Column(deleteTarget, I(nameof(Qm1Item.Sold)))))
            };
            Execute(connection, delete).Should().Be(3 + 1 + Items.Count(i => i.Sold == null));
        });

        private static SqlSelect IdOfGroup(string name)
        {
            var groups = new SqlTableSource(gGroups);
            var select = new SqlSelect(groups) { Where = SqlFactory.Eq(SqlFactory.Column(groups, G(nameof(Qm1Group.Name))), SqlFactory.Value(name, DbType.String)) };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(groups, G(nameof(Qm1Group.Id)))));
            return select;
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void Predicates_Functions_Aggregates(string connectionName) => Run(connectionName, connection =>
        {
            var items = new SqlTableSource(gItems);
            SqlExpr name = SqlFactory.Column(items, I(nameof(Qm1Item.Name)));

            // LIKE, IS NULL, NOT, IN list
            var select = new SqlSelect(items)
            {
                Where = SqlFactory.And(
                    SqlFactory.Like(name, SqlFactory.Value("b%", DbType.String)),
                    SqlFactory.Not(SqlFactory.IsNull(SqlFactory.Column(items, I(nameof(Qm1Item.Sold))))),
                    SqlFactory.In(SqlFactory.Column(items, I(nameof(Qm1Item.Qty))), SqlFactory.List(SqlFactory.Value(2, DbType.Int32), SqlFactory.Value(5, DbType.Int32))))
            };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Call(SqlFunctionId.Upper, name), "u"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Call(SqlFunctionId.Length, name), "l"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Call(SqlFunctionId.Year, SqlFactory.Column(items, I(nameof(Qm1Item.Sold)))), "y"));
            select.OrderBy.Add(new SqlOrderItem(name));

            var expected = Items.Where(i => i.Name.StartsWith("b") && i.Sold != null && (i.Qty == 2 || i.Qty == 5))
                .OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => (i.Name.ToUpperInvariant(), i.Name.Length, i.Sold.Value.Year)).ToList();
            Rows(connection, select, new[] { typeof(string), typeof(int), typeof(int) })
                .Select(r => ((string)r[0], (int)r[1], (int)r[2])).Should().Equal(expected);

            // aggregates: COUNT(*), COUNT(DISTINCT), MIN, MAX, AVG
            var groupsOf = new SqlSelect(new SqlTableSource(gItems));
            var src = (SqlTableSource)groupsOf.From[0].Source;
            groupsOf.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count), "n"));
            groupsOf.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count, SqlFactory.Column(src, I(nameof(Qm1Item.Group))), true), "d"));
            groupsOf.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Min, SqlFactory.Column(src, I(nameof(Qm1Item.Qty)))), "mn"));
            groupsOf.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Max, SqlFactory.Column(src, I(nameof(Qm1Item.Qty)))), "mx"));
            groupsOf.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Avg, SqlFactory.Column(src, I(nameof(Qm1Item.Price)))), "a", DbType.Double));
            object[] row = Rows(connection, groupsOf, new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(double) }).Single();
            ((int)row[0]).Should().Be(Items.Length);
            ((int)row[1]).Should().Be(Items.Select(i => i.Group).Distinct().Count());
            ((int)row[2]).Should().Be(Items.Min(i => i.Qty));
            ((int)row[3]).Should().Be(Items.Max(i => i.Qty));
            ((double)row[4]).Should().BeApproximately(Items.Average(i => i.Price), 1e-9);
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void Booleans_ThroughTheRewrite(string connectionName) => Run(connectionName, connection =>
        {
            var items = new SqlTableSource(gItems);
            SqlExpr flag = SqlFactory.Column(items, I(nameof(Qm1Item.Flag)));
            SqlExpr qtyOver2 = SqlFactory.Gt(SqlFactory.Column(items, I(nameof(Qm1Item.Qty))), SqlFactory.Number(2));

            List<string> Names(SqlExpr where)
            {
                var select = new SqlSelect(items) { Where = where };
                select.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
                select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
                return Rows(connection, select, new[] { typeof(string) }).Select(r => (string)r[0]).ToList();
            }

            List<string> Expected(Func<(string Group, string Name, int Qty, double Price, bool Flag, DateTime? Sold), bool> where) =>
                Items.Where(where).Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

            Names(flag).Should().Equal(Expected(i => i.Flag));
            Names(SqlFactory.Not(flag)).Should().Equal(Expected(i => !i.Flag));
            Names(SqlFactory.Eq(flag, qtyOver2)).Should().Equal(Expected(i => i.Flag == i.Qty > 2));
            Names(SqlFactory.And(flag, SqlFactory.Not(qtyOver2))).Should().Equal(Expected(i => i.Flag && !(i.Qty > 2)));
            Names(SqlFactory.True).Should().Equal(Expected(_ => true));
            Names(SqlFactory.False).Should().BeEmpty();

            var values = new SqlSelect(items);
            values.Columns.Add(new SqlResultColumn(qtyOver2, "big", DbType.Boolean));
            values.Columns.Add(new SqlResultColumn(SqlFactory.Case(flag, SqlFactory.Number(1), SqlFactory.Number(0)), "f"));
            values.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            Rows(connection, values, new[] { typeof(bool), typeof(int) }).Select(r => ((bool)r[0], (int)r[1]))
                .Should().Equal(Items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => (i.Qty > 2, i.Flag ? 1 : 0)));
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void DerivedTable_AndCaller_Parameters(string connectionName) => Run(connectionName, connection =>
        {
            var inner = new SqlSelect(new SqlTableSource(gItems));
            var innerItems = (SqlTableSource)inner.From[0].Source;
            var price = new SqlResultColumn(SqlFactory.Column(innerItems, I(nameof(Qm1Item.Price))), "pr");
            var itemName = new SqlResultColumn(SqlFactory.Column(innerItems, I(nameof(Qm1Item.Name))));
            inner.Columns.Add(price);
            inner.Columns.Add(itemName);
            inner.Where = SqlFactory.Ge(SqlFactory.Column(innerItems, I(nameof(Qm1Item.Qty))), SqlFactory.Param("minQty", DbType.Int32));
            var derived = new SqlQuerySource(inner);
            var outer = new SqlSelect(derived) { Where = SqlFactory.Gt(SqlFactory.Output(derived, price), SqlFactory.Param("minPrice", DbType.Double)) };
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Output(derived, itemName)));
            outer.OrderBy.Add(new SqlOrderItem(SqlFactory.Output(derived, itemName)));

            Rows(connection, outer, new[] { typeof(string) }, q =>
            {
                q.BindParam("minQty", 2);
                q.BindParam("minPrice", 1.0);
            }).Select(r => (string)r[0]).Should().Equal(Items.Where(i => i.Qty >= 2 && i.Price > 1.0).Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal));
        });

        [Theory]
        [MemberData(nameof(Connections))]
        public void Paging_AndHierarchy_InTheStandardForm(string connectionName) => Run(connectionName, connection =>
        {
            string driver = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver;
            if (driver != "sqlite" && driver != "npgsql")
                Assert.Skip("The standard form of paging and of a hierarchy is valid on SQLite and PostgreSQL; the other dialects get theirs in Phase 2.");

            var items = new SqlTableSource(gItems);
            var paged = new SqlSelect(items) { Skip = 1, Limit = 2 };
            paged.Columns.Add(new SqlResultColumn(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            paged.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(items, I(nameof(Qm1Item.Name)))));
            Rows(connection, paged, new[] { typeof(string) }).Select(r => (string)r[0])
                .Should().Equal(Items.Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal).Skip(1).Take(2));

            var tree = new SqlHierarchySource(gGroups, G(nameof(Qm1Group.Parent)), null, idOnly: false);
            var walk = new SqlSelect(tree);
            walk.Columns.Add(new SqlResultColumn(SqlFactory.Output(tree, tree.Level)));
            walk.OrderBy.Add(new SqlOrderItem(SqlFactory.Output(tree, tree.Level)));
            Rows(connection, walk, new[] { typeof(int) }).Select(r => (int)r[0]).Should().Equal(1, 2, 2);
        });
    }
}
