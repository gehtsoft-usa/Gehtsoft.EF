using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel
{
    /// <summary>
    /// The measure of Phase 4 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md §6): the entity layer stops composing text for
    /// the low-level builders. The test counts, per file of <c>EntityQueries</c>, the calls of the low-level string API and
    /// holds each file to the number the current step allows. Not counted: <c>Linq/</c> (Phase 6) and the files of the
    /// dynamic properties (Phase 5). At the gate only the public members that forward the caller's own text are left.
    /// </summary>
    public partial class EntityStringApiCountTest
    {
        private static readonly string[] gExcluded =
        {
            "Linq" + Path.DirectorySeparatorChar,
            "DynamicPropertyConditionBuilder.cs",
            "DynamicPropertyProjection.cs",
            "DynamicPropertiesSaver.cs",
            "MultiDeleteEntityQuery.cs",
            "MultiUpdateEntityQuery.cs",
        };

        // file (relative to EntityQueries) -> the number of calls allowed at this step
        private static readonly Dictionary<string, int> gAllowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine("EntityQuery", "ConditionEntityQueryBase.cs")] = 6,     // step 4: the one embedding routine copies the parameters bound by name (until Phase 5)
            [Path.Combine("EntityQuery", "EntityQueryConditionBuilder.cs")] = 10,
            [Path.Combine("EntityQuery", "SelectEntitiesQueryBase.cs")] = 9,
            [Path.Combine("EntityQueryBuilder", "EntityConditionBuilder.cs")] = 16,
            [Path.Combine("EntityQueryBuilder", "EntityQueryWithWhereBuilder.cs")] = 3,
            [Path.Combine("EntityQueryBuilder", "ModifyEntityQuery.cs")] = 1,
            [Path.Combine("EntityQueryBuilder", "SelectEntityQueryBuilderBase.cs")] = 3,
        };

        [GeneratedRegex(@"\bGetAlias\s*\(|(?<![\w.])Raw\s*\(|\.Raw\s*\(|\.Add\s*\(\s*(LogOp\.\w+|logOp)\s*,|\bAddExpressionToResultset\s*\(|" +
                        @"\bAddOrderByExpr\s*\(|\bAddGroupByExpr\s*\(|\bPropertyName\s*\(|\bParameterName\s*\(|\bParameterList\s*\(|" +
                        @"\bAddUpdateColumnExpression\s*\(|\bAddUpdateColumnByExpression\s*\(|\bCopyParametersFrom\s*\(|\bNextParam\b|\bWhereParamPrefix\b",
                        RegexOptions.CultureInvariant, 1000)]
        private static partial Regex StringApi();

        [GeneratedRegex(@"^\s*(public|internal|protected|private)\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Declaration();

        [GeneratedRegex(@"(\w+)\s*(<[^>]*>)?\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex FirstCall();

        private static string EntityQueriesFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Db.SqlDb", "EntityQueries");
        }

        internal static int CountInLine(string line)
        {
            string code = line.Split(new[] { "//" }, StringSplitOptions.None)[0];
            int count = 0;
            foreach (Match m in StringApi().Matches(code))
            {
                // the name of a member being declared is not a call
                if (Declaration().IsMatch(code))
                {
                    var name = FirstCall().Match(code);
                    int position = m.Index + (code[m.Index] == '.' ? 1 : 0);
                    if (name.Success && position >= name.Groups[1].Index && position <= name.Groups[1].Index + name.Groups[1].Length)
                        continue;
                }
                count++;
            }
            return count;
        }

        private static Dictionary<string, int> Counts()
        {
            string root = EntityQueriesFolder();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length + 1);
                if (gExcluded.Any(e => relative.Contains(e)))
                    continue;
                int count = File.ReadLines(file).Sum(CountInLine);
                if (count > 0)
                    counts[relative] = count;
            }
            return counts;
        }

        [Fact]
        public void UsesOfTheStringApi_InTheEntityLayer_AreWithinWhatTheStepAllows()
        {
            foreach (var (file, count) in Counts())
            {
                gAllowed.TryGetValue(file, out int allowed);
                count.Should().BeLessThanOrEqualTo(allowed, $"{file} calls the low-level string API {count} times");
            }
        }

        [Theory]
        [InlineData("            return Raw(raw, columnType);", 1)]
        [InlineData("        public virtual string PropertyName(string propertyPath) => BaseWhere.PropertyName(propertyPath);", 1)]
        [InlineData("        internal SingleEntityQueryConditionBuilder Raw(string raw, DbType? type = null)", 0)]
        [InlineData("            string p = Builder.BaseQuery.NextParam; // NextParam", 1)]
        [InlineData("            query.Where.Property(\"a\").Eq().Value(1);", 0)]
        public void TheCounter_CountsCallsNotDeclarations(string line, int expected)
        {
            CountInLine(line).Should().Be(expected);
        }
    }
}
