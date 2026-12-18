using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    [Entity(Scope = "qm_insert_select", Table = "qmis_source")]
    public class QmisSource
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 16)]
        public string Code { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }

    [Entity(Scope = "qm_insert_select", Table = "qmis_target")]
    public class QmisTarget
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 16)]
        public string Code { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }

    /// <summary>
    /// Phase 4 plan §2.1, item 3: INSERT … SELECT of entities whose select has a condition. The insert query takes the
    /// select's builder without preparing the select, so the select's last (pending) condition never reaches the
    /// builder and every row is copied; the values of earlier conditions are bound on the select's own query, not on
    /// the insert query, so the command fails or copies nothing (seen on all six connections, 2026-12-18).
    /// </summary>
    public sealed class InsertSelectValuesTest : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public InsertSelectValuesTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static void Recreate(SqlDbConnection connection)
        {
            foreach (var type in new[] { typeof(QmisTarget), typeof(QmisSource) })
            {
                using (var drop = connection.GetDropEntityQuery(type))
                    drop.Execute();
                using (var create = connection.GetCreateEntityQuery(type))
                    create.Execute();
            }
        }

        [Theory(Skip = "Phase 4 steps 3-4: the select is embedded as a statement with its values; today its pending condition is lost and its values are not bound")]
        [MemberData(nameof(Connections))]
        public void TheValuesOfTheSelectCondition_AreSent(string connectionName) => Run(connectionName, false);

        [Theory(Skip = "Phase 4 steps 3-4: the select is embedded as a statement with its values; today its pending condition is lost and its values are not bound")]
        [MemberData(nameof(Connections))]
        public void TheValuesOfTheSelectCondition_AreSent_TwoConditions(string connectionName) => Run(connectionName, true);

        private void Run(string connectionName, bool twoConditions)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            Recreate(connection);

            using (var insert = connection.GetInsertEntityQuery(typeof(QmisSource)))
            {
                insert.Execute(new QmisSource { Code = "x", Name = "first" });
                insert.Execute(new QmisSource { Code = "y", Name = "second" });
                insert.Execute(new QmisSource { Code = "x", Name = "third" });
            }

            using (var select = connection.GetSelectEntitiesQueryBase(typeof(QmisSource)))
            {
                select.AddToResultset(nameof(QmisSource.Code));
                select.AddToResultset(nameof(QmisSource.Name));
                select.Where.Property(nameof(QmisSource.Code)).Eq("x");
                if (twoConditions)
                    select.Where.Property(nameof(QmisSource.Name)).Neq("none");
                using (var insertSelect = connection.GetInsertSelectEntityQuery(typeof(QmisTarget), select, false,
                           new[] { nameof(QmisTarget.Code), nameof(QmisTarget.Name) }))
                    insertSelect.Execute();
            }

            using (var count = connection.GetSelectEntitiesCountQuery(typeof(QmisTarget)))
            {
                count.Where.Property(nameof(QmisTarget.Code)).Eq("x");
                count.RowCount.Should().Be(2);
            }
            using (var count = connection.GetSelectEntitiesCountQuery(typeof(QmisTarget)))
                count.RowCount.Should().Be(2);

            foreach (var type in new[] { typeof(QmisTarget), typeof(QmisSource) })
                using (var drop = connection.GetDropEntityQuery(type))
                    drop.Execute();
        }
    }
}
