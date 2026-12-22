using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>
    /// The safety net of Phase 6 step 0 (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md): the rows of the LINQ shapes the
    /// phase can move, on every connection.
    ///
    /// Items: a (category x, amount 3, price 1.5, active, score 7, 2020), b (category y, amount 7, price 2.5, not active,
    /// no score, 2021), c (no category, amount 10, price 0.5, active, score 3, 2022). Owners: A (color red, size 5, active,
    /// born 2020-01-02), B (color blue, size 7, not active), C (no properties), D (color red, size 10); A has the tag x,
    /// B the tag y.
    ///
    /// The tests skipped here are enabled by the step their reason names.
    /// </summary>
    public sealed class LinqRowsDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public LinqRowsDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();


        private static readonly DateTime gBorn = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        private sealed class Seeded : IDisposable
        {
            public SqlDbConnection Connection { get; }

            public Seeded(SqlDbConnection connection)
            {
                Connection = connection;
                Drop(connection);
                using (var query = connection.GetCreateEntityQuery<QmlCategory>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmlItem>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmlOwner>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmlTag>())
                    query.Execute();

                var x = Category("x");
                var y = Category("y");
                Item(x, "a", 3, 1.5, true, 7, new DateTime(2020, 5, 1), QmlKind.First);
                Item(y, "b", 7, 2.5, false, null, new DateTime(2021, 5, 1), QmlKind.Second);
                Item(null, "c", 10, 0.5, true, 3, new DateTime(2022, 5, 1), QmlKind.Second);

                var a = Owner("a", b => { b.Set("color", "red"); b.Set("size", 5); b.Set("active", true); b.Set("born", gBorn); });
                var bb = Owner("b", b => { b.Set("color", "blue"); b.Set("size", 7); b.Set("active", false); });
                Owner("c", null);
                Owner("d", b => { b.Set("color", "red"); b.Set("size", 10); });
                Tag(a, "x");
                Tag(bb, "y");
            }

            private QmlCategory Category(string name)
            {
                var category = new QmlCategory { Name = name };
                using (var query = Connection.GetInsertEntityQuery<QmlCategory>())
                    query.Execute(category);
                return category;
            }

            private void Item(QmlCategory category, string name, int amount, double price, bool active, int? score, DateTime created, QmlKind kind)
            {
                var item = new QmlItem { Category = category, Name = name, Amount = amount, Price = price, Active = active, Score = score, Created = created, Kind = kind };
                using (var query = Connection.GetInsertEntityQuery<QmlItem>())
                    query.Execute(item);
            }

            private QmlOwner Owner(string name, Action<DynamicPropertyBag> fill)
            {
                var owner = new QmlOwner { Name = name };
                var bag = owner.InitializeDynamicProperties();
                fill?.Invoke(bag);
                using (var query = Connection.GetInsertEntityQuery<QmlOwner>())
                    query.Execute(owner);
                return owner;
            }

            private void Tag(QmlOwner owner, string title)
            {
                using (var query = Connection.GetInsertEntityQuery<QmlTag>())
                    query.Execute(new QmlTag { Owner = owner, Title = title });
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<QmlTag>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmlOwner>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmlItem>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmlCategory>())
                    query.Execute();
            }

            public void Dispose() => Drop(Connection);
        }

        private static List<string> ItemNames(SqlDbConnection connection, Action<SelectEntitiesQueryBase> build)
        {
            using (var query = connection.GetSelectEntitiesQueryBase<QmlItem>())
            {
                query.AddToResultset(nameof(QmlItem.Name));
                query.AddOrderBy(nameof(QmlItem.Name));
                build(query);
                return Names(query);
            }
        }

        private static List<string> OwnerNames(SqlDbConnection connection, Action<SelectEntitiesQueryBase> build)
        {
            using (var query = connection.GetSelectEntitiesQueryBase<QmlOwner>())
            {
                query.AddToResultset(nameof(QmlOwner.Name));
                query.AddOrderBy(nameof(QmlOwner.Name));
                build(query);
                return Names(query);
            }
        }

        private static List<string> Names(SelectEntitiesQueryBase query)
        {
            var names = new List<string>();
            query.Execute();
            while (query.ReadNext())
                names.Add(query.GetValue<string>(0));
            return names;
        }

        private static List<string> AllOwners(SqlDbConnection connection) => OwnerNames(connection, _ => { });

        private static int PropertyRows(SqlDbConnection connection)
        {
            using (var query = connection.GetQuery("SELECT COUNT(*) FROM qml_owner_props", true))
            {
                query.ExecuteReader();
                query.ReadNext();
                return query.GetValue<int>(0);
            }
        }

        // ---- dynamic properties ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADynamicPropertyComparison_SelectsTheOwnersWithTheValue(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Connection.GetCollectionOf<QmlOwner>().Where(o => o.DynamicProperties.Get<string>("color") == "red")
                .Select(o => o.Name).ToList().OrderBy(n => n).Should().Equal("a", "d");
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<int>("size") > 5))
                .Should().Equal("b", "d");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ANegatedDynamicPropertyComparison_TakesAnAbsentPropertyAsNull(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Connection.GetCollectionOf<QmlOwner>().Where(o => !(o.DynamicProperties.Get<string>("color") == "red"))
                .Select(o => o.Name).ToList().Should().Equal("b");
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") != "red"))
                .Should().Equal("b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADynamicPropertyNullCheck_ReadsTheColumnOfItsType(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == null))
                .Should().Equal("c");
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<int?>("size") != null))
                .Should().Equal("a", "b", "d");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADynamicPropertyCondition_NextToAProjectionOfItsKey(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Connection.GetCollectionOf<QmlOwner>()
                .Where(o => o.DynamicProperties.Get<string>("color") == "red")
                .Select(o => new { o.Name, Color = o.DynamicProperties.Get<string>("color"), Size = o.DynamicProperties.Get<int>("size") })
                .ToList().OrderBy(r => r.Name).Select(r => $"{r.Name}:{r.Color}:{r.Size}")
                .Should().Equal("a:red:5", "d:red:10");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ProjectedDynamicProperties_AreDecoded(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var row = s.Connection.GetCollectionOf<QmlOwner>()
                .Where(o => o.Name == "a")
                .Select(o => new { Active = o.DynamicProperties.Get<bool>("active"), Born = o.DynamicProperties.Get<DateTime>("born") })
                .ToList().Single();
            row.Active.Should().BeTrue();
            row.Born.Should().Be(gBorn);
            s.Connection.GetCollectionOf<QmlOwner>()
                .Select(o => SqlFunction.Max(o.DynamicProperties.Get<DateTime>("born"))).First().Should().Be(gBorn);
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<bool>("active") == false))
                .Should().Equal("b");
            OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<DateTime>("born") == gBorn))
                .Should().Equal("a");
        }

        // ---- booleans ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void ABoolTernaryAsACondition_ExcludesTheRowsWhereItsTestIsUnknown(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            // b has no score: the test is unknown, so neither branch holds (a CASE would take the ELSE branch, !active)
            ItemNames(s.Connection, q => q.Where.Expression<QmlItem>(e => e.Score > 5 ? e.Active : !e.Active))
                .Should().Equal("a");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACapturedBoolCondition_IsDecidedWhenTheQueryIsBuilt(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            bool yes = true, no = false;
            ItemNames(s.Connection, q => q.Where.Expression<QmlItem>(e => yes)).Should().Equal("a", "b", "c");
            ItemNames(s.Connection, q => q.Where.Expression<QmlItem>(e => no)).Should().BeEmpty();
            ItemNames(s.Connection, q => q.Where.Expression<QmlItem>(e => no || e.Amount > 5)).Should().Equal("b", "c");
            ItemNames(s.Connection, q => q.Where.Expression<QmlItem>(e => e.Active)).Should().Equal("a", "c");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AConditionUsedAsAValue_IsReadAsABool(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Connection.GetCollectionOf<QmlItem>().Select(e => new { e.Name, Big = e.Amount > 5 })
                .ToList().OrderBy(r => r.Name).Select(r => $"{r.Name}:{r.Big}")
                .Should().Equal("a:False", "b:True", "c:True");
        }

        // ---- values and subqueries ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACapturedVariable_IsTakenWhenTheExpressionIsAdded(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetSelectEntitiesQueryBase<QmlItem>())
            {
                query.AddToResultset(nameof(QmlItem.Name));
                query.AddOrderBy(nameof(QmlItem.Name));
                int limit = 5;
                query.Where.Expression<QmlItem>(e => e.Amount > limit);
                limit = 100;
                Names(query).Should().Equal("b", "c");
                limit.Should().Be(100);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASubquery_CarriesItsValuesAndTheParametersTheCallerBound(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var tags = s.Connection.GetSelectEntitiesQueryBase<QmlTag>())
            {
                tags.AddToResultset(nameof(QmlTag.Owner));
                tags.Where.Expression<QmlTag>(t => t.Title == "x");
                OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => SqlFunction.In(o.Id, tags))).Should().Equal("a");
                OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => o.Name != "d" && SqlFunction.NotIn(o.Id, tags))).Should().Equal("b", "c");
            }
            using (var tags = s.Connection.GetSelectEntitiesQueryBase<QmlTag>())
            {
                tags.AddToResultset(nameof(QmlTag.Owner));
                tags.Where.Property(nameof(QmlTag.Title)).Eq().Parameter("ttl");
                tags.BindParam("ttl", "y");
                OwnerNames(s.Connection, q => q.Where.Expression<QmlOwner>(o => SqlFunction.In(o.Id, tags))).Should().Equal("b");
            }
            using (var query = s.Connection.GetSelectEntitiesQueryBase<QmlOwner>())
            using (var tags = s.Connection.GetSelectEntitiesQueryBase<QmlTag>())
            {
                query.AddToResultset(nameof(QmlOwner.Name));
                query.AddOrderBy(nameof(QmlOwner.Name));
                tags.AddToResultset(nameof(QmlTag.Id));
                tags.Where.Property(nameof(QmlTag.Owner)).Eq().Reference(query.GetReference(nameof(QmlOwner.Id)));
                tags.Where.Expression<QmlTag>(t => t.Title != "x");
                query.Where.Expression<QmlOwner>(o => SqlFunction.Exists(tags));
                Names(query).Should().Equal("b");
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void TakeZero_ReadsNoRows(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            s.Connection.GetCollectionOf<QmlItem>().Where(e => e.Amount > 1).Take(0).ToList().Should().BeEmpty();
            s.Connection.GetCollectionOf<QmlItem>().OrderBy(e => e.Name).Skip(1).Take(1).Select(e => e.Name).ToList().Should().Equal("b");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AReferenceComparedWithAnEntity_IsComparedByItsKey(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            QmlCategory y = s.Connection.GetCollectionOf<QmlCategory>().Where(c => c.Name == "y").ToList().Single();
            s.Connection.GetCollectionOf<QmlItem>().Where(e => e.Category == y).Select(e => e.Name).ToList().Should().Equal("b");
            s.Connection.GetCollectionOf<QmlItem>().Where(e => e.Category != y && e.Category != null).Select(e => e.Name).ToList().Should().Equal("a");
        }

        // ---- multi-delete and multi-update of an owner of dynamic properties by a LINQ condition ----

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiDeleteOfOwners_ByALinqCondition_DeletesTheOwnersAndTheirProperties(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            int rowsBefore = PropertyRows(s.Connection);
            for (int run = 0; run < 2; run++)
            {
                using (var query = s.Connection.GetMultiDeleteEntityQuery<QmlTag>())
                {
                    query.Where.Expression<QmlTag>(t => t.Title == "x");
                    query.Execute();
                }
                using (var query = s.Connection.GetMultiDeleteEntityQuery<QmlOwner>())
                {
                    query.Where.Expression<QmlOwner>(o => o.Name == "a" || o.Name == "c");
                    query.Execute();
                }
                AllOwners(s.Connection).Should().Equal("b", "d");
                PropertyRows(s.Connection).Should().Be(rowsBefore - 4);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AMultiUpdateOfOwners_ByALinqCondition_CountsTheOwners(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmlOwner>())
            {
                query.AddUpdateColumn(nameof(QmlOwner.Name), "z");
                query.Where.Expression<QmlOwner>(o => o.Name == "a");
                query.Execute().Should().Be(1);
            }
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmlOwner>())
            {
                query.AddUpdateColumn<QmlOwner, string>(nameof(QmlOwner.Name), o => o.Name + "x");
                query.Where.Expression<QmlOwner>(o => o.Name == "b" || o.Name == "c");
                query.Execute().Should().Be(2);
                query.Execute().Should().Be(0);
            }
            AllOwners(s.Connection).Should().Equal("bx", "cx", "d", "z");
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ADynamicPropertyInALinqConditionOfAMultiDeleteAndAMultiUpdate_Works(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            using (var query = s.Connection.GetMultiUpdateEntityQuery<QmlOwner>())
            {
                query.AddUpdateColumn(nameof(QmlOwner.Name), "z");
                query.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == "blue");
                query.Execute().Should().Be(1);
            }
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmlTag>())
                query.Execute();
            using (var query = s.Connection.GetMultiDeleteEntityQuery<QmlOwner>())
            {
                query.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
                query.Execute();
            }
            AllOwners(s.Connection).Should().Equal("c", "z");
        }
    }
}
