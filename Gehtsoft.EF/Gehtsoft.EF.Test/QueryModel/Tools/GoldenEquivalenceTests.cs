using System;
using System.IO;
using AwesomeAssertions;
using Gehtsoft.EF.QueryModel.Tools;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Tools
{
    /// <summary>
    /// The <c>equivalent</c> command of the tools (Phase 6 step 1): two text goldens compared block by block; a block
    /// is the same, equivalent or a problem (a different statement, a throw on one side, a block on one side, another
    /// number of texts).
    /// </summary>
    public sealed class GoldenEquivalenceTests : IDisposable
    {
        private readonly string mFolder = Path.Combine(Path.GetTempPath(), "ef-golden-equivalence-" + Guid.NewGuid().ToString("N"));

        public GoldenEquivalenceTests() => Directory.CreateDirectory(mFolder);

        public void Dispose() => Directory.Delete(mFolder, true);

        private string File(string name, string text)
        {
            string path = Path.Combine(mFolder, name);
            System.IO.File.WriteAllText(path, text);
            return path;
        }

        [Fact]
        public void TheSameAndTheEquivalentTexts_PassTheCheck()
        {
            string old = File("old.txt", "### a / standard\nSELECT a FROM t WHERE (a = @p1)\n\n### b / standard\n!throws ArgumentException\n### c / standard\nSELECT c FROM t\nSELECT d FROM t\n");
            string now = File("new.txt", "### a / standard\nSELECT a FROM t WHERE a = @p1\n### b / standard\n!throws ArgumentException\n### c / standard\nSELECT c FROM t\nSELECT d FROM t\n");
            string report = Path.Combine(mFolder, "report.md");

            GoldenEquivalence.Run(old, now, report).Should().Be(0);

            string text = System.IO.File.ReadAllText(report);
            text.Should().Contain("same text: 3; changed and equivalent: 1; problems: 0");
            text.Should().Contain("## Changed and equivalent").And.Contain("### a / standard, text 1").And.NotContain("## Problems");
        }

        [Fact]
        public void EveryKindOfProblem_IsReported()
        {
            string old = File("old.txt",
                "### different / x\nSELECT a FROM t WHERE (a OR b) AND c\n" +
                "### throw / x\n!throws ArgumentException\n" +
                "### count / x\nSELECT a FROM t\n" +
                "### old-only / x\nSELECT a FROM t\n");
            string now = File("new.txt",
                "### different / x\nSELECT a FROM t WHERE a OR b AND c\n" +
                "### throw / x\nSELECT a FROM t\n" +
                "### count / x\nSELECT a FROM t\nSELECT b FROM t\n" +
                "### new-only / x\nSELECT a FROM t\n");
            string report = Path.Combine(mFolder, "report.md");

            GoldenEquivalence.Run(old, now, report).Should().Be(1);

            string text = System.IO.File.ReadAllText(report);
            text.Should().Contain("problems: 5");
            text.Should().Contain("### different / x, text 1: different").And.Contain("canonical before:");
            text.Should().Contain("### throw / x, text 1: a throw on one side");
            text.Should().Contain("### count / x: 1 text(s) before, 2 after");
            text.Should().Contain("### old-only / x: in the old golden only");
            text.Should().Contain("### new-only / x: in the new golden only");
        }

        [Fact]
        public void Blocks_AreReadByTheirHeaders()
        {
            string file = File("g.txt", "ignored before a header\n### a / x\nSELECT 1\n\nSELECT 2\n### b / y\n");

            var blocks = GoldenEquivalence.Blocks(file);

            blocks.Keys.Should().BeEquivalentTo("a / x", "b / y");
            blocks["a / x"].Should().Equal("SELECT 1", "SELECT 2");
            blocks["b / y"].Should().BeEmpty();
        }

        [Fact]
        public void TheValuesOfAText_BelongToItAndAreComparedInPlace()
        {
            string old = File("old.txt",
                "### key / x\nSELECT a FROM t WHERE id = 5\n!error not found\n" +
                "### name / x\nSELECT a FROM t WHERE name IN ('a','b''c')\n" +
                "### other / x\nSELECT a FROM t WHERE id = 5\n");
            string now = File("new.txt",
                "### key / x\nSELECT a FROM t WHERE id = @p1\n  p1 Int32 = 5 (Int32)\n!error not found\n" +
                "### name / x\nSELECT a FROM t WHERE name IN (:p1, :p2)\n  p1 String = 'a'\n  p2 String = 'b'c'\n" +
                "### other / x\nSELECT a FROM t WHERE id = @p1\n  p1 Int32 = 6 (Int32)\n");
            string report = Path.Combine(mFolder, "report.md");

            GoldenEquivalence.Blocks(now)["key / x"].Should().Equal("SELECT a FROM t WHERE id = @p1\n  p1 Int32 = 5 (Int32)", "!error not found");
            GoldenEquivalence.Run(old, now, report).Should().Be(1);

            string text = System.IO.File.ReadAllText(report);
            text.Should().Contain("same text: 1; changed and equivalent: 2; problems: 1");
            text.Should().Contain("### other / x, text 1: different");
        }

        [Theory]
        [InlineData("SELECT a FROM t WHERE b = @p1\n  p1 Int32 = 5 (Int32)", "SELECT a FROM t WHERE b = :p1\n  p1 Int32 = 5 (Int32)", true)]
        [InlineData("SELECT a FROM t WHERE b = 5", "SELECT a FROM t WHERE b = @p1\n  p1 Double = 5 (Double)", true)]
        [InlineData("SELECT a FROM t WHERE b = @p1\n  p1 Int32 = 5 (Int32)", "SELECT a FROM t WHERE b = @p1\n  p1 Double = 5 (Double)", false)]
        [InlineData("SELECT a FROM t WHERE b = @p1\n  p1 String = 'x'", "SELECT a FROM t WHERE b = @p1\n  p1 AnsiString = 'x'", false)]
        [InlineData("SELECT a FROM t WHERE b = @p1 OR c = 5\n  p1 Int32 = 5 (Int32)",
                    "SELECT a FROM t WHERE b = @p1 OR c = @p2\n  p1 Int32 = 5 (Int32)\n  p2 Int32 = 5 (Int32)", true)]
        [InlineData("SELECT a FROM t WHERE b = @p1 OR c = 5\n  p1 Int32 = 5 (Int32)",
                    "SELECT a FROM t WHERE b = @p1 OR c = @p2\n  p1 Double = 5 (Double)\n  p2 Double = 5 (Double)", false)]
        public void AValueBoundOnBothSides_KeepsItsType(string old, string now, bool equivalent)
        {
            (GoldenEquivalence.Compare(old, now) == null).Should().Be(equivalent);
            if (!equivalent)
                GoldenEquivalence.Compare(old, now).Should().Be("a value bound with another type");
        }

        [Theory]
        [InlineData("SELECT a FROM t", "SELECT a FROM t")]
        [InlineData("SELECT a FROM t WHERE b = @p1 AND c = @p2 AND d = @p3\n  p1 Double = 1.5 (Double)\n  p2 Boolean = True (Boolean)\n  p3 String = null",
                    "SELECT a FROM t WHERE b = 1.5 AND c = TRUE AND d = NULL")]
        [InlineData("SELECT a FROM t WHERE b = :p1 AND c = @p10\n  p1 DateTime = 2020-01-02T00:00:00.0000000/Unspecified",
                    "SELECT a FROM t WHERE b = '2020-01-02T00:00:00.0000000/Unspecified' AND c = @p10")]
        public void WithValues_PutsTheValuesInPlaceOfTheParameters(string entry, string expected)
        {
            GoldenEquivalence.WithValues(entry).Should().Be(expected);
        }

        [Fact]
        public void Canonical_PrintsATreeForEveryText()
        {
            string file = File("g.txt", "### a / x\nSELECT a FROM t WHERE (a = 1)\n!throws X\n");
            GoldenEquivalence.Canonical(file).Should().Be(0);
        }
    }
}
