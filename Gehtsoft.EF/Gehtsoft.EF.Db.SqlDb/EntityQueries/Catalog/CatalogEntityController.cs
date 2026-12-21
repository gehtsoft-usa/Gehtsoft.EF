using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.Catalog;
using Gehtsoft.EF.Db.SqlDb.Catalog.Diff;
using Gehtsoft.EF.Db.SqlDb.Catalog.Store;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.CreateEntity.Patch;
using Gehtsoft.EF.Db.SqlDb.InstanceLock;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.Catalog
{
    /// <summary>
    /// <para>Creates, drops and updates database tables by diffing the entity model against an EF-owned schema catalogue instead of introspecting the live database.</para>
    ///
    /// <para>The obsolete [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.CreateEntityController]CreateEntityController[/clink]
    /// is the introspection-based alternative; the catalogue-writing entry points take a database version
    /// string.</para>
    ///
    /// <para>Version semantics: the version passed to UpdateTables is the last version at which each table
    /// has its current shape. After a successful run every live table carries that version, so it is the
    /// database's single current version. A scope-level guard runs before any DDL: a version older than the
    /// applied one is refused as a regression; the same version with a changed model is refused (the model
    /// changed without a version bump); the same version with no change is a clean no-op; a newer version
    /// applies the difference.</para>
    ///
    /// <para>Version 1 is greenfield: the catalogue is born with the database, so first contact creates the
    /// whole schema. Onboarding an existing, pre-catalogue database is done explicitly with AdoptExistingScope.
    /// Coded patches ([clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.CreateEntity.Patch.IEfPatch]IEfPatch[/clink])
    /// replay after the structure converges, but only on a real version transition of an already-catalogued
    /// database.</para>
    ///
    /// <para>A column definition change is refused and must be routed to a patch (there is deliberately no
    /// portable in-place column modify); a column drop is skipped, leaving the column in place, on drivers
    /// that cannot drop columns. The whole read-guard-diff-apply runs under an instance-wide lock so
    /// concurrent processes cannot race the catalogue.</para>
    /// </summary>
    public class CatalogEntityController
    {
        private readonly IEnumerable<Assembly> mAssemblies;
        private readonly string mScope;
        private readonly CatalogStore mStore = new CatalogStore();
        private readonly CatalogSerializer mSerializer = new CatalogSerializer();

        // Only the name (and FK/sorted flags) matter when reconstructing a dropped column for the ALTER
        // builder, so a shared throw-away descriptor is enough for the foreign-key marker.
        private static readonly TableDescriptor mDummyTable = new TableDescriptor("dummytable");

        // object-type argument to DoesObjectExist when probing for a base table
        private const string TableObjectType = "table";

        /// <summary>
        /// How long to wait for the instance lock before failing. Defaults to 30 seconds.
        /// </summary>
        public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// <para>The lease duration of the instance lock that serializes concurrent updates of the scope. Defaults to 5 minutes.</para>
        /// <para>The lock is a lease row in the [c]ef_catalog_lock[/c] table: no driver uses a native advisory lock yet.
        /// The lease is not renewed while the update runs, so it must cover the whole update, including the patches it replays.
        /// When the lease expires before the update ends, another process waiting for the lock takes it and starts
        /// its own update in parallel. If a single step of your update can run longer than 5 minutes (for example,
        /// creating an index on a large table), raise the lease to cover it.</para>
        /// <para>The lease is also how long other processes wait after the process holding the lock crashes.
        /// A process that waits longer than [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.Catalog.CatalogEntityController.LockTimeout.VlA]LockTimeout[/clink] fails with the [c]LockTimeout[/c] error.</para>
        /// <para>The value null means the connection's default lease,
        /// [clink=Gehtsoft.EF.Db.SqlDb.SqlDbConnection.DefaultInstanceLockLease.HnA]DefaultInstanceLockLease[/clink] (30 seconds).</para>
        /// </summary>
        public TimeSpan? LockLease { get; set; } = DefaultLockLease;

        /// <summary>
        /// The default value of [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.Catalog.CatalogEntityController.LockLease.36B]LockLease[/clink]: 5 minutes.
        /// </summary>
        public static readonly TimeSpan DefaultLockLease = TimeSpan.FromMinutes(5);

        /// <summary>
        /// How an update that would destroy data by an <b>implicit</b> removal is handled - a column that
        /// left the model without an [ObsoleteEntityProperty] marker, or the dynamic-properties side table
        /// when an entity stops being a dynamic-properties owner. Defaults to
        /// <see cref="CatalogDataLossPolicy.Fail"/> (refuse). Explicit drops via [ObsoleteEntityProperty] /
        /// [ObsoleteEntity] and <c>Recreate</c> are always honoured and are not affected by this policy.
        /// </summary>
        public CatalogDataLossPolicy DataLossPolicy { get; set; } = CatalogDataLossPolicy.Fail;

        /// <summary>
        /// The event raised when an action (create/drop/update) is performed on a table.
        /// </summary>
        public event EventHandler<CreateEntityControllerEventArgs> OnAction;

        [DocgenIgnore]
        public CatalogEntityController(Type findNearThisType, string scope = null) :
               this(findNearThisType.GetTypeInfo().Assembly, scope)
        {
        }

        /// <summary>
        /// Constructor to search entities in one assembly.
        /// </summary>
        public CatalogEntityController(Assembly entityAssembly, string scope = null) :
               this(new Assembly[] { entityAssembly }, scope)
        {
        }

        /// <summary>
        /// Constructor to search entities in multiple assemblies.
        /// </summary>
        public CatalogEntityController(IEnumerable<Assembly> assemblies, string scope = null)
        {
            mAssemblies = assemblies;
            mScope = scope;
        }

        private string NormalizedScope => mScope ?? string.Empty;

        // ---- the DDL action surface (injectable, so decision logic can be unit-tested without a DB) ----

        internal interface ICatalogControllerAction
        {
            void Create(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType);
            void Drop(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType);
            void AddColumns(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType, TableDescriptor td, TableDescriptor.ColumnInfo[] columns);
            void DropColumns(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType, TableDescriptor td, TableDescriptor.ColumnInfo[] columns);
            void CreateIndex(SqlDbConnection connection, TableDescriptor descriptor, CompositeIndex index);
            void DropIndex(SqlDbConnection connection, TableDescriptor descriptor, string logicalName);
            void CreateSpatialIndex(SqlDbConnection connection, TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index);
            void DropSpatialIndex(SqlDbConnection connection, TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index);
            void CreateDynamicPropertiesTable(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType);
            void DropDynamicPropertiesTable(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType);
            void ReplayPatches(SqlDbConnection connection, IEnumerable<Assembly> assemblies, string scope, long fromVersionKey, long throughVersionKey);
        }

        private sealed class CatalogControllerAction : ICatalogControllerAction
        {
            private static readonly Type gViewCreationMetata = typeof(IViewCreationMetadata);

            public void Create(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType)
            {
                EntityQuery query = null;
                try
                {
                    if (!entityType.View)
                        query = connection.GetCreateEntityQuery(entityType.EntityType);
                    else if (entityType.Metadata != null && gViewCreationMetata.IsAssignableFrom(entityType.Metadata))
                        query = connection.GetCreateViewQuery(entityType.EntityType);
                    query?.Execute();
                }
                finally
                {
                    query?.Dispose();
                }
            }

            public void Drop(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType)
            {
                EntityQuery query = null;
                try
                {
                    if (!entityType.View)
                        query = connection.GetDropEntityQuery(entityType.EntityType);
                    else if (entityType.Metadata != null &&
                             gViewCreationMetata.IsAssignableFrom(entityType.Metadata) &&
                             connection.DoesObjectExist(entityType.Table, null, "view"))
                        query = connection.GetDropViewQuery(entityType.EntityType);
                    query?.Execute();
                }
                finally
                {
                    query?.Dispose();
                }
            }

            public void AddColumns(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType, TableDescriptor td, TableDescriptor.ColumnInfo[] columns)
            {
                var builder = connection.GetAlterTableQueryBuilder();
                builder.SetTable(td, columns, null);
                foreach (var queryText in builder.GetQueries())
                    // suppressScalarProtection: geometry add DDL is a SELECT AddGeometryColumn(...) on SpatiaLite.
                    using (var query = connection.GetQuery(queryText, true))
                        query.ExecuteNoData();
            }

            public void DropColumns(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType, TableDescriptor td, TableDescriptor.ColumnInfo[] columns)
            {
                var builder = connection.GetAlterTableQueryBuilder();
                builder.SetTable(td, null, columns);
                foreach (var queryText in builder.GetQueries())
                    // suppressScalarProtection: geometry drop DDL is a SELECT DiscardGeometryColumn(...) on SpatiaLite.
                    using (var query = connection.GetQuery(queryText, true))
                        query.ExecuteNoData();
            }

            public void CreateSpatialIndex(SqlDbConnection connection, TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index)
            {
                var builder = connection.GetAlterTableQueryBuilder();
                foreach (var queryText in builder.GetCreateSpatialIndexQueries(descriptor, column, index))
                    // suppressScalarProtection: SpatiaLite emits SELECT CreateSpatialIndex(...).
                    using (var query = connection.GetQuery(queryText, true))
                        query.ExecuteNoData();
            }

            public void DropSpatialIndex(SqlDbConnection connection, TableDescriptor descriptor, TableDescriptor.ColumnInfo column, SpatialIndexDefinition index)
            {
                var builder = connection.GetAlterTableQueryBuilder();
                foreach (var queryText in builder.GetDropSpatialIndexQueries(descriptor, column, index))
                    // suppressScalarProtection: SpatiaLite emits SELECT DisableSpatialIndex(...).
                    using (var query = connection.GetQuery(queryText, true))
                        query.ExecuteNoData();
            }

            public void CreateIndex(SqlDbConnection connection, TableDescriptor descriptor, CompositeIndex index)
            {
                CreateIndexBuilder builder = connection.GetCreateIndexBuilder(descriptor, index);
                builder.PrepareQuery();
                if (string.IsNullOrEmpty(builder.Query))
                    return;
                using (var query = connection.GetQuery(builder))
                    query.ExecuteNoData();
            }

            public void DropIndex(SqlDbConnection connection, TableDescriptor descriptor, string logicalName)
            {
                using (var query = connection.GetQuery(connection.GetDropIndexBuilder(descriptor, logicalName)))
                    query.ExecuteNoData();
            }

            public void CreateDynamicPropertiesTable(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType)
            {
                TableDescriptor propsTable = AllEntities.Inst[entityType.EntityType].DynamicPropertiesTable;
                using (var query = connection.GetQuery(connection.GetCreateTableBuilder(propsTable)))
                    query.ExecuteNoData();
            }

            public void DropDynamicPropertiesTable(SqlDbConnection connection, EntityFinder.EntityTypeInfo entityType)
            {
                // The entity no longer carries dynamic properties, so rebuild the fixed side-table
                // descriptor (name + layout) from the owner table to locate and drop it.
                TableDescriptor ownerTable = AllEntities.Inst[entityType.EntityType].TableDescriptor;
                TableDescriptor propsTable = DynamicPropertiesTableBuilder.Build(ownerTable, null);
                using (var query = connection.GetQuery(connection.GetDropTableBuilder(propsTable)))
                    query.ExecuteNoData();
            }

            // Replays coded IEfPatch patches after structure has converged, recording each into the same
            // ef_patch_history ledger EfPatchProcessor uses. The window is (Vc, Vi] keyed on the SCOPE'S
            // VERSION, not the ledger:
            //   * lower bound = fromVersionKey = the scope's current version Vc (0 on first contact). A patch
            //     at or below Vc is already reflected in the structure (the tables were created or converged
            //     at Vc), so it must not run - this is what keeps CreateTables(Vi) correct: it stamps Vc=Vi
            //     and runs no patches, and a later UpdateTables then replays only (Vi, ...], never the
            //     already-baked-in <= Vi patches even though the ledger is empty.
            //   * upper bound = throughVersionKey = the target version Vi.
            //   * safe because a patch may only touch structure still present at Vi (the author rule).
            // On first contact (Vc = 0) the window is (0, Vi] = every patch up to Vi, so a genuine greenfield
            // UpdateTables runs data-seeding patches. The "database managed before the catalogue" case is
            // refused by the orphan pre-check in UpdateTables *before* any DDL, so replay never runs against
            // an unknown baseline.
            public void ReplayPatches(SqlDbConnection connection, IEnumerable<Assembly> assemblies, string scope, long fromVersionKey, long throughVersionKey)
            {
                IList<EfPatchProcessor.EfPatchInstance> patches = EfPatchProcessor.FindAllPatches(assemblies, scope);
                for (int i = 0; i < patches.Count; i++)
                {
                    EfPatchProcessor.EfPatchInstance instance = patches[i];
                    long key = PatchKey(instance.Version);
                    if (key <= fromVersionKey || key > throughVersionKey)
                        continue;

                    object patch = instance.Create();
                    ((IEfPatch)patch).Apply(connection);

                    EfPatchHistoryRecord record = new EfPatchHistoryRecord(instance.Version.Scope,
                        instance.Version.MajorVersion, instance.Version.MinorVersion, instance.Version.PatchVersion, DateTime.Now);
                    using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
                        query.Execute(record);
                }
            }

            private static long PatchKey(EfPatchAttribute version)
                => EfPatchProcessor.VersionKey(version.MajorVersion, version.MinorVersion, version.PatchVersion);
        }

        internal ICatalogControllerAction ActionController { get; set; } = new CatalogControllerAction();

        // ---- discovery (same rules as CreateEntityController) ----

        private EntityFinder.EntityTypeInfo[] LoadTypes(bool includeObsolete)
        {
            EntityFinder.EntityTypeInfo[] types = EntityFinder.FindEntities(mAssemblies, mScope, includeObsolete);
            foreach (EntityFinder.EntityTypeInfo type in types)
            {
                if (type.Table == null)
                {
                    var namingPolicy = (type.NamingPolicy == EntityNamingPolicy.Default ? AllEntities.Inst.NamingPolicy[type.Scope] : type.NamingPolicy);
                    type.Table = EntityNameConvertor.ConvertTableName(type.EntityType.Name, namingPolicy == EntityNamingPolicy.BackwardCompatibility ? EntityNamingPolicy.AsIs : namingPolicy);
                }
            }
            EntityFinder.ArrageEntities(types);
            return types;
        }

        private CatalogTableDto DesiredDto(EntityFinder.EntityTypeInfo info)
        {
            EntityDescriptor entityDescriptor = AllEntities.Inst[info.EntityType];
            TableDescriptor descriptor = entityDescriptor.TableDescriptor;

            List<CompositeIndex> composite = null;
            if (descriptor.Metadata is ICompositeIndexMetadata metadata)
            {
                composite = new List<CompositeIndex>();
                foreach (CompositeIndex index in metadata.Indexes)
                    composite.Add(index);
            }
            CatalogTableDto dto = mSerializer.FromDescriptor(descriptor, composite);
            dto.HasDynamicProperties = entityDescriptor.HasDynamicProperties;
            return dto;
        }

        // Invokes an OnEntity* action attribute on the target (entity type or added column), if present -
        // same mechanism as CreateEntityController.
        private static void InvokeAttribute<T>(object target, SqlDbConnection connection)
            where T : OnEntityActionAttribute
        {
            OnEntityActionAttribute attribute = null;
            if (target is EntityFinder.EntityTypeInfo typeInfo)
                attribute = typeInfo.EntityType.GetCustomAttribute<T>();
            else if (target is PropertyInfo propertyInfo)
                attribute = propertyInfo.GetCustomAttribute<T>();
            else if (target is TableDescriptor.ColumnInfo columnInfo)
                attribute = columnInfo.PropertyAccessor?.GetCustomAttribute<T>();

            attribute?.Invoke(connection);
        }

        // ---- version parsing / comparison (shares the EfPatch major.minor.patch scheme) ----

        private static long VersionKey(string version)
        {
            if (string.IsNullOrEmpty(version))
                return 0;
            string[] parts = version.Split('.');
            return EfPatchProcessor.VersionKey(ParsePart(parts, 0), ParsePart(parts, 1), ParsePart(parts, 2));
        }

        private static int ParsePart(string[] parts, int index)
        {
            if (index >= parts.Length)
                return 0;
            if (!int.TryParse(parts[index], out int value))
                throw new ArgumentException($"Invalid version segment '{parts[index]}'");
            return value;
        }

        private static int CompareVersion(string a, string b) => VersionKey(a).CompareTo(VersionKey(b));

        // The highest-versioned patch row recorded in ef_patch_history for this scope, or null when the
        // scope has none. Used by the orphan pre-check to detect a pre-catalogue ledger before any DDL.
        private EfPatchHistoryRecord ReadLedgerTip(SqlDbConnection connection)
        {
            EfPatchHistoryRecord highest = null;
            long best = 0;
            using (var query = connection.GetSelectEntitiesQuery<EfPatchHistoryRecord>())
            {
                if (!string.IsNullOrEmpty(mScope))
                    query.Where.Property(nameof(EfPatchHistoryRecord.Scope)).Eq(mScope);
                foreach (EfPatchHistoryRecord row in query.ReadAll<EfPatchHistoryRecord>())
                {
                    long key = EfPatchProcessor.VersionKey(row.MajorVersion, row.MinorVersion, row.PatchVersion);
                    if (highest == null || key > best)
                    {
                        best = key;
                        highest = row;
                    }
                }
            }
            return highest;
        }

        private IDbInstanceLock AcquireLock(SqlDbConnection connection)
            => connection.AcquireInstanceLock("ef_catalog_update:" + NormalizedScope, LockTimeout, LockLease);

        // ---- public surface ----

        /// <summary>
        /// <para>Creates the catalogue infrastructure (the [c]ef_catalog[/c] and [c]ef_patch_history[/c] tables) if it is not present yet.</para>
        /// <para>This is the single explicit bootstrap step: call it once before CreateTables, UpdateTables
        /// or DropTables, which assume the infrastructure exists and do not create it themselves. It is
        /// idempotent and tolerant of a concurrent creator.</para>
        /// </summary>
        /// <param name="connection">The connection to bootstrap on.</param>
        public void EnsureCatalogInfrastructure(SqlDbConnection connection)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            mStore.EnsureBootstrapped(connection);

            string patchTable = AllEntities.Get<EfPatchHistoryRecord>().TableDescriptor.Name;
            if (connection.DoesObjectExist(patchTable, null, TableObjectType))
                return;
            try
            {
                using (var query = connection.GetCreateEntityQuery<EfPatchHistoryRecord>())
                    query.Execute();
            }
            catch
            {
                // Another process may have created the ledger between the check and the create; tolerate
                // that race but surface a genuine failure.
                if (!connection.DoesObjectExist(patchTable, null, TableObjectType))
                    throw;
            }
        }

        /// <summary>Creates the catalogue infrastructure (async version).</summary>
        public Task EnsureCatalogInfrastructureAsync(SqlDbConnection connection) => Task.Run(() => EnsureCatalogInfrastructure(connection));

        /// <summary>
        /// <para>Creates all tables (and views) unconditionally and records them in the catalogue at the given version.</para>
        /// <para>Use this for a fresh database. The catalogue infrastructure must already exist (call
        /// EnsureCatalogInfrastructure first).</para>
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="version">The database version the created schema corresponds to.</param>
        public void CreateTables(SqlDbConnection connection, string version)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            using (AcquireLock(connection))
            {
                EntityFinder.EntityTypeInfo[] types = LoadTypes(includeObsolete: false);
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (info.View)
                        continue;
                    RaiseCreate(info.Table);
                    ActionController.Create(connection, info);
                    InvokeAttribute<OnEntityCreateAttribute>(info, connection);
                    mStore.WriteApplied(connection, mScope, info.Table, version, DesiredDto(info));
                }

                // Views are created after their backing tables (they may select from them) but are not
                // catalogued - like UpdateTables, which always drops+recreates them. This keeps CreateTables
                // a drop-in parity replacement for CreateEntityController.CreateTables, which creates views.
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (!info.View)
                        continue;
                    RaiseCreate(info.Table);
                    ActionController.Create(connection, info);
                    InvokeAttribute<OnEntityCreateAttribute>(info, connection);
                }
            }
        }

        /// <summary>Creates tables (async version).</summary>
        public Task CreateTablesAsync(SqlDbConnection connection, string version) => Task.Run(() => CreateTables(connection, version));

        /// <summary>
        /// Drops all discovered tables (including obsolete ones) in reverse dependency order and tombstones them in the catalogue.
        /// </summary>
        public void DropTables(SqlDbConnection connection)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            using (AcquireLock(connection))
            {
                EntityFinder.EntityTypeInfo[] types = LoadTypes(includeObsolete: true);
                string currentVersion = mStore.ReadCurrentVersion(connection, mScope);
                for (int i = types.Length - 1; i >= 0; i--)
                {
                    EntityFinder.EntityTypeInfo info = types[i];
                    InvokeAttribute<OnEntityDropAttribute>(info, connection);
                    RaiseDrop(info.Table);
                    ActionController.Drop(connection, info);
                    mStore.WriteTombstone(connection, mScope, info.Table, currentVersion);
                }
            }
        }

        /// <summary>Drops tables (async version).</summary>
        public Task DropTablesAsync(SqlDbConnection connection) => Task.Run(() => DropTables(connection));

        /// <summary>
        /// How an update handles an implicit, data-destroying removal (see
        /// <see cref="DataLossPolicy"/>).
        /// </summary>
        public enum CatalogDataLossPolicy
        {
            /// <summary>Refuse the update (throw) when it would drop a column or the dynamic-properties side
            /// table that was not explicitly marked obsolete. The safe default.</summary>
            Fail,

            /// <summary>Allow such a drop to proceed; the data in the dropped column or side table is
            /// lost.</summary>
            Drop,
        }

        /// <summary>
        /// How AdoptExistingScope treats a pre-catalogue database.
        /// </summary>
        public enum CatalogAdoptMode
        {
            /// <summary>Recommended: verify the database already matches the model, apply no DDL, and throw SchemaUpdateRequired if it differs.</summary>
            TrustModel,

            /// <summary>Practical: bring the database into line with the model first (via the obsolete controller's introspection reconcile), then record it.</summary>
            ReconcileToModel,
        }

        /// <summary>
        /// <para>True when the scope has no catalogue yet but at least one of its non-view tables physically exists (a pre-catalogue database that must be adopted, not created or updated).</para>
        /// <para>A genuinely fresh database (no catalogue and no tables) returns false; use CreateTables or
        /// UpdateTables for that. The catalogue infrastructure must already exist (call
        /// EnsureCatalogInfrastructure first).</para>
        /// </summary>
        /// <param name="connection">The connection to inspect.</param>
        public bool IsOrphanScopeExists(SqlDbConnection connection)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            if (mStore.ReadCurrentVersion(connection, mScope) != null)
                return false;

            EntityFinder.EntityTypeInfo[] types = LoadTypes(includeObsolete: false);
            foreach (EntityFinder.EntityTypeInfo info in types)
            {
                if (info.View)
                    continue;
                if (connection.DoesObjectExist(info.Table, null, TableObjectType))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// <para>Onboards a pre-catalogue database (its tables exist but it has no catalogue) by recording the model as the initial state at the given version.</para>
        /// <para>Runs no patches - it only establishes the version baseline, after which a normal UpdateTables
        /// replays only patches newer than that version. Refuses with CatalogScopeAlreadyAdopted if the scope
        /// is already catalogued. TrustModel verifies the database already matches the model and throws
        /// SchemaUpdateRequired if it does not; ReconcileToModel brings the database into line first. Both then
        /// record the same model snapshot.</para>
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="version">The database version the adopted schema corresponds to.</param>
        /// <param name="mode">Whether to verify the match (Recommended) or reconcile first (Practical).</param>
        public void AdoptExistingScope(SqlDbConnection connection, string version, CatalogAdoptMode mode = CatalogAdoptMode.TrustModel)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            using (AcquireLock(connection))
            {
                string current = mStore.ReadCurrentVersion(connection, mScope);
                if (current != null)
                    throw new EfSqlException(EfExceptionCode.CatalogScopeAlreadyAdopted, NormalizedScope, current);

                // Verify (TrustModel -> failIfUpdateNeeded throws on drift) or reconcile (ReconcileToModel)
                // the live database against the model through the old controller. No catalogue, no patches.
                new CreateEntityControllerInternal(mAssemblies, mScope)
                    .UpdateTables(connection, EntityUpdateMode.Update, null, failIfUpdateNeeded: mode == CatalogAdoptMode.TrustModel);

                // Record the model as the initial catalogue state at the given version.
                EntityFinder.EntityTypeInfo[] types = LoadTypes(includeObsolete: false);
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (info.View)
                        continue;
                    mStore.WriteApplied(connection, mScope, info.Table, version, DesiredDto(info));
                }
            }
        }

        /// <summary>Adopts an existing scope (async version).</summary>
        public Task AdoptExistingScopeAsync(SqlDbConnection connection, string version, CatalogAdoptMode mode = CatalogAdoptMode.TrustModel)
            => Task.Run(() => AdoptExistingScope(connection, version, mode));

        /// <summary>Update tables (async version).</summary>
        public Task UpdateTablesAsync(SqlDbConnection connection, string version, EntityUpdateMode defaultUpdateMode, IDictionary<Type, EntityUpdateMode> individualUpdateModes = null)
            => Task.Run(() => UpdateTables(connection, version, defaultUpdateMode, individualUpdateModes));

        /// <summary>
        /// <para>Reconciles the scope to the declared model by diffing it against the catalogue, applying the difference, and recording the new state at the given version.</para>
        /// <para>Obsolete entities are dropped and tombstoned; [c]Recreate[/c] tables are dropped and
        /// recreated (guarded against breaking an active foreign key); views are dropped and recreated.
        /// [c]Update[/c] and [c]CreateNew[/c] behave identically (as in the obsolete CreateEntityController,
        /// where only [c]Recreate[/c] is a distinct mode). See the class description for the version
        /// guard.</para>
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="version">The database version being applied.</param>
        /// <param name="defaultUpdateMode">The default update mode.</param>
        /// <param name="individualUpdateModes">Per-type update modes.</param>
        public void UpdateTables(SqlDbConnection connection, string version, EntityUpdateMode defaultUpdateMode, IDictionary<Type, EntityUpdateMode> individualUpdateModes = null)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            using (AcquireLock(connection))
            {
                EntityFinder.EntityTypeInfo[] types = LoadTypes(includeObsolete: true);

                // A table that is being dropped or recreated must not orphan an active foreign key from a
                // table that survives - same guard as CreateEntityController.
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (info.View)
                        continue;
                    if (info.Obsolete || Mode(info, defaultUpdateMode, individualUpdateModes) == EntityUpdateMode.Recreate)
                    {
                        EntityFinder.EntityTypeInfo dependent = FindActiveDependent(types, info, defaultUpdateMode, individualUpdateModes);
                        if (dependent != null)
                            throw new EfSqlException(EfExceptionCode.CannotRecreateTable, info.Table, dependent.Table);
                    }
                }

                IReadOnlyDictionary<string, CatalogTableDto> stored = mStore.ReadAppliedForScope(connection, mScope);
                string currentVersion = mStore.ReadCurrentVersion(connection, mScope);

                // Orphan pre-check, BEFORE any DDL: a scope with no catalogue but pre-existing tables (or
                // patch history) was managed before the catalogue. Refuse cleanly and route to explicit
                // adoption, rather than diffing against null (which would CreateTable over existing tables)
                // or replaying patches against an unknown baseline. This is why the guard is here and not in
                // replay - replay runs after structure has already been written.
                if (currentVersion == null)
                {
                    foreach (EntityFinder.EntityTypeInfo info in types)
                        if (!info.View && connection.DoesObjectExist(info.Table, null, TableObjectType))
                            throw new EfSqlException(EfExceptionCode.CatalogOrphanScope, NormalizedScope);
                    EfPatchHistoryRecord ledgerTip = ReadLedgerTip(connection);
                    if (ledgerTip != null)
                        throw new EfSqlException(EfExceptionCode.CatalogOrphanPatchHistory, NormalizedScope,
                            ledgerTip.MajorVersion + "." + ledgerTip.MinorVersion + "." + ledgerTip.PatchVersion);
                }

                // Pre-pass: compute the per-table plan and whether the run changes anything (views excluded
                // - they are always recreated on apply and are not catalogued).
                var desiredByType = new Dictionary<Type, CatalogTableDto>();
                var changesByType = new Dictionary<Type, IReadOnlyList<CatalogChange>>();
                bool anyChange = false;
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (info.View)
                        continue;
                    if (info.Obsolete)
                    {
                        if (stored.ContainsKey(info.Table))
                            anyChange = true;
                        continue;
                    }
                    CatalogTableDto desired = DesiredDto(info);
                    desiredByType[info.EntityType] = desired;
                    if (Mode(info, defaultUpdateMode, individualUpdateModes) == EntityUpdateMode.Recreate)
                    {
                        anyChange = true;
                        continue;
                    }
                    stored.TryGetValue(info.Table, out CatalogTableDto storedDto);
                    IReadOnlyList<CatalogChange> changes = CatalogDiff.Compare(desired, storedDto);
                    changesByType[info.EntityType] = changes;
                    if (changes.Count > 0)
                        anyChange = true;
                }

                // Scope-level version guard, before any DDL.
                if (currentVersion != null)
                {
                    int cmp = CompareVersion(version, currentVersion);
                    if (cmp < 0)
                        throw new EfSqlException(EfExceptionCode.CatalogVersionRegressed, NormalizedScope, version ?? string.Empty, currentVersion);
                    if (cmp == 0)
                    {
                        if (anyChange)
                            throw new EfSqlException(EfExceptionCode.CatalogModelChangedWithoutVersionBump, NormalizedScope, version ?? string.Empty);
                        return; // clean, idempotent re-run - touches nothing
                    }
                }

                // Data-loss guard, before ANY DDL (so a refusal is atomic - no table is touched): an implicit
                // removal that would destroy data - a column that left the model without an
                // [ObsoleteEntityProperty] marker, or the dynamic-properties side table - is refused unless
                // DataLossPolicy opts into the loss. Explicit [ObsoleteEntityProperty] / [ObsoleteEntity]
                // drops and Recreate are exempt (they are deliberate).
                if (DataLossPolicy == CatalogDataLossPolicy.Fail)
                {
                    foreach (EntityFinder.EntityTypeInfo info in types)
                    {
                        if (info.View || info.Obsolete ||
                            Mode(info, defaultUpdateMode, individualUpdateModes) == EntityUpdateMode.Recreate)
                            continue;
                        if (!changesByType.TryGetValue(info.EntityType, out IReadOnlyList<CatalogChange> changes))
                            continue;
                        foreach (CatalogChange change in changes)
                        {
                            if ((change.Kind == CatalogChangeKind.DropColumn || change.Kind == CatalogChangeKind.DropGeometryColumn)
                                    && FindObsoleteProperty(info, change.Column.Name) == null)
                                throw new EfSqlException(EfExceptionCode.CatalogColumnDropWouldLoseData, info.Table, change.Column.Name);
                            if (change.Kind == CatalogChangeKind.DropDynamicPropertiesTable)
                                throw new EfSqlException(EfExceptionCode.CatalogDynamicPropertiesDropWouldLoseData, info.Table);
                        }
                    }
                }

                // Plan every table before the first DDL: a refusal found here leaves the database and the
                // catalogue untouched, instead of stamping the earlier tables with the new version and
                // leaving the scope stuck (the re-run would see "model changed without a version bump").
                var plansByType = new Dictionary<Type, TablePlan>();
                foreach (KeyValuePair<Type, IReadOnlyList<CatalogChange>> entry in changesByType)
                    if (entry.Value.Count > 0)
                        plansByType[entry.Key] = PlanChanges(Array.Find(types, t => t.EntityType == entry.Key), entry.Value);

                // Drop phase (reverse dependency order): obsolete tables are dropped+tombstoned; recreate
                // targets are dropped now and recreated below.
                for (int i = types.Length - 1; i >= 0; i--)
                {
                    EntityFinder.EntityTypeInfo info = types[i];
                    if (info.View || !stored.ContainsKey(info.Table))
                        continue;
                    if (info.Obsolete)
                    {
                        InvokeAttribute<OnEntityDropAttribute>(info, connection);
                        RaiseDrop(info.Table);
                        ActionController.Drop(connection, info);
                        mStore.WriteTombstone(connection, mScope, info.Table, version);
                    }
                    else if (Mode(info, defaultUpdateMode, individualUpdateModes) == EntityUpdateMode.Recreate)
                    {
                        RaiseDrop(info.Table);
                        ActionController.Drop(connection, info);
                    }
                }

                // Create/update phase (dependency order), stamping every live table with the version.
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (info.View || info.Obsolete)
                        continue;
                    CatalogTableDto desired = desiredByType[info.EntityType];
                    if (Mode(info, defaultUpdateMode, individualUpdateModes) == EntityUpdateMode.Recreate)
                    {
                        RaiseCreate(info.Table);
                        ActionController.Create(connection, info);
                        InvokeAttribute<OnEntityCreateAttribute>(info, connection);
                        mStore.WriteApplied(connection, mScope, info.Table, version, desired);
                        continue;
                    }
                    IReadOnlyList<CatalogChange> changes = changesByType[info.EntityType];
                    if (changes.Count == 0)
                    {
                        mStore.AdvanceVersion(connection, mScope, info.Table, version);
                        continue;
                    }
                    ApplyPlan(connection, info, plansByType[info.EntityType]);
                    mStore.WriteApplied(connection, mScope, info.Table, version, desired);
                }

                // Views: always dropped and recreated (not diffed / not catalogued).
                foreach (EntityFinder.EntityTypeInfo info in types)
                {
                    if (!info.View)
                        continue;
                    if (info.Obsolete)
                    {
                        InvokeAttribute<OnEntityDropAttribute>(info, connection);
                        RaiseDrop(info.Table);
                        ActionController.Drop(connection, info);
                        continue;
                    }
                    ActionController.Drop(connection, info);
                    RaiseCreate(info.Table);
                    ActionController.Create(connection, info);
                    InvokeAttribute<OnEntityCreateAttribute>(info, connection);
                }

                // Structure has converged to the target version; now replay coded patches in (Vc, Vi] -
                // but ONLY for a real version transition of an already-catalogued database. First contact
                // (currentVersion == null) runs NO patches: the freshly-created structure already reflects
                // everything up to Vi, exactly as EfPatchProcessor stamps-and-runs-none on a fresh database.
                // This keeps first-contact UpdateTables consistent with CreateTables (both patch-free) and
                // matches the established greenfield behaviour - there is no "fresh install seeds via patch
                // replay" path, because the old processor never had one. Patches migrate an existing DB
                // across versions; a fresh DB has nothing to migrate.
                if (currentVersion != null)
                    ActionController.ReplayPatches(connection, mAssemblies, mScope, VersionKey(currentVersion), VersionKey(version));
            }
        }

        private static EntityUpdateMode Mode(EntityFinder.EntityTypeInfo info, EntityUpdateMode defaultMode, IDictionary<Type, EntityUpdateMode> individual)
        {
            if (individual != null && individual.TryGetValue(info.EntityType, out EntityUpdateMode mode))
                return mode;
            return defaultMode;
        }

        // A surviving (non-obsolete, non-recreate) table that holds an active foreign key to the table
        // being dropped/recreated, or null if none - dropping would break its constraint.
        private static EntityFinder.EntityTypeInfo FindActiveDependent(EntityFinder.EntityTypeInfo[] types, EntityFinder.EntityTypeInfo target, EntityUpdateMode defaultMode, IDictionary<Type, EntityUpdateMode> individual)
        {
            foreach (EntityFinder.EntityTypeInfo other in types)
            {
                if (other == target || other.Obsolete || other.View)
                    continue;
                if (Mode(other, defaultMode, individual) == EntityUpdateMode.Recreate)
                    continue;
                if (HasActiveForeignKey(other.EntityType, target.EntityType))
                    return other;
            }
            return null;
        }

        private static bool HasActiveForeignKey(Type dependentType, Type referencedType)
        {
            foreach (PropertyInfo property in dependentType.GetProperties())
            {
                if (property.PropertyType != referencedType)
                    continue;
                if (property.GetCustomAttribute<ObsoleteEntityPropertyAttribute>() != null)
                    continue;
                EntityPropertyAttribute attr = property.GetCustomAttribute<EntityPropertyAttribute>();
                if (attr != null && attr.ForeignKey)
                    return true;
            }
            return false;
        }

        // What one table's changes resolve to. Built by PlanChanges for every table before the first DDL,
        // so every refusal (a column alter, a unique single-column index, an unknown change kind, a model
        // object that cannot be resolved) happens while the database is still untouched.
        private sealed class TablePlan
        {
            public bool CreateTable { get; set; }
            public List<TableDescriptor.ColumnInfo> AddColumns { get; } = new List<TableDescriptor.ColumnInfo>();
            public List<CatalogColumnDto> DropColumns { get; } = new List<CatalogColumnDto>();
            public List<CompositeIndex> AddIndexes { get; } = new List<CompositeIndex>();
            public List<string> DropIndexes { get; } = new List<string>();
            public List<KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>> AddSpatialIndexes { get; } = new List<KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>>();
            public List<KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>> DropSpatialIndexes { get; } = new List<KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>>();
            public bool AddDynamicProperties { get; set; }
            public bool DropDynamicProperties { get; set; }
        }

        private static TablePlan PlanChanges(EntityFinder.EntityTypeInfo info, IReadOnlyList<CatalogChange> changes)
        {
            TableDescriptor descriptor = AllEntities.Inst[info.EntityType].TableDescriptor;
            var plan = new TablePlan();

            foreach (CatalogChange change in changes)
            {
                switch (change.Kind)
                {
                    case CatalogChangeKind.CreateTable:
                        // A CreateTable is exclusive: it carries the whole table (columns + its indexes).
                        return new TablePlan { CreateTable = true };

                    case CatalogChangeKind.AddColumn:
                    case CatalogChangeKind.AddGeometryColumn:
                        // A geometry column adds through the same ALTER path as a plain one; the geo-aware
                        // AlterTableQueryBuilder emits the column, its registration and its spatial indexes.
                        plan.AddColumns.Add(ResolveColumn(descriptor, change.Column));
                        break;

                    case CatalogChangeKind.DropColumn:
                    case CatalogChangeKind.DropGeometryColumn:
                        // ReconstructDroppedColumn rebuilds .Geometry from the catalogued form so the ALTER
                        // path can drop the spatial indexes and unregister the geometry column first.
                        plan.DropColumns.Add(change.Column);
                        break;

                    case CatalogChangeKind.AddSpatialIndex:
                        plan.AddSpatialIndexes.Add(new KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>(
                            ResolveColumnByName(descriptor, change.ColumnName), ToSpatialIndexDefinition(change.SpatialIndex)));
                        break;

                    case CatalogChangeKind.DropSpatialIndex:
                        plan.DropSpatialIndexes.Add(new KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition>(
                            ResolveColumnByName(descriptor, change.ColumnName), ToSpatialIndexDefinition(change.SpatialIndex)));
                        break;

                    case CatalogChangeKind.AlterColumn:
                        // No portable in-place column modify exists (a deliberate design choice, because
                        // column-change semantics diverge sharply per driver). Refuse and route the change
                        // through a coded patch, as CreateEntityController does for complex changes.
                        throw new EfSqlException(EfExceptionCode.CatalogColumnAlterNotSupported, info.Table, change.Column.Name);

                    case CatalogChangeKind.AddIndex:
                        plan.AddIndexes.Add(SingleColumnIndex(RequirePlainIndex(change)));
                        break;

                    case CatalogChangeKind.DropIndex:
                        plan.DropIndexes.Add(RequirePlainIndex(change));
                        break;

                    case CatalogChangeKind.AddCompositeIndex:
                        plan.AddIndexes.Add(ResolveCompositeIndex(descriptor, change.IndexName));
                        break;

                    case CatalogChangeKind.DropCompositeIndex:
                        plan.DropIndexes.Add(change.IndexName);
                        break;

                    case CatalogChangeKind.AddJsonIndex:
                        plan.AddIndexes.Add(ResolveJsonIndex(descriptor, change.ColumnName, change.IndexName));
                        break;

                    case CatalogChangeKind.DropJsonIndex:
                        plan.DropIndexes.Add(change.IndexName);
                        break;

                    case CatalogChangeKind.AddDynamicPropertiesTable:
                        plan.AddDynamicProperties = true;
                        break;

                    case CatalogChangeKind.DropDynamicPropertiesTable:
                        plan.DropDynamicProperties = true;
                        break;

                    default:
                        throw new NotSupportedException(
                            $"CatalogEntityController does not apply change kind {change.Kind}.");
                }
            }
            return plan;
        }

        private void ApplyPlan(SqlDbConnection connection, EntityFinder.EntityTypeInfo info, TablePlan plan)
        {
            if (plan.CreateTable)
            {
                RaiseCreate(info.Table);
                ActionController.Create(connection, info);
                InvokeAttribute<OnEntityCreateAttribute>(info, connection);
                return;
            }

            TableDescriptor descriptor = AllEntities.Inst[info.EntityType].TableDescriptor;
            bool changed = false;

            // The side table references the owner PK, so it is dropped first and created last.
            if (plan.DropDynamicProperties)
            {
                ActionController.DropDynamicPropertiesTable(connection, info);
                changed = true;
            }

            // Fixed order matching the diff: drop indexes -> drop columns -> add columns -> add indexes.
            if (plan.DropIndexes.Count > 0)
            {
                foreach (string logicalName in plan.DropIndexes)
                    ActionController.DropIndex(connection, descriptor, logicalName);
                changed = true;
            }
            if (plan.DropSpatialIndexes.Count > 0)
            {
                foreach (KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition> index in plan.DropSpatialIndexes)
                    ActionController.DropSpatialIndex(connection, descriptor, index.Key, index.Value);
                changed = true;
            }
            // Some drivers (e.g. SQLite) cannot drop a column; the old controller skips the drop on them
            // and leaves the column in place (a harmless, documented limitation). Match that exactly - a
            // lingering column is safe, unlike a column alter (which is refused because its only fallback is
            // destructive). The desired snapshot is still recorded by the caller, so no future run retries.
            if (plan.DropColumns.Count > 0 && connection.GetLanguageSpecifics().DropColumnSupported)
            {
                var columnInfos = new TableDescriptor.ColumnInfo[plan.DropColumns.Count];
                for (int i = 0; i < plan.DropColumns.Count; i++)
                    columnInfos[i] = ReconstructDroppedColumn(plan.DropColumns[i]);
                ActionController.DropColumns(connection, info, new TableDescriptor(info.Table), columnInfos);
                changed = true;
                foreach (CatalogColumnDto dropped in plan.DropColumns)
                {
                    PropertyInfo property = FindObsoleteProperty(info, dropped.Name);
                    if (property != null)
                        InvokeAttribute<OnEntityPropertyDropAttribute>(property, connection);
                }
            }
            if (plan.AddColumns.Count > 0)
            {
                ActionController.AddColumns(connection, info, new TableDescriptor(info.Table), plan.AddColumns.ToArray());
                changed = true;
                foreach (TableDescriptor.ColumnInfo column in plan.AddColumns)
                    InvokeAttribute<OnEntityPropertyCreateAttribute>(column, connection);
            }
            if (plan.AddIndexes.Count > 0)
            {
                foreach (CompositeIndex index in plan.AddIndexes)
                    ActionController.CreateIndex(connection, descriptor, index);
                changed = true;
            }
            if (plan.AddSpatialIndexes.Count > 0)
            {
                foreach (KeyValuePair<TableDescriptor.ColumnInfo, SpatialIndexDefinition> index in plan.AddSpatialIndexes)
                    ActionController.CreateSpatialIndex(connection, descriptor, index.Key, index.Value);
                changed = true;
            }
            if (plan.AddDynamicProperties)
            {
                ActionController.CreateDynamicPropertiesTable(connection, info);
                changed = true;
            }

            if (changed)
                RaiseUpdate(info.Table);
        }

        // Single-column unique-index changes have no portable, uniqueness-preserving reconcile path
        // (CompositeIndex carries no uniqueness), so they are refused for now; the plain (Sorted) case
        // returns the column name that both names and keys the index.
        private static string RequirePlainIndex(CatalogChange change)
        {
            if (change.Unique)
                throw new NotSupportedException(
                    $"CatalogEntityController does not yet reconcile the unique single-column index on {change.TableName}.{change.ColumnName}; it arrives in a later increment.");
            return change.ColumnName;
        }

        private static CompositeIndex SingleColumnIndex(string columnName)
        {
            var index = new CompositeIndex(columnName);
            index.Add(columnName);
            return index;
        }

        // An added composite/JSON index is present in the model, so resolve the real CompositeIndex from
        // the descriptor rather than rebuilding it from the catalogued form.
        private static CompositeIndex ResolveCompositeIndex(TableDescriptor descriptor, string name)
        {
            if (descriptor.Metadata is ICompositeIndexMetadata metadata)
                foreach (CompositeIndex index in metadata.Indexes)
                    if (index.Name == name)
                        return index;
            throw new EfSqlException(EfExceptionCode.TypeIsUnsupported, name);
        }

        private static CompositeIndex ResolveJsonIndex(TableDescriptor descriptor, string columnName, string indexName)
        {
            foreach (TableDescriptor.ColumnInfo column in descriptor)
                if (column.Name == columnName && column.Json != null)
                    foreach (JsonIndexDefinition def in column.Json.Indexes)
                        if (def.Name == indexName)
                            return CompositeIndex.ForJson(def.Name, column.Name, def.Path, def.DbType);
            throw new EfSqlException(EfExceptionCode.TypeIsUnsupported, indexName);
        }

        // Resolves a diff column back to the model's ColumnInfo (matched by SQL name or property id).
        private static TableDescriptor.ColumnInfo ResolveColumn(TableDescriptor descriptor, CatalogColumnDto column)
        {
            foreach (TableDescriptor.ColumnInfo candidate in descriptor)
                if (candidate.Name == column.Name || candidate.ID == column.Id)
                    return candidate;
            throw new EfSqlException(EfExceptionCode.TypeIsUnsupported, column.Name);
        }

        // A dropped column is gone from the model, so rebuild the little the ALTER builder needs from the
        // catalogued form: the SQL name, the sorted flag, whether it carried a foreign key, and - for a
        // geometry column - its geometry metadata (with the spatial indexes to tear down first).
        private static TableDescriptor.ColumnInfo ReconstructDroppedColumn(CatalogColumnDto column)
            => new TableDescriptor.ColumnInfo
            {
                Name = column.Name,
                Sorted = column.Sorted,
                ForeignTable = column.ForeignTable != null ? mDummyTable : null,
                Geometry = column.Geometry != null ? ToGeometryMetadata(column.Geometry) : null,
            };

        // Resolves a live descriptor column by SQL name for a spatial-index change (the geometry column
        // still exists in the model; only one of its indexes is being added or dropped).
        private static TableDescriptor.ColumnInfo ResolveColumnByName(TableDescriptor descriptor, string name)
        {
            foreach (TableDescriptor.ColumnInfo candidate in descriptor)
                if (candidate.Name == name)
                    return candidate;
            throw new EfSqlException(EfExceptionCode.ColumnNotFound, name);
        }

        private static SpatialIndexDefinition ToSpatialIndexDefinition(CatalogSpatialIndexDto dto)
            => new SpatialIndexDefinition(dto.Name, dto.HasBoundingBox, dto.MinX, dto.MinY, dto.MaxX, dto.MaxY, dto.Tolerance);

        private static GeometryColumnMetadata ToGeometryMetadata(CatalogGeometryDto dto)
        {
            var indexes = new List<SpatialIndexDefinition>();
            foreach (CatalogSpatialIndexDto ix in dto.Indexes)
                indexes.Add(ToSpatialIndexDefinition(ix));
            GeometrySubtype subtype = Enum.TryParse(dto.Subtype, out GeometrySubtype parsed) ? parsed : GeometrySubtype.Geometry;
            return new GeometryColumnMetadata(typeof(byte[]), dto.Srid, subtype, dto.HasZ, dto.HasM, dto.Nullable, indexes);
        }

        // Finds the [ObsoleteEntityProperty] property whose field maps to a dropped column, so its
        // OnEntityPropertyDrop hook can fire (the column is not in the model's descriptor any more).
        private PropertyInfo FindObsoleteProperty(EntityFinder.EntityTypeInfo info, string columnName)
        {
            EntityNamingPolicy policy = info.NamingPolicy == EntityNamingPolicy.Default
                ? AllEntities.Inst.NamingPolicy[mScope]
                : info.NamingPolicy;
            foreach (PropertyInfo property in info.EntityType.GetProperties())
            {
                ObsoleteEntityPropertyAttribute attribute = property.GetCustomAttribute<ObsoleteEntityPropertyAttribute>();
                if (attribute == null)
                    continue;
                string field = attribute.Field ?? EntityNameConvertor.ConvertName(property.Name, policy);
                if (string.Equals(field, columnName, StringComparison.OrdinalIgnoreCase))
                    return property;
            }
            return null;
        }

        private void RaiseCreate(string table) => Raise(CreateEntityControllerEventArgs.Action.Create, table);

        private void RaiseDrop(string table) => Raise(CreateEntityControllerEventArgs.Action.Drop, table);

        private void RaiseUpdate(string table) => Raise(CreateEntityControllerEventArgs.Action.Update, table);

        private void Raise(CreateEntityControllerEventArgs.Action action, string table)
        {
            if (OnAction != null)
                OnAction.Invoke(this, new CreateEntityControllerEventArgs(action, table));
        }
    }
}
