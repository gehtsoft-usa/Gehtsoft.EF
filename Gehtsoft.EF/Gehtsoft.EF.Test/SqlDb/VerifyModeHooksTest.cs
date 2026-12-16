using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Xunit;

#pragma warning disable CS0618 // CreateEntityController is obsolete, but still supported

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// UpdateTables in verify mode (failIfUpdateNeeded) applies nothing, so it must not run the user's
    /// entity hooks or raise OnAction. It used to run them for views on every verify run, and for an
    /// obsolete table before the verify refusal.
    /// </summary>
    public class VerifyModeHooksTest
    {
        private const string ViewScope = "verifyhooks_view";
        private const string ObsoleteScopeOld = "verifyhooks_obs_old";
        private const string ObsoleteScopeNew = "verifyhooks_obs_new";

        private static readonly List<string> gHooks = new List<string>();

        private static void OnViewCreate(SqlDbConnection _) => gHooks.Add("view-create");
        private static void OnViewDrop(SqlDbConnection _) => gHooks.Add("view-drop");
        private static void OnObsoleteDrop(SqlDbConnection _) => gHooks.Add("obsolete-drop");

        [Entity(Scope = ViewScope, Table = "vh_entity")]
        public class VhEntity
        {
            [AutoId]
            public int ID { get; set; }

            [EntityProperty(Size = 32)]
            public string Name { get; set; }
        }

        public class VhViewMetadata : IViewCreationMetadata
        {
            public SelectQueryBuilder GetSelectQuery(SqlDbConnection connection)
            {
                var td = AllEntities.Get<VhEntity>().TableDescriptor;
                var builder = connection.GetSelectQueryBuilder(td);
                builder.AddToResultset(td[nameof(VhEntity.Name)], "name");
                return builder;
            }
        }

        [OnEntityCreate(typeof(VerifyModeHooksTest), nameof(OnViewCreate))]
        [OnEntityDrop(typeof(VerifyModeHooksTest), nameof(OnViewDrop))]
        [Entity(Scope = ViewScope, Table = "vh_view", View = true, Metadata = typeof(VhViewMetadata))]
        public class VhView
        {
            [EntityProperty]
            public string Name { get; set; }
        }

        [Entity(Scope = ObsoleteScopeOld, Table = "vh_obsolete")]
        public class VhObsoleteOld
        {
            [AutoId]
            public int ID { get; set; }
        }

        [OnEntityDrop(typeof(VerifyModeHooksTest), nameof(OnObsoleteDrop))]
        [ObsoleteEntity(Scope = ObsoleteScopeNew, Table = "vh_obsolete")]
        public class VhObsoleteNew
        {
            [AutoId]
            public int ID { get; set; }
        }

        [Fact]
        public void Verify_MatchingSchemaWithView_RunsNoHooks()
        {
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            var controller = new CreateEntityController(typeof(VerifyModeHooksTest), ViewScope);
            controller.CreateTables(connection);

            gHooks.Clear();
            int events = 0;
            controller.OnAction += (_, _) => events++;

            controller.UpdateTables(connection, CreateEntityController.UpdateMode.Update, null, failIfUpdateNeeded: true);

            gHooks.Should().BeEmpty();
            events.Should().Be(0);
        }

        [Fact]
        public void Verify_ObsoleteTable_ThrowsWithoutRunningDropHook()
        {
            using var connection = SqliteDbConnectionFactory.CreateMemory();
            new CreateEntityController(typeof(VerifyModeHooksTest), ObsoleteScopeOld).CreateTables(connection);

            gHooks.Clear();
            var controller = new CreateEntityController(typeof(VerifyModeHooksTest), ObsoleteScopeNew);
            Action act = () => controller.UpdateTables(connection, CreateEntityController.UpdateMode.Update, null, failIfUpdateNeeded: true);

            act.Should().Throw<EfSqlException>().Which.ErrorCode.Should().Be(EfExceptionCode.SchemaUpdateRequired);
            gHooks.Should().BeEmpty();
        }
    }
}
