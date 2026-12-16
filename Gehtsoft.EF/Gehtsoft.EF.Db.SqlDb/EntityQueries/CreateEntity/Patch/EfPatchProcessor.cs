using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;
using Microsoft.Extensions.DependencyInjection;

#pragma warning disable S6966 // false positive: methods use sync/async branching pattern

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries.CreateEntity.Patch
{
    public static class EfPatchProcessor
    {
        public class EfPatchInstance
        {
            public EfPatchAttribute Version { get; }
            public Type PatchType { get; }

            public EfPatchInstance(EfPatchAttribute version, Type type)
            {
                Version = version;
                PatchType = type;
            }

            public object Create(IServiceProvider serviceProvider = null)
            {
                if (serviceProvider != null)
                    return ActivatorUtilities.CreateInstance(serviceProvider, PatchType);
                else
                    return Activator.CreateInstance(PatchType);
            }
        }

        internal class EfPatchInstanceComparer : IComparer<EfPatchInstance>
        {
            public int Compare(EfPatchInstance x, EfPatchInstance y)
            {
                if (x == null && y == null)
                    return 0;
                if (x == null)
                    return -1;
                if (y == null)
                    return 1;

                return VersionKey(x.Version.MajorVersion, x.Version.MinorVersion, x.Version.PatchVersion)
                    .CompareTo(VersionKey(y.Version.MajorVersion, y.Version.MinorVersion, y.Version.PatchVersion));
            }
        }

        /// <summary>The largest minor version a patch or a catalogue version may have.</summary>
        public const int MaxMinorVersion = 999;

        /// <summary>The largest patch version a patch or a catalogue version may have.</summary>
        public const int MaxPatchVersion = 9999;

        // One ordering key for a major.minor.patch version, shared by the patch processor and the catalogue.
        // The key is collision-free only while minor and patch stay in range, so a version out of range is
        // refused rather than ordered wrong (e.g. 1.0.10000 would equal 1.1.0).
        internal static long VersionKey(int major, int minor, int patch)
        {
            if (major < 0 || minor < 0 || minor > MaxMinorVersion || patch < 0 || patch > MaxPatchVersion)
                throw new ArgumentOutOfRangeException(nameof(major),
                    $"Version {major}.{minor}.{patch} is out of range: the major version must not be negative, the minor version must be 0 to {MaxMinorVersion}, the patch version must be 0 to {MaxPatchVersion}.");
            return (long)major * 10000000 + (long)minor * 10000 + patch;
        }

        public static IList<EfPatchInstance> FindAllPatches(IEnumerable<Assembly> assemblies, string scope = null)
        {
            List<EfPatchInstance> list = new List<EfPatchInstance>();
            foreach (var assembly in assemblies)
            {
                foreach (var type in assembly.GetTypes())
                {
                    var attr = type.GetCustomAttribute<EfPatchAttribute>();
                    if (attr != null && type.GetInterfaces().Any(i => i == typeof(IEfPatch)))
                    {
                        if (!string.IsNullOrEmpty(scope) && attr.Scope != scope)
                            continue;
                        VersionKey(attr.MajorVersion, attr.MinorVersion, attr.PatchVersion);    // validates the range
                        list.Add(new EfPatchInstance(attr, type));
                    }
                }
            }
            list.Sort(new EfPatchInstanceComparer());
            return list;
        }

        private static async ValueTask<EntityCollection<EfPatchHistoryRecord>> GetAllPatchesCore(SqlDbConnection connection, bool @async, string scope, int? take = null, int? skip = null)
        {
            using (var query = connection.GetSelectEntitiesQuery<EfPatchHistoryRecord>())
            {
                if (!string.IsNullOrEmpty(scope))
                    query.Where.Property(nameof(EfPatchHistoryRecord.Scope)).Eq(scope);

                query.AddOrderBy(nameof(EfPatchHistoryRecord.Applied));
                if (take != null)
                    query.Limit = take.Value;
                if (skip != null)
                    query.Skip = skip.Value;
                if (@async)
                    return await query.ReadAllAsync<EfPatchHistoryRecord>();
                else
                    return query.ReadAll<EfPatchHistoryRecord>();
            }
        }

        public static EntityCollection<EfPatchHistoryRecord> GetAllPatches(this SqlDbConnection connection, string scope, int? take = null, int? skip = null)
            => GetAllPatchesCore(connection, false, scope, take, skip).Result;

        public static Task<EntityCollection<EfPatchHistoryRecord>> GetAllPatchesAsync(this SqlDbConnection connection, string scope, int? take = null, int? skip = null)
            => GetAllPatchesCore(connection, true, scope, take, skip).AsTask();

        // The highest-versioned record of the scope. Not the latest by the Applied time: records written
        // one after another may share the time (the column is stored with one-second precision by some
        // databases) and the local clock may go back, so the time does not tell which patch is the last.
        private static async ValueTask<EfPatchHistoryRecord> GetLastAppliedPatchCore(SqlDbConnection connection, bool @async, string scope)
        {
            using (var query = connection.GetSelectEntitiesQuery<EfPatchHistoryRecord>())
            {
                query.Where.Property(nameof(EfPatchHistoryRecord.Scope)).Eq(scope);
                var records = @async ? await query.ReadAllAsync<EfPatchHistoryRecord>() : query.ReadAll<EfPatchHistoryRecord>();

                EfPatchHistoryRecord last = null;
                foreach (var record in records)
                    if (last == null || VersionKey(record.MajorVersion, record.MinorVersion, record.PatchVersion) > VersionKey(last.MajorVersion, last.MinorVersion, last.PatchVersion))
                        last = record;
                return last;
            }
        }

        public static EfPatchHistoryRecord GetLastAppliedPatch(this SqlDbConnection connection, string scope)
            => GetLastAppliedPatchCore(connection, false, scope).Result;

        public static Task<EfPatchHistoryRecord> GetLastAppliedPatchAsync(this SqlDbConnection connection, string scope)
            => GetLastAppliedPatchCore(connection, true, scope).AsTask();

        private static ValueTask<bool> SaveLastPatchCore(SqlDbConnection connection, bool @async, EfPatchInstance patch)
            => SaveHistoryRecordCore(connection, @async, patch.Version.Scope, patch.Version.MajorVersion, patch.Version.MinorVersion, patch.Version.PatchVersion);

        private static async ValueTask<bool> SaveHistoryRecordCore(SqlDbConnection connection, bool @async, string scope, int major, int minor, int patch)
        {
            using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
            {
                var r = new EfPatchHistoryRecord(scope, major, minor, patch, DateTime.Now);
                if (@async)
                    await query.ExecuteAsync(r);
                else
                    query.Execute(r);

                return true;
            }
        }

        private static Task SavePatchAsync(SqlDbConnection connection, EfPatchInstance patch)
            => SaveLastPatchCore(connection, true, patch).AsTask();

        private static void SavePatch(SqlDbConnection connection, EfPatchInstance patch)
        {
            // SyncResult rethrows a failed insert; checking IsCompleted alone swallowed it
            // (a faulted task is completed too) and the patch was applied again next time.
            SaveLastPatchCore(connection, false, patch).SyncResult();
        }

        private static async ValueTask ApplyPatchesCore(SqlDbConnection connection, bool @async, IList<EfPatchInstance> patches, string scope, IServiceProvider serviceProvider)
        {
            var patchEntityTable = AllEntities.Inst[typeof(EfPatchHistoryRecord)];
            var schema = @async ? (await connection.SchemaAsync()) : connection.Schema();

            bool created = false;
            if (!schema.Any(t => t.Name.Equals(patchEntityTable.TableDescriptor.Name)))
            {
                var createTableBuilder = connection.GetCreateTableBuilder(patchEntityTable.TableDescriptor);
                using (var query = connection.GetQuery(createTableBuilder))
                {
                    if (@async)
                        await query.ExecuteNoDataAsync();
                    else
                        query.ExecuteNoData();
                }
                created = true;
            }

            if (patches == null)
                return;

            var lastApplied = created ? null : (@async ? await connection.GetLastAppliedPatchAsync(scope) : connection.GetLastAppliedPatch(scope));

            if (lastApplied == null)
            {
                // A new database, or a scope seen for the first time (the history table is shared by all
                // scopes): the structure was just created by the current model, so no patch is applied. The
                // current state is recorded - the last patch, or the baseline 0.0.0 when there is no patch
                // yet - so that every patch added later is applied. An empty history used to mean that no
                // patch was ever applied again.
                ValueTask<bool> save = patches.Count > 0
                    ? SaveLastPatchCore(connection, @async, patches[patches.Count - 1])
                    : SaveHistoryRecordCore(connection, @async, scope, 0, 0, 0);
                if (@async)
                    await save;
                else
                    save.SyncResult();
                return;
            }

            long l = VersionKey(lastApplied.MajorVersion, lastApplied.MinorVersion, lastApplied.PatchVersion);
            for (int i = 0; i < patches.Count; i++)
            {
                if (VersionKey(patches[i].Version.MajorVersion, patches[i].Version.MinorVersion, patches[i].Version.PatchVersion) <= l)
                    continue;

                var patch = patches[i].Create(serviceProvider);
                if (async && patch is IEfPatchAsync asyncPath)
                    await asyncPath.ApplyAsync(connection);
                else
                    (patch as IEfPatch).Apply(connection);

                if (@async)
                    await SavePatchAsync(connection, patches[i]);
                else
                    SavePatch(connection, patches[i]);
            }
        }

        public static Task ApplyPatchesAsync(this SqlDbConnection connection, IList<EfPatchInstance> patches, string scope, IServiceProvider serviceProvider = null)
            => ApplyPatchesCore(connection, true, patches, scope, serviceProvider).AsTask();

        public static void ApplyPatches(this SqlDbConnection connection, IList<EfPatchInstance> patches, string scope, IServiceProvider serviceProvider = null)
            => ApplyPatchesCore(connection, false, patches, scope, serviceProvider).SyncOp();
    }
}
