using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel
{
    /// <summary>
    /// The measure of Phase 9 (CLAUDE/QUERY_MODEL/PHASE_9/PHASE_9_PLAN.md §6 item 1): what the phase removes from the
    /// library, counted per file of the library projects and held to the table of the current step, both ways: a step
    /// that removes uses lowers its rows, and nothing comes back. At the gate the table is empty; only what is kept with
    /// its reason (the second table: text that is not SQL, names that only look like the string API) is left.
    /// </summary>
    /// <remarks>
    /// <para>The kinds counted (comments are not counted):</para>
    /// <list type="bullet">
    /// <item><c>node</c>: the transitional text node, <c>SqlTransitionalText</c> and <c>ConditionBuilder.Text</c>.</item>
    /// <item><c>names</c>: the name placeholders, <c>QueryNames</c>, <c>QueryNameResolver</c>, <c>ResolveNames</c>.</item>
    /// <item><c>transitional</c>: every other member named transitional (<c>TransitionalName</c>, <c>TransitionalPrefix</c>,
    /// <c>ITransitionalPrefixTarget</c>, <c>TransitionalSetSubquery</c>, <c>SqlNamingMode.Transitional</c> …).</item>
    /// <item><c>string API</c>: the members of design §11.3 whose name says what they are (<c>GetAlias</c>, <c>Raw</c>,
    /// <c>PropertyOfName</c>, <c>ReferenceName</c>, <c>ParameterList</c>, <c>AddOrderByExpr</c>, <c>AddGroupByExpr</c>,
    /// the update and insert expressions, the raw and parameter-group builders, <c>WhereParamPrefix</c>,
    /// <c>CopyParametersFrom</c>, <c>SuppressScalarProtection</c>, <c>ContainsScalar</c>), declarations and uses alike.
    /// The overloaded ones (<c>AddExpressionToResultset(string…)</c>, the string <c>Parameter</c>, <c>Value</c>,
    /// <c>Query</c> helpers) are checked by the public surface (§6 item 4).</item>
    /// <item><c>text</c>: <c>Replace</c>, <c>Substring</c>, <c>IndexOf</c>, <c>StartsWith</c>, <c>EndsWith</c> on a
    /// string. Per file, the ones on SQL text are in the table of the step, the others in the second table with
    /// the reason.</item>
    /// </list>
    /// </remarks>
    public partial class LibraryTextCountTest
    {
        private static readonly string[] gProjects =
        {
            "Gehtsoft.EF.Db.SqlDb",
            "Gehtsoft.EF.Db.MssqlDb",
            "Gehtsoft.EF.Db.MysqlDb",
            "Gehtsoft.EF.Db.OracleDb",
            "Gehtsoft.EF.Db.PostgresDb",
            "Gehtsoft.EF.Db.SqliteDb",
            "Gehtsoft.EF.Db.SqlDb.OData",
            "Gehtsoft.EF.Db.SqlDb.Sql",
            "Gehtsoft.EF.FTS",
        };

        // "kind|file" -> the uses this step allows. Phase 9 step 0: the census, with the step that removes each row;
        // step 1: the auto-join and the field references are column nodes, Oracle's sequence value a node of its own,
        // the columns of an entity read are named after their source (which reads the source's name until step 3)
        private static readonly Dictionary<string, int> gAllowed = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            // the transitional node: the library's own text (step 1), the string API and the node itself (step 2)
            ["node|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityDiscovery/DynamicPropertiesPlanner.cs"] = 1,
            ["node|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/ConditionEntityQueryBase.cs"] = 1,
            ["node|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/EntityQueryConditionBuilder.cs"] = 3,
            ["node|Gehtsoft.EF.Db.SqlDb/EntityQueries/Linq/ExpressionCompiler.cs"] = 3,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryBuilder/ConditionBuilder.cs"] = 6,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryBuilder/InsertQueryBuilder.cs"] = 1,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryBuilder/SelectQueryBuilder.cs"] = 6,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryBuilder/UpdateQueryBuilder.cs"] = 2,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlGenerator.cs"] = 4,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlRewrites.cs"] = 1,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlCalls.cs"] = 4,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlExpr.cs"] = 1,
            ["node|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlOperators.cs"] = 2,
            // the name placeholders (step 3; the entity read path in step 1)
            ["names|Gehtsoft.EF.Db.OracleDb/OracleQuery.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/ConditionEntityQueryBase.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/SelectEntitiesQueryBase.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQueryBuilder/SelectEntityTreeQueryBuilder.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/QueryBuilder/HierarchicalSelectQueryBuilder.cs"] = 3,
            ["names|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryNames.cs"] = 5,
            ["names|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryWithWhereBuilder.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlWriter.cs"] = 1,
            ["names|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlSources.cs"] = 5,
            ["names|Gehtsoft.EF.Db.SqlDb/SqlQuery.cs"] = 5,
            // the transitional names and options: the text prefix and the MySQL text subquery (step 2), the naming
            // mode and the names of the sources (step 3), the layout of decision 6 renamed
            ["transitional|Gehtsoft.EF.Db.MssqlDb/MssqlSqlGenerator.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.MysqlDb/MysqlSqlGenerator.cs"] = 1,
            ["transitional|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityDiscovery/DynamicPropertiesPlanner.cs"] = 1,
            ["transitional|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/DynamicPropertyLowering.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryBuilder/ConditionBuilder.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryWithWhereBuilder.cs"] = 1,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryBuilder/SelectQueryBuilder.cs"] = 4,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryBuilder/UpdateQueryBuilder.cs"] = 1,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/CompiledCommand.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlGenerator.cs"] = 5,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlRewrites.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlWriter.cs"] = 5,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Model/SqlCloner.cs"] = 2,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlSources.cs"] = 8,
            ["transitional|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlStatements.cs"] = 2,
            // the string API (step 2; the parameter copy and the scalar checks of the builders in step 5)
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/ConditionEntityQueryBase.cs"] = 6,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/EntityOperationPlan.cs"] = 1,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/EntityQueryConditionBuilder.cs"] = 10,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/MultiUpdateEntityQuery.cs"] = 2,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/SelectEntitiesQueryBase.cs"] = 2,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQueryBuilder/EntityQueryWithWhereBuilder.cs"] = 4,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQueryBuilder/ModifyEntityQuery.cs"] = 2,
            ["string API|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQueryBuilder/SelectEntityQueryBuilderBase.cs"] = 2,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/ConditionBuilder.cs"] = 22,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/InsertQueryBuilder.cs"] = 1,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryBuilder.cs"] = 1,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryWithWhereBuilder.cs"] = 8,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/RawSqlQueryBuilder.cs"] = 5,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/SelectQueryBuilder.cs"] = 37,
            ["string API|Gehtsoft.EF.Db.SqlDb/QueryBuilder/UpdateQueryBuilder.cs"] = 5,
            ["string API|Gehtsoft.EF.Db.SqlDb/SqlLanguageSpecifics.cs"] = 3,
            ["string API|Gehtsoft.EF.Db.SqlDb/SqlQuery.cs"] = 3,
            // operations on SQL text: the MySQL text subquery, the text node, the prefix of a text subquery, the
            // update and insert expressions, the parameter group (step 2); the placeholders, the statement kind by
            // "INSERT ", the generator's own short names (step 3); the operator renderer (step 4)
            ["text|Gehtsoft.EF.Db.MysqlDb/MysqlSqlGenerator.cs"] = 2,
            ["text|Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQuery/ConditionEntityQueryBase.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/ConditionBuilder.cs"] = 2,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/InsertQueryBuilder.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/QueryNames.cs"] = 3,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/SelectQueryBuilder.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/UpdateQueryBuilder.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlGenerator.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlWriter.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/SqlLanguageSpecifics.cs"] = 4,
            ["text|Gehtsoft.EF.Db.SqlDb/SqlQuery.cs"] = 1,
        };

        // "kind|file" -> what is counted but stays, with the reason: text operations on text that is not SQL, and
        // names that only look like the string API
        private static readonly Dictionary<string, int> gKept = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            // the protection of GetQuery(string), which stays (design §12)
            ["string API|Gehtsoft.EF.Db.SqlDb/ResiliencyPolicy.cs"] = 1,
            ["string API|Gehtsoft.EF.Db.SqlDb/SqlDbConnection.cs"] = 1,
            // the SQL parser's own name of a table in its code DOM
            ["string API|Gehtsoft.EF.Db.SqlDb.Sql/CodeDom/Statement.cs"] = 3,
            // the server version
            ["text|Gehtsoft.EF.Db.MysqlDb/MysqlConnection.cs"] = 1,
            // a column name of the catalog
            ["text|Gehtsoft.EF.Db.OracleDb/OracleConnection.cs"] = 1,
            // a statement quoted as the string literal of a PL/SQL block
            ["text|Gehtsoft.EF.Db.OracleDb/OracleSqlGenerator.Ddl.cs"] = 1,
            // a JSON path, validated, turned into the PostgreSQL path array
            ["text|Gehtsoft.EF.Db.PostgresDb/PostgresLanguageSpecifics.cs"] = 5,
            // URLs, XML escaping and names of OData
            ["text|Gehtsoft.EF.Db.SqlDb.OData/DocumentBuilder.cs"] = 2,
            ["text|Gehtsoft.EF.Db.SqlDb.OData/Extensions.cs"] = 5,
            ["text|Gehtsoft.EF.Db.SqlDb.OData/ODataProcessor.cs"] = 16,
            ["text|Gehtsoft.EF.Db.SqlDb.OData/ODataToQuery.cs"] = 11,
            // names and the LIKE of the SQL parser's runners, which work on values
            ["text|Gehtsoft.EF.Db.SqlDb.Sql/CodeDom/ImportStatement.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb.Sql/CodeDom/SqlExpressionParser.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb.Sql/StatementRunners.cs"] = 6,
            // index names of the schema
            ["text|Gehtsoft.EF.Db.SqlDb/EntityQueries/CreateEntity/CreateEntityControllerInternal.cs"] = 2,
            // the LINQ functions evaluated in memory
            ["text|Gehtsoft.EF.Db.SqlDb/EntityQueries/Linq/SqlFunctions.cs"] = 4,
            // the prefix of a parameter name
            ["text|Gehtsoft.EF.Db.SqlDb/QueryBuilder/ConditionBuilder.cs"] = 1,
            ["text|Gehtsoft.EF.Db.SqlDb/QueryModel/Generation/SqlWriter.cs"] = 2,
            ["text|Gehtsoft.EF.Db.SqlDb/SqlQuery.cs"] = 1,
            // a string literal quoted
            ["text|Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes/SqlLeaves.cs"] = 1,
            // column names and values of the binders
            ["text|Gehtsoft.EF.Db.SqlDb/SelectQueryResultBinder.cs"] = 2,
            ["text|Gehtsoft.EF.Db.SqlDb/UpdateQueryToTypeBinder.cs"] = 3,
            // the native library path and the LEFT function of SQLite
            ["text|Gehtsoft.EF.Db.SqliteDb/SqliteConnection.cs"] = 2,
        };

        [GeneratedRegex(@"\bSqlTransitionalText\b|\bConditionBuilder\.Text\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Node();

        [GeneratedRegex(@"\bQueryNames\b|\bQueryNameResolver\b|\bResolveNames\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Names();

        [GeneratedRegex(@"\bI?Transitional\w*", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Transitional();

        [GeneratedRegex(@"\bGetAlias\b|\bRaw\s*\(|\bPropertyOfName\b|\bReferenceName\b|\bParameterList\b|\bAddOrderByExpr\b|\bAddGroupByExpr\b|" +
                        @"\bAddUpdateColumnExpression\b|\bAddUpdateColumnByExpression\b|\bSetColumnValueExpressions\b|\bRawSqlQueryBuilder\b|" +
                        @"\bGetRawSqlQueryBuilder\b|\bParameterGroupQueryBuilder\b|\bGetParameterGroupBuilder\b|\bWhereParamPrefix\b|" +
                        @"\bCopyParametersFrom\b|\bSuppressScalarProtection\b|\bContainsScalar\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex StringApi();

        [GeneratedRegex(@"\.(Replace|Substring|IndexOf|StartsWith|EndsWith)\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex TextOperation();

        private static readonly (string Kind, Regex Pattern)[] gKinds =
        {
            ("node", Node()),
            ("names", Names()),
            ("transitional", Transitional()),
            ("string API", StringApi()),
            ("text", TextOperation()),
        };

        private static string SolutionFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            return folder?.FullName ?? throw new InvalidOperationException("The solution folder is not found above the test binaries");
        }

        // The code of a file without its comments: a line comment is cut where "//" stands outside a string literal
        // (an even number of quotes before it), and a block comment is dropped.
        internal static string CodeOf(string text)
        {
            var code = new StringBuilder(text.Length);
            bool block = false;
            foreach (string line in text.Split('\n'))
            {
                string rest = line;
                if (block)
                {
                    int end = rest.IndexOf("*/", StringComparison.Ordinal);
                    if (end < 0)
                        continue;
                    rest = rest.Substring(end + 2);
                    block = false;
                }
                int quotes = 0;
                for (int i = 0; i < rest.Length - 1; i++)
                {
                    if (rest[i] == '"')
                        quotes++;
                    else if (quotes % 2 == 0 && rest[i] == '/' && rest[i + 1] == '/')
                    {
                        rest = rest.Substring(0, i);
                        break;
                    }
                    else if (quotes % 2 == 0 && rest[i] == '/' && rest[i + 1] == '*')
                    {
                        int end = rest.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        if (end < 0)
                        {
                            rest = rest.Substring(0, i);
                            block = true;
                            break;
                        }
                        rest = rest.Substring(0, i) + rest.Substring(end + 2);
                        i--;
                    }
                }
                code.Append(rest).Append('\n');
            }
            return code.ToString();
        }

        internal static Dictionary<string, int> Census(string solution)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string project in gProjects)
            {
                string projectFolder = Path.Combine(solution, project);
                foreach (string file in Directory.EnumerateFiles(projectFolder, "*.cs", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(solution, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                        continue;
                    string code = CodeOf(File.ReadAllText(file));
                    foreach (var (kind, pattern) in gKinds)
                    {
                        int count = pattern.Count(code);
                        if (count > 0)
                            counts[kind + "|" + relative] = count;
                    }
                }
            }
            return counts;
        }

        [Fact]
        public void WhatThePhaseRemoves_IsWithinWhatTheStepAllows()
        {
            var actual = Census(SolutionFolder());

            // what stays is not the step's
            foreach (var (key, count) in gKept)
            {
                actual.TryGetValue(key, out int found);
                found.Should().BeGreaterThanOrEqualTo(count, $"{key} has fewer uses than the ones kept");
                if (found == count)
                    actual.Remove(key);
                else
                    actual[key] = found - count;
            }

            var differences = actual.Keys.Union(gAllowed.Keys, StringComparer.Ordinal)
                .Where(k => actual.GetValueOrDefault(k) != gAllowed.GetValueOrDefault(k))
                .OrderBy(k => k, StringComparer.Ordinal)
                .Select(k => $"[\"{k}\"] = {actual.GetValueOrDefault(k)},    // allowed {gAllowed.GetValueOrDefault(k)}")
                .ToList();
            differences.Should().BeEmpty("the census differs from the table of the step:\n" + string.Join("\n", differences));
        }

        [Theory]
        [InlineData("a.Replace(x); // b.Replace(y)", 1)]
        [InlineData("s.StartsWith(\"http://\") || s.StartsWith(\"https://\")", 2)]
        [InlineData("/// QueryNames.Resolve(text)\nx = 1;", 0)]
        [InlineData("a /* b.Replace(c) */ .Substring(1)", 1)]
        [InlineData("/*\n b.Replace(c)\n*/ d.IndexOf(e)", 1)]
        public void TheComments_AreNotCounted(string text, int operations)
        {
            TextOperation().Count(CodeOf(text)).Should().Be(operations);
        }
    }
}
