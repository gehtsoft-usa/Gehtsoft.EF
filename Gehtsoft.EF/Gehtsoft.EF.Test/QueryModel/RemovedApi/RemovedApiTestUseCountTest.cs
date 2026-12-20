using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.RemovedApi
{
    /// <summary>
    /// The measure of Phase 8 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md §6 item 1): no test uses the API Phase 9 removes,
    /// apart from the tests NG approved to be deleted with it (D) or to move with Phase 9 step 1 (D9) or step 3 (R9). The
    /// test finds the uses (<see cref="RemovedApiScanner"/>) and holds them to <c>RemovedApiUses.txt</c>, a row per file,
    /// member of the test and member of §11.3, with the number of occurrences and a status: <c>move</c> (moves in this
    /// phase, plan §5), <c>D</c>, <c>D9</c>, <c>R9</c>, or <c>kept</c> (a member that stays and shares the form, by
    /// the obsolete-tagged build of the inventory). Both ways: a use not in the table fails, and so does a row the
    /// source no longer has, so each step of the phase removes its rows. At the gate no row is <c>move</c>.
    /// With <c>EF_REMOVED_API_TABLE=record</c> the test writes the table from the source, keeping the status of the
    /// rows it had and marking the others <c>new</c>.
    /// </summary>
    public class RemovedApiTestUseCountTest
    {
        private const string TableFile = "Gehtsoft.EF.Test/QueryModel/RemovedApi/RemovedApiUses.txt";
        private const string RecordVariable = "EF_REMOVED_API_TABLE";
        private static readonly string[] gStatuses = { "move", "D", "D9", "R9", "kept" };

        private readonly ITestOutputHelper mOutput;

        public RemovedApiTestUseCountTest(ITestOutputHelper output)
        {
            mOutput = output;
        }

        private sealed record Row(string Status, string Path, string Member, string Key, int Count);

        private static List<Row> ReadTable(string file)
        {
            var rows = new List<Row>();
            foreach (string line in File.ReadLines(file))
            {
                string text = line.Trim();
                if (text.Length == 0 || text.StartsWith('#'))
                    continue;
                string[] cells = text.Split('|').Select(c => c.Trim()).ToArray();
                if (cells.Length != 5 || !int.TryParse(cells[4], out int count))
                    throw new InvalidOperationException($"A row of {TableFile} is not 'status | path | member | key | count': {text}");
                rows.Add(new Row(cells[0], cells[1], cells[2], cells[3], count));
            }
            return rows;
        }

        private static void WriteTable(string file, IReadOnlyDictionary<(string Path, string Member, string Key), int> uses, IReadOnlyList<Row> old)
        {
            var status = old.GroupBy(r => (r.Path, r.Member, r.Key)).ToDictionary(g => g.Key, g => g.First().Status);
            var text = new StringBuilder();
            text.Append("# The uses of the members Phase 9 removes, in the tests (RemovedApiTestUseCountTest).\n")
                .Append("# status | file | member of the test | member of DESIGN.md §11.3 | occurrences\n")
                .Append("# status: move (Phase 8, plan §5), D (deleted with the member in Phase 9), D9 / R9 (moves in Phase 9 step 1 / 3),\n")
                .Append("# kept (not a removed member: a member that stays shares the form).\n");
            foreach (var use in uses.OrderBy(u => u.Key.Path, StringComparer.Ordinal).ThenBy(u => u.Key.Member, StringComparer.Ordinal).ThenBy(u => u.Key.Key, StringComparer.Ordinal))
            {
                string s = status.TryGetValue(use.Key, out string v) ? v : "new";
                text.Append($"{s} | {use.Key.Path} | {use.Key.Member} | {use.Key.Key} | {use.Value}\n");
            }
            File.WriteAllText(file, text.ToString(), new UTF8Encoding(false));
        }

        [Fact]
        public void TheUsesOfTheRemovedApi_InTheTests_AreThoseTheTableHolds()
        {
            string solution = RemovedApiScanner.SolutionFolder();
            string file = Path.Combine(solution, TableFile);
            var uses = RemovedApiScanner.Scan(solution);
            var rows = File.Exists(file) ? ReadTable(file) : new List<Row>();

            if (Environment.GetEnvironmentVariable(RecordVariable) == "record")
            {
                WriteTable(file, uses, rows);
                rows = ReadTable(file);
            }

            rows.Select(r => r.Status).Should().OnlyContain(s => gStatuses.Contains(s), "every row has a status of the plan");
            rows.GroupBy(r => (r.Path, r.Member, r.Key)).Should().OnlyContain(g => g.Count() == 1, "a use has one row");

            var table = rows.ToDictionary(r => (r.Path, r.Member, r.Key), r => r.Count);
            var differences = new List<string>();
            foreach (var use in uses)
            {
                table.TryGetValue(use.Key, out int expected);
                if (use.Value != expected)
                    differences.Add($"{use.Key.Path} | {use.Key.Member} | {use.Key.Key}: {use.Value} in the source, {expected} in the table");
            }
            foreach (var row in rows.Where(r => !uses.ContainsKey((r.Path, r.Member, r.Key))))
                differences.Add($"{row.Path} | {row.Member} | {row.Key}: 0 in the source, {row.Count} in the table");

            foreach (var status in gStatuses)
            {
                var of = rows.Where(r => r.Status == status).ToList();
                mOutput.WriteLine($"{status}: {of.Sum(r => r.Count)} uses in {of.Select(r => (r.Path, r.Member)).Distinct().Count()} members of {of.Select(r => r.Path).Distinct().Count()} files");
            }

            differences.Should().BeEmpty("the table holds the uses as they are; a step that moves a test removes its rows");
        }

        [Theory]
        [InlineData("var a = query.Entities[0].Alias;", "Alias")]
        [InlineData("var a = query.GetReference(nameof(A.B))\n    .Alias;", "Alias")]
        [InlineData("builder.GetAlias(table[0], null);", "GetAlias")]
        [InlineData("m.Setup(x => x.GetAlias(It.IsAny<ColumnInfo>(), null));", "GetAlias")]
        [InlineData("query.Where.Add().Raw($\"{alias1}.a\")\n    .Raw(\"b\");", "Raw")]
        [InlineData("builder.Add(LogOp.And | LogOp.Not, \"TRUE\");", "Add(LogOp, text)")]
        [InlineData("builder.Add(\"a\", CmpOp.Gt, \"b\");", "Add(text, CmpOp, text)")]
        [InlineData("builder.Add(hasLeft ? \"1\" : null, op, builder.Query(select));", "Add(text, CmpOp, text)")]
        [InlineData("builder.Add(hasLeft ? \"1\" : null, op, builder.Query(select));", "Query(builder) as text")]
        [InlineData("string text = outer.Where.Query(inner);", "Query(builder) as text")]
        [InlineData("builder.Where.Property(c).Eq().Value(\"a\");", "Value(string)")]
        [InlineData("query.SelectBuilder.ResultColumn(0)\n    .Expression.Should().Be(\"x\");", "ResultsetItem.Expression")]
        [InlineData("builder.Resultset[1].Expression.Should().Be(\"x\");", "ResultsetItem.Expression")]
        [InlineData("var j = pivot.AddTable(source.QueryTableDescriptor, false);", "AddTable(QueryTableDescriptor)")]
        [InlineData("string e = QueryNames.Placeholder(\"entity\");", "QueryNames")]
        [InlineData("var r = new QueryNameResolver();", "QueryNameResolver")]
        [InlineData("ls.GetSqlFunction(SqlFunctionId.Left, new[] { r.Alias, \"2\" })", "Renderer")]
        [InlineData("public override string GeometryFunction(GeometryFunctionRequest r) => null;", "Renderer override")]
        [InlineData("query.AddExpressionToResultset($\"YEAR({r.Alias})\", DbType.Int32, \"y\");", "AddExpressionToResultset")]
        [InlineData("query.AddExpressionToResultset($\"YEAR({r.Alias})\", DbType.Int32, \"y\");", "Alias")]
        [InlineData("update.AddUpdateColumnExpression(c, \"x\");", "AddUpdateColumnExpression")]
        public void ThePatterns_FindTheFormsTheTestsWrite(string code, string key)
        {
            RemovedApiScanner.Uses("class T { void M() { " + code + " } }").Should().Contain(("M", key));
        }

        [Theory]
        [InlineData("var a = select.Table(0).TableAlias().Value;")]
        [InlineData("new DummyDbDataReaderColumn(query.ResultColumn(0).Alias, query.ResultColumn(0).DbType);")]
        [InlineData("query.SelectBuilder.ResultColumn(0)\n    .Alias.Should().Be(\"v1\");")]
        [InlineData("r.Should().Be(query.GetReference(nameof(A.B)).Expression);")]
        [InlineData("builder.Where.Expression(SqlExpressions.Eq(SqlExpressions.Number(1), SqlExpressions.Number(1)));")]
        [InlineData("builder.Where.Property(c).Eq().Value(\"a\", DbType.String);")]
        [InlineData("builder.Where.Property(c).Eq().Expression(SqlExpressions.Value(\"a\"));")]
        [InlineData("var sb = query.Where.Add();\nsb.Query(subquery);")]
        [InlineData("query.Where.Property(\"A\").Eq().Query(subquery);")]
        [InlineData("union.AddOrderBy(union.QueryTableDescriptor[\"b\"], SortDir.Desc);")]
        [InlineData("q.AddToResultset(SqlExpressions.Function(SqlFunctionId.Left, r.Expression, SqlExpressions.Number(2)), typeof(string), \"fn\");")]
        [InlineData("p.ParameterName.Should().Be(\"a\");")]
        [InlineData("var e = select.AddTable(totals, TableJoinType.Left);\nselect.AddToResultset(e.Table[\"total\"], e, \"k1\");")]
        [InlineData("q.Where.And().Expression(SqlExpressions.GeometryPredicate(SqlGeoPredicateId.DWithin, q.Column(t[\"shape\"]), SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter(\"area\"), srid: 4326), distance: 2.5));")]
        [InlineData("insert.SetColumnValue(\"shape\", SqlExpressions.Geometry(SqlGeoFunctionId.FromWkb, SqlExpressions.Parameter(\"shape\"), srid: 9999));")]
        [InlineData("// builder.Raw(\"TRUE\") and Entities[0].Alias in a comment")]
        [InlineData("string s = \"builder.Raw(x) .Alias QueryNames.Resolve\";")]
        public void ThePatterns_DoNotFindTheReplacementsOrWhatStays(string code)
        {
            RemovedApiScanner.Uses("class T { void M() { " + code + " } }").Should().BeEmpty();
        }

        [Fact]
        public void TheBlanker_KeepsTheCodeOfAnInterpolation_AndBlanksItsText()
        {
            const string source = "x = $\"{a.Alias}.{{b}} \\\"q\\\" {(c ? \"d\" : '}')}\"; // .Raw(\n/* .Raw( */ y = @\"\"\"z\"\"\";";
            string code = RemovedApiScanner.Blank(source);
            code.Should().Contain("a.Alias").And.Contain("c ?").And.NotContain("Raw").And.NotContain("b").And.NotContain("z").And.NotContain("q");
            code.Length.Should().Be(source.Length, "the positions stay");
            code.Count(c => c == '\n').Should().Be(1, "the lines stay");
        }

        [Fact]
        public void TheUses_AreGivenToTheMemberTheyAreIn()
        {
            const string source = @"
namespace N
{
    public class T
    {
        private readonly string mText = new Q().Entities[0].Alias;

        public T(Mock<I> m)
        {
            m.Setup(x => x.GetAlias(null, null));
        }

        [Theory]
        [InlineData(""{"", 1)]
        public void Test1<X>(string a, int b) where X : class
        {
            Action act = () => { builder.Raw(a); };
        }

        private void Helper(ConditionBuilder builder) => builder.Add(LogOp.And, ""TRUE"");

        public string Text => builder.Resultset[0].Expression;
    }
}";
            RemovedApiScanner.Uses(source).Should().BeEquivalentTo(new[]
            {
                ("mText", "Alias"),
                ("T", "GetAlias"),
                ("Test1", "Raw"),
                ("Helper", "Add(LogOp, text)"),
                ("Text", "ResultsetItem.Expression"),
            });
        }
    }
}
