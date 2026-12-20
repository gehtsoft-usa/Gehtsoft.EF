using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// The measure of Phase 7 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md §6 items 1 and 2): the consumers stop writing
    /// SQL text and stop naming and binding values themselves. The test counts, in the SQL parser, OData, FTS, the
    /// instance lock and the generic accessor, the lines that build text (the string API of the builders, a pasted
    /// <c>.Query</c>, the dialect called for text) and the lines that name or bind a value (<c>BindParams.Add</c>, the
    /// counters <c>p_param_p_</c>, <c>const_param_</c>, <c>ftsparam</c>, <c>WhereParamPrefix =</c>, <c>BindTo</c>),
    /// and holds each to the number the current step allows; the gate allows 0.
    /// </summary>
    public partial class ConsumerTextCountTest
    {
        private static readonly Dictionary<string, string> gAreas = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sql"] = "Gehtsoft.EF.Db.SqlDb.Sql",
            ["odata"] = "Gehtsoft.EF.Db.SqlDb.OData",
            ["fts"] = "Gehtsoft.EF.FTS",
            ["lock"] = Path.Combine("Gehtsoft.EF.Db.SqlDb", "InstanceLock"),
            ["accessor"] = Path.Combine("Gehtsoft.EF.Db.SqlDb", "EntityGenericAccessor"),
        };

        // area -> the number of lines allowed at this step. Step 0: text sql 24 (StatementRunners 16, SelectRunner 5,
        // UpdateRunner 2, DeleteRunner 1), odata 19 (ODataToQuery 12, ODataProcessor 7), fts 5, lock 5, accessor 0;
        // values sql 6, odata 12, fts 4, accessor 1. Step 1: the instance lock and the accessor 0. Step 2: FTS 0.
        // Step 3: OData 0. Step 4: the SQL parser 0.
        private static readonly Dictionary<string, int> gAllowedText = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["sql"] = 0,
            ["odata"] = 0,
            ["fts"] = 0,
            ["lock"] = 0,
            ["accessor"] = 0,
        };

        private static readonly Dictionary<string, int> gAllowedValues = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["sql"] = 0,
            ["odata"] = 0,
            ["fts"] = 0,
            ["lock"] = 0,
            ["accessor"] = 0,
        };

        [GeneratedRegex(@"\.(Where|On|Having)\.Add\s*\(\s*LogOp\.|\bRaw\s*\(|\.PropertyName\s*\(|\.ParameterName\s*\(|(?<!string )\bGetAlias\s*\(|\b(AddExpressionToResultset|AddOrderByExpr|AddGroupByExpr|AddUpdateColumnExpression|ResetResultset)\s*\(|\{[\w.]+\.Query\}|\b(GetOp|GetLogOp|GetSqlFunction|GetAggFn)\s*\(|\bParameterInQueryPrefix\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Text();

        [GeneratedRegex(@"BindParams\.Add\s*\(|p_param_p_|const_param_|ftsparam|WhereParamPrefix\s*=|\bBindTo\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Values();

        private static string SolutionFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return folder.FullName;
        }

        private static (Dictionary<string, int> Text, Dictionary<string, int> Values) Counts()
        {
            var text = gAreas.Keys.ToDictionary(k => k, _ => 0, StringComparer.Ordinal);
            var values = gAreas.Keys.ToDictionary(k => k, _ => 0, StringComparer.Ordinal);
            string solution = SolutionFolder();
            foreach (var (area, path) in gAreas)
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(solution, path), "*.cs", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(solution, file).Replace('\\', '/');
                    if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
                        continue;
                    foreach (string line in File.ReadLines(file))
                    {
                        string code = line.Split(new[] { "//" }, StringSplitOptions.None)[0];
                        if (Text().IsMatch(code))
                            text[area]++;
                        if (Values().IsMatch(code))
                            values[area]++;
                    }
                }
            }
            return (text, values);
        }

        [Fact]
        public void TheTextTheConsumersWrite_IsWithinWhatTheStepAllows()
        {
            var (text, values) = Counts();
            foreach (var (area, allowed) in gAllowedText)
                text[area].Should().BeLessThanOrEqualTo(allowed, $"{area} has {text[area]} lines of text");
            foreach (var (area, allowed) in gAllowedValues)
                values[area].Should().BeLessThanOrEqualTo(allowed, $"{area} has {values[area]} lines that name or bind a value");
        }
    }
}
