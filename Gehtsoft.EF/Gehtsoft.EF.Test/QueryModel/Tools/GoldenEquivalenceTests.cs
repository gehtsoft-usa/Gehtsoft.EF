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
        public void Canonical_PrintsATreeForEveryText()
        {
            string file = File("g.txt", "### a / x\nSELECT a FROM t WHERE (a = 1)\n!throws X\n");
            GoldenEquivalence.Canonical(file).Should().Be(0);
        }
    }
}
