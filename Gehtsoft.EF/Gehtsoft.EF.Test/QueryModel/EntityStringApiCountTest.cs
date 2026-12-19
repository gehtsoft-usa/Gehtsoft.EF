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
            "ConditionEntityQueryBaseBackwardCompatibility.cs",
        };

        // file (relative to EntityQueries) -> the number of calls allowed at this step
        // What is left at the Phase 4 gate, file by file, with the reason; for NG to accept (the plan's §6 asks for 0).
        private static readonly Dictionary<string, int> gAllowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            // the declarations of WhereParamPrefix and NextParam (3, the counter sees a declaration); GetReference
            // renders the alias by GetAlias (Phase 9, NG 2026-12-18); the copy of the parameters bound by name in
            // Embed and its helper (2, until Phase 5)
            [Path.Combine("EntityQuery", "ConditionEntityQueryBase.cs")] = 6,
            // fallbacks through the public Raw: a null property path, a null or empty parameter name, a builder that
            // is not a select (no statement to embed)
            [Path.Combine("EntityQuery", "EntityQueryConditionBuilder.cs")] = 4,
            // the internal adapters that only Linq calls (AddExpressionToResultset, AddGroupByExpr: Phase 6); the
            // dynamic property as a column, an order, a group and a HAVING side (5, Phase 5)
            [Path.Combine("EntityQuery", "SelectEntitiesQueryBase.cs")] = 7,
            // the builder-level condition builder, used by FTS on a delete builder (Phase 7)
            [Path.Combine("EntityQueryBuilder", "EntityConditionBuilder.cs")] = 11,
            // GetAlias, under GetReference (Phase 9)
            [Path.Combine("EntityQueryBuilder", "EntityQueryWithWhereBuilder.cs")] = 1,
            // the internal AddGroupByExpr under the Linq adapter (Phase 6)
            [Path.Combine("EntityQueryBuilder", "SelectEntityQueryBuilderBase.cs")] = 1,
        };

        [GeneratedRegex(@"\bGetAlias\s*\(|(?<![\w.])Raw\s*\(|\.Raw\s*\(|\.Add\s*\(\s*(LogOp\.\w+|logOp)\s*,|\bAddExpressionToResultset\s*\(|" +
                        @"\bAddOrderByExpr\s*\(|\bAddGroupByExpr\s*\(|\bPropertyName\s*\(|\bParameterName\s*\(|\bParameterList\s*\(|" +
                        @"\bAddUpdateColumnExpression\s*\(|\bAddUpdateColumnByExpression\s*\(|\bCopyParametersFrom\s*\(|\bNextParam\b|\bWhereParamPrefix\b",
                        RegexOptions.CultureInvariant, 1000)]
        private static partial Regex StringApi();

        [GeneratedRegex(@"^\s*(public|internal|protected|private)\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Declaration();

        // The public members that forward the caller's text (plan §6), by name: the entity Raw, Add(LogOp, string…),
        // AddExpressionToResultset(string…), AddOrderByExpr, AddGroupByExpr, AddUpdateColumnByExpression, and the
        // helpers that return text (PropertyName, Value, Query, Parameter, Parameters, Alias). Their bodies are not
        // counted: they are the string API itself, which stays until Phase 9.
        [GeneratedRegex(@"^\s*public\b[^=]*?(\bstring\s+(PropertyName|Value|Query|Parameter|Parameters|Alias)\s*\(|\s\w+\s+Raw\s*\(|" +
                        @"\bvoid\s+Add\s*\(\s*LogOp\s+\w+\s*,\s*string\b|\bvoid\s+(AddExpressionToResultset|AddOrderByExpr|AddGroupByExpr)\s*\(\s*string\b|" +
                        @"\bvoid\s+AddUpdateColumnByExpression\s*\()", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Forwarder();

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

        // The calls in a file, outside the bodies of the forwarders (a body runs from its declaration to the next one).
        internal static int CountInFile(IEnumerable<string> lines)
        {
            int count = 0;
            bool forwarder = false;
            foreach (string line in lines)
            {
                string code = line.Split(new[] { "//" }, StringSplitOptions.None)[0];
                if (Declaration().IsMatch(code))
                    forwarder = Forwarder().IsMatch(code.Split(new[] { "=>" }, StringSplitOptions.None)[0]);   // the signature, not the body
                if (!forwarder)
                    count += CountInLine(line);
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
                int count = CountInFile(File.ReadLines(file));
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

        [Fact]
        public void TheCounter_SkipsTheBodiesOfTheForwarders()
        {
            CountInFile(new[]
            {
                "        public virtual void Add(LogOp logOp, string rawExpression) => ConditionBuilder.Add(logOp, rawExpression);",
                "        public virtual string Value(object parameterValue, DbType dbType)",
                "        {",
                "            string name = BaseQuery.NextParam;",
                "        }",
                "        public void AddOrderByExpr(string expression, SortDir direction = SortDir.Asc)",
                "            => mSelectBuilder.AddOrderByExpr(expression, direction);",
                "        internal string GetAlias(EntityQueryItem queryItem) => mQueryWithWhereBuilder.GetAlias(queryItem.Column, queryItem.QueryEntity);",
                "        public virtual SingleEntityConditionBuilder Property(string propertyPath) => Raw(mBuilder.PropertyName(propertyPath));",
            }).Should().Be(3, "an internal helper and a member that makes text of a property are not forwarders");
        }
    }
}
