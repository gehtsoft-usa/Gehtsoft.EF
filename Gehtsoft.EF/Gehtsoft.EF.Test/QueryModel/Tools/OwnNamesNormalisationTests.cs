using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using AwesomeAssertions;
using Gehtsoft.EF.QueryModel.Tools;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Tools
{
    /// <summary>
    /// Phase 9 step 0 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md): the names the generator writes itself (decision 2:
    /// the names a placeholder resolves to today, <c>entity0</c>, <c>cte0</c>, <c>hier0</c>, <c>qmp0</c>, <c>leq0</c>,
    /// <c>auto0_1</c>, <c>treeroot0</c>) are a rename of the placeholders for the equivalence check and the corpus diff;
    /// a name a caller chose is not.
    /// </summary>
    public sealed class OwnNamesNormalisationTests
    {
        [Theory]
        // the sources, a result column named after its source, the generated parameters
        [InlineData(
            "SELECT {__ef_entity3}.a, {__ef_entity3}.b AS {__ef_entity3}_b FROM t AS {__ef_entity3} INNER JOIN u AS {__ef_entity8} ON {__ef_entity8}.x = {__ef_entity3}.a WHERE {__ef_entity3}.a = @{__ef_leq7} AND {__ef_entity8}.c = @{__ef_auto4}_1",
            "SELECT entity0.a, entity0.b AS entity0_b FROM t AS entity0 INNER JOIN u AS entity1 ON entity1.x = entity0.a WHERE entity0.a = @leq0 AND entity1.c = @auto0_1")]
        // a CTE and the hierarchy's names
        [InlineData(
            "WITH {__ef_cte5} AS (SELECT a FROM t) SELECT {__ef_hier2}.a FROM {__ef_cte5} AS {__ef_hier2} WHERE {__ef_hier2}.a = :{__ef_treeroot9}",
            "WITH cte0 AS (SELECT a FROM t) SELECT hier0.a FROM cte0 AS hier0 WHERE hier0.a = :treeroot0")]
        // the numbers do not matter, only the order of first appearance
        [InlineData("SELECT entity4.a FROM t AS entity4 WHERE entity4.a = @qmp3", "SELECT entity0.a FROM t AS entity0 WHERE entity0.a = @qmp0")]
        public void TheOwnNames_AreARenameOfThePlaceholders(string placeholders, string own)
        {
            SqlEquivalence.Canonical(own, out int unplaced, out string first);
            unplaced.Should().Be(0, first);
            SqlEquivalence.Equivalent(placeholders, own).Should().BeTrue($"{SqlEquivalence.Canonical(placeholders)}\n{SqlEquivalence.Canonical(own)}");
            SqlEquivalence.Equivalent(own, placeholders).Should().BeTrue();
        }

        [Theory]
        // two sources against one
        [InlineData("SELECT {__ef_entity1}.a, {__ef_entity1}.b FROM t", "SELECT entity0.a, entity1.b FROM t")]
        // two values against one
        [InlineData("SELECT a FROM t WHERE a = @{__ef_leq1} AND b = @{__ef_leq2}", "SELECT a FROM t WHERE a = @leq0 AND b = @leq0")]
        // a name a caller chose is compared as it is
        [InlineData("SELECT myentity0.a FROM t AS myentity0", "SELECT myentity1.a FROM t AS myentity1")]
        [InlineData("SELECT a FROM t WHERE a = @leq0x", "SELECT a FROM t WHERE a = @leq1x")]
        [InlineData("SELECT a FROM t WHERE a = @auto0", "SELECT a FROM t WHERE a = @auto1")]
        // a generated value against a caller's one
        [InlineData("SELECT a FROM t WHERE a = @x", "SELECT a FROM t WHERE a = @qmp0")]
        public void NotARename(string a, string b)
        {
            SqlEquivalence.Equivalent(a, b).Should().BeFalse($"{SqlEquivalence.Canonical(a)}\n{SqlEquivalence.Canonical(b)}");
            SqlEquivalence.Equivalent(b, a).Should().BeFalse();
        }

        [Fact]
        public void TheCorpusNormalForm_IsTheSame()
        {
            const string placeholders = "SELECT {__ef_entity3}.a AS {__ef_entity3}_a FROM t AS {__ef_entity3} WHERE {__ef_entity3}.a = @{__ef_auto4}_1 AND b = @{__ef_qmp2}";
            const string own = "SELECT entity0.a AS entity0_a FROM t AS entity0 WHERE entity0.a = @auto0_1 AND b = @qmp0";

            string before = CorpusDiff.Normalize(placeholders, new CorpusDiff.PlaceholderMap(CorpusDiff.GeneratedParameters(placeholders)));
            string after = CorpusDiff.Normalize(own, new CorpusDiff.PlaceholderMap(CorpusDiff.GeneratedParameters(own)));

            after.Should().Be(before);
            after.Should().Be("SELECT <ENTITY0>.A AS <ENTITY0>_A FROM T AS <ENTITY0> WHERE <ENTITY0>.A = @<GP0> AND B = @<GP1>");
        }

        [Fact]
        public void TheCorpusDiff_OfARename_IsEmpty()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ef-own-names-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string baseline = Path.Combine(folder, "baseline.jsonl");
                string current = Path.Combine(folder, "current.jsonl");
                string report = Path.Combine(folder, "report.md");
                File.WriteAllLines(baseline, new[]
                {
                    Line("T1", 0, "SELECT {__ef_entity7}.a FROM t AS {__ef_entity7} WHERE {__ef_entity7}.a = @{__ef_leq3}", "{__ef_leq3}"),
                    Line("T1", 1, "WITH {__ef_cte9} AS (SELECT a FROM t) SELECT a FROM {__ef_cte9} WHERE a = @{__ef_auto2}_0", "{__ef_auto2}_0"),
                });
                File.WriteAllLines(current, new[]
                {
                    Line("T1", 0, "SELECT entity0.a FROM t AS entity0 WHERE entity0.a = @leq0", "leq0"),
                    Line("T1", 1, "WITH cte0 AS (SELECT a FROM t) SELECT a FROM cte0 WHERE a = @auto0_0", "auto0_0"),
                });

                CorpusDiff.Run(baseline, current, report, null).Should().Be(0, File.ReadAllText(report));
                File.ReadAllText(report).Should().Contain("- same: 2; changed: 0");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string Line(string test, int n, string sql, string parameter) => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["test"] = test,
            ["connection"] = "sqlite",
            ["n"] = n,
            ["sql"] = sql,
            ["parameters"] = new[] { new Dictionary<string, object> { ["name"] = parameter, ["type"] = "Int32", ["direction"] = "Input", ["isNull"] = false } },
        });
    }
}
