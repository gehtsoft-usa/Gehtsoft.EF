using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Catalog.Store;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Catalog;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Gehtsoft.EF.Test.Catalog;
using Gehtsoft.EF.Test.Geo;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Schema
{
    /// <summary>
    /// Schema snapshot of the query-model rewrite (CLAUDE/QUERY_MODEL/PHASE_0, step 4).
    /// </summary>
    /// <remarks>
    /// Creates Northwind and the snapshot entities through <see cref="CatalogEntityController"/>, reads the
    /// result from the database catalogue and either writes it (EF_SCHEMA_SNAPSHOT=capture) or compares it with
    /// the file written before (EF_SCHEMA_SNAPSHOT=compare). The folder is EF_SCHEMA_SNAPSHOT_DIR. Without the
    /// variables the tests are skipped. Run it on its own: it drops and recreates the Northwind tables.
    /// </remarks>
    public sealed class SchemaSnapshotTest : IClassFixture<SqlConnectionFixtureBase>
    {
        public const string ModeVariable = "EF_SCHEMA_SNAPSHOT";
        public const string FolderVariable = "EF_SCHEMA_SNAPSHOT_DIR";
        private const string Version = "1.0.0";
        private const string Northwind = "northwind";

        private static readonly Assembly gTests = typeof(SchemaSnapshotTest).Assembly;
        private static readonly Assembly gNorthwind = typeof(Order).Assembly;
        private static readonly JsonSerializerOptions gJson = new JsonSerializerOptions { WriteIndented = true };

        private readonly SqlConnectionFixtureBase mFixture;

        public SchemaSnapshotTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> ConnectionNames() => SqlConnectionSources.SqlConnectionNames();

        [Theory]
        [MemberData(nameof(ConnectionNames))]
        public void Snapshot(string connectionName)
        {
            (string mode, string folder) = Settings();
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            string driver = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver;

            var scopes = new List<(Assembly Assembly, string Scope)>
            {
                (gNorthwind, Northwind),
                (gTests, SnapshotScopes.Core),
            };
            if (connection.GetLanguageSpecifics().SupportsJson)
                scopes.Add((gTests, SnapshotScopes.Json));
            if (driver != "sqlite" && GeometryAvailable(connection, driver))
                scopes.Add((gTests, SnapshotScopes.Geo));

            Run(connection, driver, connectionName, scopes, mode, folder);
        }

        // SpatiaLite works only on a connection opened after the extension is enabled, so the SQLite geometry
        // snapshot uses its own in-memory connection.
        [Fact]
        public void Snapshot_SqliteSpatialite()
        {
            (string mode, string folder) = Settings();
            SpatialiteTestSupport.RunWithSpatialite(connection =>
                Run(connection, "sqlite", "sqlite-spatialite", new List<(Assembly, string)> { (gTests, SnapshotScopes.Geo) }, mode, folder));
        }

        private static (string Mode, string Folder) Settings()
        {
            string mode = Environment.GetEnvironmentVariable(ModeVariable);
            string folder = Environment.GetEnvironmentVariable(FolderVariable);
            if (string.IsNullOrEmpty(mode) || string.IsNullOrEmpty(folder))
                Assert.Skip($"Set {ModeVariable} (capture or compare) and {FolderVariable} to take a schema snapshot.");
            if (mode != "capture" && mode != "compare")
                throw new ArgumentException($"{ModeVariable} must be capture or compare, not {mode}");
            return (mode, folder);
        }

        private static bool GeometryAvailable(SqlDbConnection connection, string driver)
        {
            if (!connection.GetLanguageSpecifics().SupportsGeometry)
                return false;
            if (driver != "npgsql")
                return true;
            using var query = connection.GetQuery("SELECT 1 FROM pg_type WHERE typname = 'geometry'", true);
            query.ExecuteReader();
            return query.ReadNext();
        }

        private static void Run(SqlDbConnection connection, string driver, string connectionName,
                                List<(Assembly Assembly, string Scope)> scopes, string mode, string folder)
        {
            CatalogTestSupport.ResetCatalog(connection, gTests);
            try
            {
                foreach (var (assembly, scope) in scopes)
                    DropScope(connection, assembly, scope);
                foreach (var (assembly, scope) in scopes)
                    new CatalogEntityController(assembly, scope).CreateTables(connection, Version);

                var snapshot = new SortedDictionary<string, TableSnapshot>(StringComparer.OrdinalIgnoreCase);
                foreach (string table in Tables(scopes))
                    snapshot[table] = SchemaReader.Read(connection, driver, table);

                string file = Path.Combine(folder, connectionName + ".json");
                if (mode == "capture")
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(file, JsonSerializer.Serialize(snapshot, gJson));
                    return;
                }

                var expected = JsonSerializer.Deserialize<SortedDictionary<string, TableSnapshot>>(File.ReadAllText(file));
                string difference = Compare(expected, snapshot);
                Assert.True(difference.Length == 0, $"The schema differs from {file}:\n{difference}");
            }
            finally
            {
                foreach (var (assembly, scope) in scopes.AsEnumerable().Reverse())
                    DropScope(connection, assembly, scope);
            }
        }

        // The tables and views of the scopes, the dynamic-property side tables, and the catalogue table.
        private static IEnumerable<string> Tables(List<(Assembly Assembly, string Scope)> scopes)
        {
            yield return AllEntities.Get<EfCatalogRecord>().TableDescriptor.Name;
            foreach (var (assembly, scope) in scopes)
            {
                foreach (EntityFinder.EntityTypeInfo info in EntityFinder.FindEntities(new[] { assembly }, scope, false))
                {
                    yield return info.Table;
                    EntityDescriptor descriptor = AllEntities.Inst[info.EntityType];
                    if (!info.View && descriptor.HasDynamicProperties)
                        yield return descriptor.DynamicPropertiesTable.Name;
                }
            }
        }

        // Views first, then the tables in the reverse order of their dependencies. Dropping through the entity
        // descriptor also drops the dynamic-property side table and, on Oracle, the geometry metadata.
        private static void DropScope(SqlDbConnection connection, Assembly assembly, string scope)
        {
            EntityFinder.EntityTypeInfo[] infos = EntityFinder.FindEntities(new[] { assembly }, scope, true);
            EntityFinder.ArrageEntities(infos);
            foreach (EntityFinder.EntityTypeInfo info in infos)
                if (info.View && connection.DoesObjectExist(info.Table, null, "view"))
                    using (var query = connection.GetDropViewQuery(info.EntityType))
                        query.Execute();
            for (int i = infos.Length - 1; i >= 0; i--)
            {
                EntityFinder.EntityTypeInfo info = infos[i];
                if (info.View)
                    continue;
                EntityDescriptor descriptor = AllEntities.Inst[info.EntityType];
                bool side = descriptor.HasDynamicProperties && connection.DoesObjectExist(descriptor.DynamicPropertiesTable.Name, null, "table");
                if (side || connection.DoesObjectExist(info.Table, null, "table"))
                    using (var query = connection.GetDropEntityQuery(info.EntityType))
                        query.Execute();
            }
        }

        private static string Compare(SortedDictionary<string, TableSnapshot> expected, SortedDictionary<string, TableSnapshot> actual)
        {
            var text = new StringBuilder();
            foreach (string table in expected.Keys.Union(actual.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                expected.TryGetValue(table, out TableSnapshot e);
                actual.TryGetValue(table, out TableSnapshot a);
                if (e == null || a == null)
                {
                    if (e != a)
                        text.AppendLine($"{table}: {(e == null ? "not expected" : "missing")}");
                    continue;
                }
                if (e.Kind != a.Kind)
                    text.AppendLine($"{table}: kind {e.Kind} -> {a.Kind}");
                CompareSet(text, table, "column", e.Columns, a.Columns);
                CompareSet(text, table, "constraint", e.Constraints, a.Constraints);
                CompareSet(text, table, "index", e.Indexes, a.Indexes);
                CompareSet(text, table, "other", e.Other, a.Other);
            }
            return text.ToString();
        }

        private static void CompareSet(StringBuilder text, string table, string what, SortedSet<string> expected, SortedSet<string> actual)
        {
            foreach (string line in expected.Except(actual))
                text.AppendLine($"{table}: {what} missing: {line}");
            foreach (string line in actual.Except(expected))
                text.AppendLine($"{table}: {what} not expected: {line}");
        }
    }
}
