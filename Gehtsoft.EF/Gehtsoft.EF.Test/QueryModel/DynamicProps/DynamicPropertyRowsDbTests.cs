using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

using Vt = Gehtsoft.EF.Db.SqlDb.EntityQueries.DynamicPropertyValueType;

namespace Gehtsoft.EF.Test.QueryModel.DynamicProps
{
    /// <summary>
    /// The safety net of Phase 5 step 0 (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md): the rows the fluent
    /// dynamic-property API selects, deletes and updates, on every connection. Four owners:
    /// A (name a, color red, size 5), B (name b, color blue, size 7), C (name c, no properties),
    /// D (name d, color red, size 10, weight 1.5).
    ///
    /// The tests skipped here are enabled by the step their reason names: ORDER BY, GROUP BY and HAVING without a prior
    /// projection (step 1), and a NOT over a property comparison, where an absent property is NULL (step 3; today it
    /// selects the owner without the property too).
    /// </summary>
    public sealed class DynamicPropertyRowsDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private const string Step3 = "Phase 5 step 3: NOT over a dynamic-property comparison treats an absent property as NULL";

        private readonly SqlConnectionFixtureBase mFixture;

        public DynamicPropertyRowsDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private sealed class Seeded : IDisposable
        {
            public SqlDbConnection Connection { get; }
            public int A { get; }
            public int B { get; }
            public int C { get; }
            public int D { get; }

            public Seeded(SqlDbConnection connection)
            {
                Connection = connection;
                Drop(connection);
                using (var query = connection.GetCreateEntityQuery<QmdpOwner>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmdpItem>())
                    query.Execute();

                A = Insert("a", b => { b.Set("color", "red"); b.Set("size", 5); });
                B = Insert("b", b => { b.Set("color", "blue"); b.Set("size", 7); });
                C = Insert("c", null);
                D = Insert("d", b => { b.Set("color", "red"); b.Set("size", 10); b.Set("weight", 1.5); });
            }

            private int Insert(string name, Action<DynamicPropertyBag> fill)
            {
                var owner = new QmdpOwner { Name = name };
                var bag = owner.InitializeDynamicProperties();
                fill?.Invoke(bag);
                using (var query = Connection.GetInsertEntityQuery<QmdpOwner>())
                    query.Execute(owner);
                return owner.Id;
            }

            public void Item(int owner, string title)
            {
                var item = new QmdpItem { Owner = new QmdpOwner { Id = owner }, Title = title };
                using (var query = Connection.GetInsertEntityQuery<QmdpItem>())
                    query.Execute(item);
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<QmdpItem>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmdpOwner>())
                    query.Execute();
            }

            public void Dispose() => Drop(Connection);
        }

        private static List<int> Ids(SelectEntitiesQueryBase query)
        {
            var ids = new List<int>();
            query.Execute();
            while (query.ReadNext())
                ids.Add(query.GetValue<int>(0));
            return ids;
        }

        private static SelectEntitiesQueryBase Owners(SqlDbConnection connection)
        {
            var query = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(nameof(QmdpOwner.Id));
            return query;
        }

        private static List<int> Owners(SqlDbConnection connection, Action<EntityQueryConditionBuilder> where)
        {
            using (var query = Owners(connection))
            {
                where(query.Where);
                return Ids(query);
            }
        }

        private static List<string> Names(SqlDbConnection connection)
        {
            using (var query = connection.GetSelectEntitiesQuery<QmdpOwner>())
            {
                query.AddOrderBy(nameof(QmdpOwner.Id));
                return query.ReadAll<QmdpOwner>().Select(o => o.Name).ToList();
            }
        }

        private static int PropertyRows(SqlDbConnection connection)
        {
            using (var query = connection.GetQuery("SELECT COUNT(*) FROM qmdp_owner_props", true))
            {
                query.ExecuteReader();
                query.ReadNext();
                return query.GetValue<int>(0);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACondition_GivesTheSameRows_BeforeAndAfterAProjectionOfItsKey(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            using (var before = Owners(s.Connection))
            {
                before.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                before.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                Ids(before).Should().BeEquivalentTo(new[] { s.A, s.D });
            }

            using (var after = Owners(s.Connection))
            {
                after.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                after.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                Ids(after).Should().BeEquivalentTo(new[] { s.A, s.D });
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void Conditions_ComposeWithAndOrGroupsAndRegularColumns(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("color").Eq("red").And().DynamicPropertyOf<QmdpOwner>("size").Gt(6))
                .Should().BeEquivalentTo(new[] { s.D });
            Owners(s.Connection, w => w.AddGroup(LogOp.And, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("color").Eq("blue");
                    g.Or().DynamicPropertyOf<QmdpOwner>("size").Ge(10);
                }))
                .Should().BeEquivalentTo(new[] { s.B, s.D });
            Owners(s.Connection, w => w.Property(nameof(QmdpOwner.Name)).Like("a%").Or().DynamicPropertyOf<QmdpOwner>("size").Eq(7))
                .Should().BeEquivalentTo(new[] { s.A, s.B });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("weight").Gt(1.0))
                .Should().BeEquivalentTo(new[] { s.D });
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ANegatedConjunction_GivesTheSameRows_UnderBothSemantics(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            // NOT (size = 5 AND name = 'a'): for C the inner condition is NULL AND FALSE or FALSE AND FALSE, false either way
            Owners(s.Connection, w => w.AddGroup(LogOp.And | LogOp.Not, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                    g.And().Property(nameof(QmdpOwner.Name)).Eq("a");
                }))
                .Should().BeEquivalentTo(new[] { s.B, s.C, s.D });
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AConditionInsideAnEntitySubquery_SelectsByIt(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Item(s.A, "ia");
            s.Item(s.B, "ib");
            s.Item(s.C, "ic");

            List<string> Titles(Action<EntityQueryConditionBuilder, SelectEntitiesQueryBase> where)
            {
                using var owners = Owners(s.Connection);
                owners.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                using var items = s.Connection.GetSelectEntitiesQuery<QmdpItem>();
                where(items.Where, owners);
                return items.ReadAll<QmdpItem>().Select(i => i.Title).ToList();
            }

            Titles((w, owners) => w.Property(nameof(QmdpItem.Owner)).In().Query(owners)).Should().BeEquivalentTo(new[] { "ia" });
            Titles((w, owners) => w.Property(nameof(QmdpItem.Owner)).NotIn().Query(owners)).Should().BeEquivalentTo(new[] { "ib", "ic" });
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACount_ByAPropertyCondition(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var query = s.Connection.GetSelectEntitiesCountQuery<QmdpOwner>();
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            query.RowCount.Should().Be(2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AProjection_ReadsTheDecodedValues(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var query = Owners(s.Connection);
            query.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.Integer, "sz");
            query.AddDynamicPropertyToResultset<QmdpOwner>("weight", Vt.Real, "wt");
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            query.AddOrderBy(nameof(QmdpOwner.Id));
            query.Execute();
            var rows = new List<(int Id, int Size, double? Weight)>();
            while (query.ReadNext())
                rows.Add((query.GetValue<int>(0), query.GetValue<int>(1), query.IsNull(2) ? (double?)null : query.GetValue<double>(2)));
            rows.Should().Equal((s.A, 5, null), (s.D, 10, 1.5));
        }

        // ENTITY_WHERE_PROBLEM.md: one predicate with a value in the two statements of one command
        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiDelete_ByARegularCondition_DeletesOwnersAndTheirProperties(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.Property(nameof(QmdpOwner.Name)).Eq("b");
                query.Execute();
                Names(s.Connection).Should().Equal("a", "c", "d");
                PropertyRows(s.Connection).Should().Be(5);

                query.Execute();
                Names(s.Connection).Should().Equal("a", "c", "d");
                PropertyRows(s.Connection).Should().Be(5);
            }
        }

        // ENTITY_WHERE_PROBLEM.md: the predicate reads the side table, so the keys are read first
        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiDelete_ByAPropertyCondition_DeletesOwnersAndTheirProperties(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                query.Execute().Should().Be(2);
                Names(s.Connection).Should().Equal("b", "c");
                PropertyRows(s.Connection).Should().Be(2);

                query.Execute().Should().Be(0);
                Names(s.Connection).Should().Equal("b", "c");
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiDelete_ByANegatedConjunction(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.AddGroup(LogOp.And | LogOp.Not, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                    g.And().Property(nameof(QmdpOwner.Name)).Eq("a");
                });
                query.Execute();
            }
            Names(s.Connection).Should().Equal("a");
            PropertyRows(s.Connection).Should().Be(2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiUpdate_ByAPropertyCondition_ChangesColumnsAndProperties(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.AddUpdateColumn(nameof(QmdpOwner.Name), "u");
                query.SetDynamicProperty("flag", true);
                query.RemoveDynamicProperty("size");
                query.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(7);
                query.Execute().Should().Be(2);
            }
            Names(s.Connection).Should().Equal("a", "u", "c", "u");
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("flag").Eq(true)).Should().BeEquivalentTo(new[] { s.B, s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("size").Ge(0)).Should().BeEquivalentTo(new[] { s.A });
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiUpdate_OfColumnsOnly_ByAPropertyCondition(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.AddUpdateColumn(nameof(QmdpOwner.Name), "r");
                query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                query.Execute();
                query.Execute();
            }
            Names(s.Connection).Should().Equal("r", "b", "c", "r");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiUpdate_ByARegularCondition_ChangesProperties_Twice(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.SetDynamicProperty("color", "green");
                query.Where.Property(nameof(QmdpOwner.Name)).In().Values("a", "c");
                query.Execute().Should().Be(2);
                query.Execute().Should().Be(2);
            }
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("color").Eq("green")).Should().BeEquivalentTo(new[] { s.A, s.C });
            PropertyRows(s.Connection).Should().Be(8);
        }

        // ---- step 2: the absence check ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void IsNullAndNotNull_SelectByThePresenceOfAPropertyOfAnyType(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            // C gets a boolean and a date, so that every type is present somewhere
            using (var update = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                update.SetDynamicProperty("flag", true);
                update.SetDynamicProperty("since", new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
                update.Where.Property(nameof(QmdpOwner.Name)).Eq("c");
                update.Execute();
            }

            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("color").IsNull()).Should().BeEquivalentTo(new[] { s.C });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("color").NotNull()).Should().BeEquivalentTo(new[] { s.A, s.B, s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("size").NotNull()).Should().BeEquivalentTo(new[] { s.A, s.B, s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("weight").NotNull()).Should().BeEquivalentTo(new[] { s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("flag").NotNull()).Should().BeEquivalentTo(new[] { s.C });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("since").IsNull()).Should().BeEquivalentTo(new[] { s.A, s.B, s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("absent").IsNull()).Should().BeEquivalentTo(new[] { s.A, s.B, s.C, s.D });
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("absent").NotNull()).Should().BeEmpty();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void IsNullAndNotNull_UnderANegation_AndWithOtherConditions(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            // two-valued: NOT IsNull is NotNull, whatever the order of calls and the projections
            Owners(s.Connection, w => w.AndNot().DynamicPropertyOf<QmdpOwner>("weight").IsNull()).Should().BeEquivalentTo(new[] { s.D });
            Owners(s.Connection, w => w.AndNot().DynamicPropertyOf<QmdpOwner>("weight").NotNull()).Should().BeEquivalentTo(new[] { s.A, s.B, s.C });
            Owners(s.Connection, w =>
            {
                w.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                w.And().DynamicPropertyOf<QmdpOwner>("weight").IsNull();
            }).Should().BeEquivalentTo(new[] { s.A });
            Owners(s.Connection, w =>
            {
                w.DynamicPropertyOf<QmdpOwner>("color").IsNull();
                w.Or().DynamicPropertyOf<QmdpOwner>("size").Gt(8);
            }).Should().BeEquivalentTo(new[] { s.C, s.D });

            using (var projected = Owners(s.Connection))
            {
                projected.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "c");
                projected.Where.AndNot().DynamicPropertyOf<QmdpOwner>("color").IsNull();
                Ids(projected).Should().BeEquivalentTo(new[] { s.A, s.B, s.D });
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiDelete_ByIsNullAndByNotNull(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.DynamicPropertyOf<QmdpOwner>("weight").NotNull();
                query.Execute().Should().Be(1);
            }
            Names(s.Connection).Should().Equal("a", "b", "c");
            PropertyRows(s.Connection).Should().Be(4);

            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.DynamicPropertyOf<QmdpOwner>("color").IsNull();
                query.Execute().Should().Be(1);
                query.Execute().Should().Be(0);
            }
            Names(s.Connection).Should().Equal("a", "b");
            PropertyRows(s.Connection).Should().Be(4);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiUpdate_ByIsNullAndByNotNull(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.AddUpdateColumn(nameof(QmdpOwner.Name), "n");
                query.SetDynamicProperty("color", "none");
                query.Where.DynamicPropertyOf<QmdpOwner>("color").IsNull();
                query.Execute().Should().Be(1);
            }
            Names(s.Connection).Should().Equal("a", "b", "n", "d");
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("color").IsNull()).Should().BeEmpty();

            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.RemoveDynamicProperty("size");
                query.Where.DynamicPropertyOf<QmdpOwner>("weight").NotNull();
                query.Execute().Should().Be(1);
            }
            Owners(s.Connection, w => w.DynamicPropertyOf<QmdpOwner>("size").NotNull()).Should().BeEquivalentTo(new[] { s.A, s.B });
        }

        // ---- enabled by step 1: the order of calls does not matter ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnOrder_ByAPropertyNotProjected(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            using (var whereFirst = Owners(s.Connection))
            {
                whereFirst.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(0);
                whereFirst.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer, SortDir.Desc);
                Ids(whereFirst).Should().Equal(s.D, s.B, s.A);
            }

            using (var orderFirst = Owners(s.Connection))
            {
                orderFirst.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer, SortDir.Desc);
                orderFirst.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(0);
                Ids(orderFirst).Should().Equal(s.D, s.B, s.A);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AGroup_ByAPropertyNotProjected(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var query = s.Connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(AggFn.Count, nameof(QmdpOwner.Id), "cnt");
            query.AddDynamicPropertyToGroupBy<QmdpOwner>("color", Vt.String);
            Ids(query).OrderBy(n => n).Should().Equal(1, 1, 2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AHaving_OnAPropertyNotProjected(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var query = s.Connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(AggFn.Count, nameof(QmdpOwner.Id), "cnt");
            query.AddDynamicPropertyToGroupBy<QmdpOwner>("color", Vt.String);
            query.HavingDynamicPropertyOf<QmdpOwner>("size", Vt.Integer).Sum().Gt(6);
            Ids(query).OrderBy(n => n).Should().Equal(1, 2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnOrder_ByAPropertyProjectedUnderAnotherType(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using var query = Owners(s.Connection);
            query.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.String, "size_text");
            query.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(0);
            query.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer, SortDir.Desc);
            Ids(query).Should().Equal(s.D, s.B, s.A);
        }

        // ---- enabled by step 3: an absent property is NULL under NOT too ----

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void ANegatedComparison_DoesNotSelectTheOwnerWithoutTheProperty(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            Owners(s.Connection, w => w.AndNot().DynamicPropertyOf<QmdpOwner>("size").Eq(5))
                .Should().BeEquivalentTo(new[] { s.B, s.D });

            // NOT (size = 5 OR name = 'b'): for C the inner condition is NULL OR FALSE, NULL, and NOT NULL is not true
            Owners(s.Connection, w => w.AddGroup(LogOp.And | LogOp.Not, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                    g.Or().Property(nameof(QmdpOwner.Name)).Eq("b");
                }))
                .Should().BeEquivalentTo(new[] { s.D });

            using (var projected = Owners(s.Connection))
            {
                projected.Where.AndNot().DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                projected.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.Integer, "sz");
                Ids(projected).Should().BeEquivalentTo(new[] { s.B, s.D });
            }
        }

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void AMultiDelete_ByANegatedComparison_KeepsTheOwnerWithoutTheProperty(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.AndNot().DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                query.Execute();
            }
            Names(s.Connection).Should().Equal("a", "c");

            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmdpOwner>())
            {
                query.Where.AddGroup(LogOp.And | LogOp.Not, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                    g.Or().Property(nameof(QmdpOwner.Name)).Eq("x");
                });
                query.Execute();
            }
            Names(s.Connection).Should().Equal("a", "c");
        }

        [Theory(Skip = Step3)]
        [MemberData(nameof(Connections))]
        public void AMultiUpdate_ByANegatedComparison_SkipsTheOwnerWithoutTheProperty(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.AddUpdateColumn(nameof(QmdpOwner.Name), "n");
                query.Where.AndNot().DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                query.Execute();
            }
            Names(s.Connection).Should().Equal("a", "n", "c", "n");

            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmdpOwner>())
            {
                query.AddUpdateColumn(nameof(QmdpOwner.Name), "m");
                query.SetDynamicProperty("mark", 1);
                query.Where.AndNot().DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                query.Execute().Should().Be(1);
            }
            Names(s.Connection).Should().Equal("a", "m", "c", "n");
        }
    }
}
