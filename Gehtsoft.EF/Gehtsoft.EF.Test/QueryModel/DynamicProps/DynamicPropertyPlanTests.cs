using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.DynamicProps
{
    /// <summary>An owner of dynamic properties for the tests of the plans (Phase 5 step 4).</summary>
    [Entity(Scope = "qm_dplan", Table = "qmpl_owner")]
    [DynamicProperties]
    public class QmplOwner : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    /// <summary>An entity that references the owner: its row keeps the owner from being deleted.</summary>
    [Entity(Scope = "qm_dplan", Table = "qmpl_item")]
    public class QmplItem
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey]
        public QmplOwner Owner { get; set; }
    }

    /// <summary>
    /// Phase 5 step 4 (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md): which way a delete by a condition takes. A condition
    /// that reads the side table, or that holds a text leaf nothing can look into (decision 3), reads the keys first.
    /// </summary>
    public class DynamicPropertyPlanTests
    {
        private static bool ReadsSideTable(Action<EntityQueryConditionBuilder> where)
            => ReadsSideTable((_, w) => where(w));

        private static bool ReadsSideTable(Action<SqlDbConnection, EntityQueryConditionBuilder> where)
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery<QmdpOwner>();
            where(connection, query.Where);
            query.Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            return DynamicPropertiesPlanner.ReadsSideTable(AllEntities.Get<QmdpOwner>(), query.Where.BaseWhere.ConditionBuilder);
        }

        [Fact]
        public void NoCondition_DoesNotReadTheSideTable()
            => ReadsSideTable(_ => { }).Should().BeFalse();

        [Fact]
        public void ARegularColumn_DoesNotReadTheSideTable()
            => ReadsSideTable(w => w.Property(nameof(QmdpOwner.Name)).Eq("a")).Should().BeFalse();

        [Fact]
        public void AProperty_ReadsTheSideTable()
            => ReadsSideTable(w => w.DynamicPropertyOf<QmdpOwner>("color").Eq("red")).Should().BeTrue();

        [Fact]
        public void APresenceCheck_ReadsTheSideTable()
            => ReadsSideTable(w => w.DynamicPropertyOf<QmdpOwner>("color").IsNull()).Should().BeTrue();

        [Fact]
        public void ASubqueryOfAnotherTable_DoesNotReadTheSideTable()
            => ReadsSideTable((connection, w) =>
            {
                using var items = connection.GetSelectEntitiesQueryBase<QmdpItem>();
                items.AddToResultset(nameof(QmdpItem.Owner));
                w.Property(nameof(QmdpOwner.Id)).In().Query(items);
            }).Should().BeFalse();

        [Fact]
        public void ASubqueryThatReadsAProperty_ReadsTheSideTable()
            => ReadsSideTable((connection, w) =>
            {
                using var owners = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
                owners.AddToResultset(nameof(QmdpOwner.Id));
                owners.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                w.Property(nameof(QmdpOwner.Id)).In().Query(owners);
            }).Should().BeTrue();

        [Fact]
        public void ATextLeaf_IsTakenAsReadingTheSideTable_WhateverItsText()
            => ReadsSideTable(w =>
            {
                w.Property(nameof(QmdpOwner.Name)).Eq("a");
                w.Add(LogOp.And, "1 = 1");
            }).Should().BeTrue();
    }

    /// <summary>
    /// Phase 5 step 4 (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md): the plans of a delete and an update by a condition, on
    /// every connection. Three owners: A (name a, color red), B and C (name b, color red), D (name d, no properties).
    /// </summary>
    public sealed class DynamicPropertyPlanDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public DynamicPropertyPlanDbTests(SqlConnectionFixtureBase fixture)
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
                using (var query = connection.GetCreateEntityQuery<QmplOwner>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmplItem>())
                    query.Execute();

                A = Insert("a", true);
                B = Insert("b", true);
                C = Insert("b", true);
                D = Insert("d", false);
            }

            private int Insert(string name, bool red)
            {
                var owner = new QmplOwner { Name = name };
                var bag = owner.InitializeDynamicProperties();
                if (red)
                {
                    bag.Set("color", "red");
                    bag.Set("size", owner.Name.Length);
                }
                using (var query = Connection.GetInsertEntityQuery<QmplOwner>())
                    query.Execute(owner);
                return owner.Id;
            }

            public void Reference(int owner)
            {
                using (var query = Connection.GetInsertEntityQuery<QmplItem>())
                    query.Execute(new QmplItem { Owner = new QmplOwner { Id = owner } });
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<QmplItem>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmplOwner>())
                    query.Execute();
            }

            public void Dispose() => Drop(Connection);
        }

        private static List<string> Names(SqlDbConnection connection)
        {
            using (var query = connection.GetSelectEntitiesQuery<QmplOwner>())
            {
                query.AddOrderBy(nameof(QmplOwner.Id));
                return query.ReadAll<QmplOwner>().Select(o => o.Name).ToList();
            }
        }

        private static int PropertyRows(SqlDbConnection connection, int? owner = null)
        {
            string text = "SELECT COUNT(*) FROM qmpl_owner_props";
            if (owner != null)
                text += " WHERE owner = " + owner.Value;
            using (var query = connection.GetQuery(text, true))
            {
                query.ExecuteReader();
                query.ReadNext();
                return query.GetValue<int>(0);
            }
        }

        private static string Color(SqlDbConnection connection, int owner)
        {
            using (var query = connection.GetSelectEntitiesQueryBase<QmplOwner>())
            {
                query.AddDynamicPropertyToResultset<QmplOwner>("color", DynamicPropertyValueType.String, "color");
                query.Where.Property(nameof(QmplOwner.Id)).Eq(owner);
                query.Execute();
                return query.ReadNext() ? query.GetValue<string>(0) : null;
            }
        }

        private static void ShouldUseEveryParameterOnce(SqlDbQuery query)
        {
            var names = query.ObservedParameters().Select(p => p.Name).ToList();
            names.Should().HaveCount(1, "the value of the owner condition is one parameter of the command");
            query.CommandText.Should().Contain(names[0], "the command uses every parameter it carries");
        }

        // the properties color (string), size (integer) and weight (real) of an owner, null where it has none
        private static (string Color, int? Size, double? Weight) Properties(SqlDbConnection connection, int owner)
        {
            using (var query = connection.GetSelectEntitiesQueryBase<QmplOwner>())
            {
                // the aliases are not the names: SIZE is a reserved word on Oracle
                query.AddDynamicPropertyToResultset<QmplOwner>("color", DynamicPropertyValueType.String, "p_color");
                query.AddDynamicPropertyToResultset<QmplOwner>("size", DynamicPropertyValueType.Integer, "p_size");
                query.AddDynamicPropertyToResultset<QmplOwner>("weight", DynamicPropertyValueType.Real, "p_weight");
                query.Where.Property(nameof(QmplOwner.Id)).Eq(owner);
                query.Execute();
                query.ReadNext().Should().BeTrue();
                return (query.IsNull(0) ? null : query.GetValue<string>(0),
                        query.IsNull(1) ? null : query.GetValue<int>(1),
                        query.IsNull(2) ? null : query.GetValue<double>(2));
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task TheRowsOfOneEntity_AreWrittenAsynchronously(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            var owner = new QmplOwner { Name = "e" };
            var bag = owner.InitializeDynamicProperties();
            bag.Set("color", "green");
            bag.Set("size", 3);
            using (var query = s.Connection.GetInsertEntityQuery<QmplOwner>())
                await query.ExecuteAsync(owner);
            Properties(s.Connection, owner.Id).Should().Be(("green", 3, null));

            bag.Set("color", "blue");
            bag.Remove("size");
            bag.Set("weight", 2.5);
            using (var query = s.Connection.GetUpdateEntityQuery<QmplOwner>())
                await query.ExecuteAsync(owner);
            Properties(s.Connection, owner.Id).Should().Be(("blue", null, 2.5));

            using (var query = s.Connection.GetDeleteEntityQuery<QmplOwner>())
                await query.ExecuteAsync(owner);
            Names(s.Connection).Should().Equal("a", "b", "b", "d");
            PropertyRows(s.Connection, owner.Id).Should().Be(0);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADeleteByARegularColumn_PreparedFirst_IsOneCommand_ThatCarriesItsValueOnce(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmplOwner>())
            {
                query.Where.Property(nameof(QmplOwner.Name)).Eq("b");
                // the command of the query is the one command that deletes the property rows and the owners
                query.PrepareQuery();
                query.Query.CommandText.Should().ContainEquivalentOf("qmpl_owner_props", "the property rows go in the same command");
                ShouldUseEveryParameterOnce(query.Query);

                query.Execute();
                ShouldUseEveryParameterOnce(query.Query);
                query.Execute();
                ShouldUseEveryParameterOnce(query.Query);
            }

            Names(s.Connection).Should().Equal("a", "d");
            PropertyRows(s.Connection).Should().Be(2, "the rows of A stay");
            PropertyRows(s.Connection, s.A).Should().Be(2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADeleteByATextLeaf_ReadsTheKeysFirst_AndCountsTheOwners(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmplOwner>())
            {
                query.Where.Property(nameof(QmplOwner.Name)).Eq("b");
                query.Where.Add(LogOp.And, "1 = 1");
                query.Execute().Should().Be(2, "the plan counts the owners it deleted");
                query.Query.CommandText.Should().BeEmpty("the plan runs commands of its own");
            }

            Names(s.Connection).Should().Equal("a", "d");
            PropertyRows(s.Connection).Should().Be(2);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task ADeleteByAProperty_ThatFailsOnAnOwner_ChangesNothing(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Reference(s.C);

            Action act = () =>
            {
                using (var query = s.Connection.GetMultiDeleteEntityQuery<QmplOwner>())
                {
                    query.Where.DynamicPropertyOf<QmplOwner>("color").Eq("red");
                    query.Execute();
                }
            };
            act.Should().Throw<Exception>("C is referenced");
            Names(s.Connection).Should().Equal("a", "b", "b", "d");
            PropertyRows(s.Connection).Should().Be(6, "the property rows are deleted in the same transaction as the owners");

            Func<Task> actAsync = async () =>
            {
                using (var query = s.Connection.GetMultiDeleteEntityQuery<QmplOwner>())
                {
                    query.Where.DynamicPropertyOf<QmplOwner>("color").Eq("red");
                    await query.ExecuteAsync();
                }
            };
            await actAsync.Should().ThrowAsync<Exception>("C is referenced");
            Names(s.Connection).Should().Equal("a", "b", "b", "d");
            PropertyRows(s.Connection).Should().Be(6);
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public async Task AnUpdateByAParameterTheCallerBound_PreparedFirst_ReachesThePlan(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));

            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmplOwner>())
            {
                query.AddUpdateColumn(nameof(QmplOwner.Name), "x");
                query.SetDynamicProperty("color", "green");
                query.Where.Property(nameof(QmplOwner.Name)).Eq().Parameter("who");
                query.Where.And().Property(nameof(QmplOwner.Id)).Gt(0);
                query.BindParam("who", "b");
                // the owner update is compiled and its values bound on the query: the plan copies only the parameter
                // the caller bound by name
                query.PrepareQuery();
                query.Execute().Should().Be(2, "the matched owners are counted");
            }

            Names(s.Connection).Should().Equal("a", "x", "x", "d");
            Color(s.Connection, s.A).Should().Be("red");
            Color(s.Connection, s.B).Should().Be("green");
            Color(s.Connection, s.C).Should().Be("green");
            Color(s.Connection, s.D).Should().BeNull();

            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmplOwner>())
            {
                query.RemoveDynamicProperty("color");
                query.Where.Property(nameof(QmplOwner.Name)).Eq().Parameter("who");
                query.BindParam("who", "x");
                (await query.ExecuteAsync()).Should().Be(2);
            }

            Color(s.Connection, s.B).Should().BeNull();
            Color(s.Connection, s.C).Should().BeNull();
            PropertyRows(s.Connection).Should().Be(4, "A keeps its two, B and C keep their size");
        }
    }
}
