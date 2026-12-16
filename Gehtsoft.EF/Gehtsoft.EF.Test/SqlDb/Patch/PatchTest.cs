using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.CreateEntity.Patch;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Moq;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb.Patch
{
    public class PatchTest
    {
        private readonly static Dictionary<Type, int> gInvocations = new Dictionary<Type, int>();

        private static void ClearInvokations() => gInvocations.Clear();

        private static void Invoke(object obj)
        {
            var t = obj.GetType();
            if (gInvocations.TryGetValue(t, out int x))
                gInvocations[t] = x + 1;
            else
                gInvocations[t] = 1;
        }

        private static int Count<T>()
        {
            if (gInvocations.TryGetValue(typeof(T), out int x))
                return x;
            return 0;
        }

        [EfPatch("patchtest1", 1, 1, 1)]
        public class Patch111 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 1, 1, 2)]
        public class Patch112 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 1, 2, 1)]
        public class Patch121 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 1, 2, 2)]
        public class Patch122 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 1, 2, 3)]
        public class Patch123 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 2, 1, 1)]
        public class Patch211 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 2, 2, 1)]
        public class Patch221 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [EfPatch("patchtest1", 3, 2, 1)]
        public class Patch321 : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [Fact]
        public void Find_Success()
        {
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");
            patches.Should().NotBeNullOrEmpty();
            patches.Should().HaveCount(8);
            patches[0].PatchType.Should().Be(typeof(Patch111));
            patches[1].PatchType.Should().Be(typeof(Patch112));
            patches[2].PatchType.Should().Be(typeof(Patch121));
            patches[3].PatchType.Should().Be(typeof(Patch122));
            patches[4].PatchType.Should().Be(typeof(Patch123));
            patches[5].PatchType.Should().Be(typeof(Patch211));
            patches[6].PatchType.Should().Be(typeof(Patch221));
            patches[7].PatchType.Should().Be(typeof(Patch321));
        }

        [Fact]
        public void Find_None()
        {
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "nonexistent");
            patches.Should().NotBeNull();
            patches.Should().HaveCount(0);
        }

        [Fact]
        public void NewPatchTable_PatchesExist()
        {
            ClearInvokations();

            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");

            using var connection = SqliteDbConnectionFactory.CreateMemory();
            connection.ApplyPatches(patches, "patchtest1");

            connection.Schema().Should().Contain(t => t.Name == "ef_patch_history");

            using (var query = connection.GetSelectEntitiesQuery<EfPatchHistoryRecord>())
            {
                var c = query.ReadAll<EfPatchHistoryRecord>();
                c.Should().HaveCount(1);
                c[0].Scope.Should().Be("patchtest1");
                c[0].MajorVersion.Should().Be(3);
                c[0].MinorVersion.Should().Be(2);
                c[0].PatchVersion.Should().Be(1);
                c[0].Applied.Should().BeWithin(TimeSpan.FromSeconds(1));
            }

            gInvocations.Should().BeEmpty();
        }

        [Fact]
        public void NewPatchTable_PatchesNotExist()
        {
            ClearInvokations();

            var patches = new List<EfPatchProcessor.EfPatchInstance>();

            using var connection = SqliteDbConnectionFactory.CreateMemory();
            connection.ApplyPatches(patches, "patchtest1");

            connection.Schema().Should().Contain(t => t.Name == "ef_patch_history");

            // The baseline 0.0.0 is recorded, so the patches added later are applied.
            using (var query = connection.GetSelectEntitiesQuery<EfPatchHistoryRecord>())
            {
                var c = query.ReadAll<EfPatchHistoryRecord>();
                c.Should().HaveCount(1);
                c[0].Scope.Should().Be("patchtest1");
                c[0].MajorVersion.Should().Be(0);
                c[0].MinorVersion.Should().Be(0);
                c[0].PatchVersion.Should().Be(0);
            }

            gInvocations.Should().BeEmpty();
        }

        [Fact]
        public void NewPatchTable_PatchesNotExist_PatchesAddedLaterAreApplied()
        {
            ClearInvokations();

            using var connection = SqliteDbConnectionFactory.CreateMemory();
            connection.ApplyPatches(new List<EfPatchProcessor.EfPatchInstance>(), "patchtest1");

            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");
            connection.ApplyPatches(patches, "patchtest1");

            Count<Patch111>().Should().Be(1);
            Count<Patch321>().Should().Be(1);
            gInvocations.Should().HaveCount(8);
        }

        [Fact]
        public void NewScope_InExistingPatchTable_IsStampedNotPatched()
        {
            ClearInvokations();
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");

            using var connection = SqliteDbConnectionFactory.CreateMemory();
            // Another scope has already created the shared history table.
            connection.ApplyPatches(new List<EfPatchProcessor.EfPatchInstance>(), "patchtest_other");

            connection.ApplyPatches(patches, "patchtest1");

            gInvocations.Should().BeEmpty();
            var last = connection.GetLastAppliedPatch("patchtest1");
            last.Should().NotBeNull();
            last.MajorVersion.Should().Be(3);
            last.MinorVersion.Should().Be(2);
            last.PatchVersion.Should().Be(1);
        }

        private static void Match<T>(EntityCollection<EfPatchHistoryRecord> collection, int index)
        {
            Count<T>().Should().Be(1);
            collection.Count.Should().BeGreaterThan(index);

            var r = collection[index];
            var attr = typeof(T).GetCustomAttribute<EfPatchAttribute>();

            attr.Should().NotBeNull();

            r.Scope.Should().Be(attr.Scope);
            r.MajorVersion.Should().Be(attr.MajorVersion);
            r.MinorVersion.Should().Be(attr.MinorVersion);
            r.PatchVersion.Should().Be(attr.PatchVersion);
            r.Applied.Should().BeWithin(TimeSpan.FromSeconds(2));
        }

        [Fact]
        public void ApplyPatches()
        {
            ClearInvokations();
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");

            using var connection = SqliteDbConnectionFactory.CreateMemory();

            using (var query = connection.GetCreateEntityQuery<EfPatchHistoryRecord>())
                query.Execute();

            using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
            {
                var r = new EfPatchHistoryRecord()
                {
                    Scope = "patchtest1",
                    MajorVersion = 1,
                    MinorVersion = 1,
                    PatchVersion = 1,
                    Applied = new DateTime(2020, 1, 1)
                };
                query.Execute(r);

                r = new EfPatchHistoryRecord()
                {
                    Scope = "patchtest1",
                    MajorVersion = 1,
                    MinorVersion = 2,
                    PatchVersion = 1,
                    Applied = new DateTime(2020, 1, 2)
                };
                query.Execute(r);
            }

            connection.ApplyPatches(patches, "patchtest1");

            Count<Patch111>().Should().Be(0);
            Count<Patch112>().Should().Be(0);
            Count<Patch121>().Should().Be(0);

            var c = connection.GetAllPatches("patchtest1");

            Match<Patch122>(c, 2);
            Match<Patch123>(c, 3);
            Match<Patch211>(c, 4);
            Match<Patch221>(c, 5);
            Match<Patch321>(c, 6);
        }

        // 1.0.10000 would order equal to 1.1.0, so the version is refused.
        [EfPatch("patchtest_range", 1, 0, 10000)]
        public class PatchOutOfRange : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                Invoke(this);
            }
        }

        [Fact]
        public void Find_VersionOutOfRange_Throws()
        {
            Action act = () => EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest_range");
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Theory]
        [InlineData(1, 0, 10000)]
        [InlineData(1, 1000, 0)]
        [InlineData(-1, 0, 0)]
        [InlineData(0, -1, 0)]
        [InlineData(0, 0, -1)]
        public void VersionKey_OutOfRange_Throws(int major, int minor, int patch)
        {
            Action act = () => EfPatchProcessor.VersionKey(major, minor, patch);
            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void VersionKey_Boundaries_AreOrdered()
        {
            EfPatchProcessor.VersionKey(1, 0, 9999).Should().BeLessThan(EfPatchProcessor.VersionKey(1, 1, 0));
            EfPatchProcessor.VersionKey(1, 999, 9999).Should().BeLessThan(EfPatchProcessor.VersionKey(2, 0, 0));
            EfPatchProcessor.VersionKey(300, 0, 0).Should().BeGreaterThan(EfPatchProcessor.VersionKey(299, 999, 9999));
        }

        // Drops the history table, so writing its own history record fails.
        [EfPatch("patchtest_savefail", 1, 0, 1)]
        public class PatchDroppingHistory : IEfPatch
        {
            public void Apply(SqlDbConnection connection)
            {
                using (var query = connection.GetQuery("DROP TABLE ef_patch_history"))
                    query.ExecuteNoData();
            }
        }

        [Fact]
        public void ApplyPatches_HistoryWriteFails_Throws()
        {
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest_savefail");

            using var connection = SqliteDbConnectionFactory.CreateMemory();

            using (var query = connection.GetCreateEntityQuery<EfPatchHistoryRecord>())
                query.Execute();
            using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
                query.Execute(new EfPatchHistoryRecord("patchtest_savefail", 1, 0, 0, new DateTime(2020, 1, 1)));

            Action act = () => connection.ApplyPatches(patches, "patchtest_savefail");
            act.Should().Throw<Exception>();
        }

        [Fact]
        public void ApplyPatches_LastPatchIsTheHighestVersion_NotTheLatestTime()
        {
            ClearInvokations();
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");

            using var connection = SqliteDbConnectionFactory.CreateMemory();

            using (var query = connection.GetCreateEntityQuery<EfPatchHistoryRecord>())
                query.Execute();

            // 1.2.1 is the last applied patch, but its record carries the earlier time
            // (e.g. the clock went back, or both records got the same second).
            using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
            {
                query.Execute(new EfPatchHistoryRecord("patchtest1", 1, 2, 1, new DateTime(2020, 1, 1)));
                query.Execute(new EfPatchHistoryRecord("patchtest1", 1, 1, 1, new DateTime(2020, 1, 2)));
            }

            var last = connection.GetLastAppliedPatch("patchtest1");
            last.MinorVersion.Should().Be(2);

            connection.ApplyPatches(patches, "patchtest1");

            Count<Patch112>().Should().Be(0);
            Count<Patch121>().Should().Be(0);
            Count<Patch122>().Should().Be(1);
            Count<Patch321>().Should().Be(1);
        }

        [Fact]
        public async Task ApplyPatchesAsync()
        {
            ClearInvokations();
            var patches = EfPatchProcessor.FindAllPatches(new Assembly[] { this.GetType().Assembly }, "patchtest1");

            using var connection = SqliteDbConnectionFactory.CreateMemory();

            using (var query = connection.GetCreateEntityQuery<EfPatchHistoryRecord>())
                query.Execute();

            using (var query = connection.GetInsertEntityQuery<EfPatchHistoryRecord>())
            {
                var r = new EfPatchHistoryRecord()
                {
                    Scope = "patchtest1",
                    MajorVersion = 1,
                    MinorVersion = 1,
                    PatchVersion = 1,
                    Applied = new DateTime(2020, 1, 1)
                };
                query.Execute(r);

                r = new EfPatchHistoryRecord()
                {
                    Scope = "patchtest1",
                    MajorVersion = 1,
                    MinorVersion = 2,
                    PatchVersion = 1,
                    Applied = new DateTime(2020, 1, 2)
                };
                query.Execute(r);
            }

            await connection.ApplyPatchesAsync(patches, "patchtest1");

            Count<Patch111>().Should().Be(0);
            Count<Patch112>().Should().Be(0);
            Count<Patch121>().Should().Be(0);

            var c = connection.GetAllPatches("patchtest1");

            Match<Patch122>(c, 2);
            Match<Patch123>(c, 3);
            Match<Patch211>(c, 4);
            Match<Patch221>(c, 5);
            Match<Patch321>(c, 6);
        }
    }
}
