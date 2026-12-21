using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gehtsoft.EF.Test.QueryModel.RemovedApi
{
    /// <summary>
    /// Finds, in the source of the test projects, the uses of the members Phase 9 removes (CLAUDE/QUERY_MODEL/DESIGN.md
    /// §11.3) and the member of the test each use is in. A text search, not a compiler: comments and the text of string
    /// literals are blanked first (the code of an interpolation stays), a use is an occurrence (a chain written over
    /// several lines counts each member in it), and where a name is shared with a member that stays the pattern takes only
    /// the forms the tests write (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md §6 item 4, a build with the members tagged
    /// obsolete, is the check by the compiler).
    /// </summary>
    internal static partial class RemovedApiScanner
    {
        public static readonly string[] Projects = { "Gehtsoft.EF.Test", "Gehtsoft.EF.Db.SqlDb.Sql.Test", "Gehtsoft.EF.Benchmark" };

        // Not scanned: the counter itself; the MongoDB tests, whose builders are not the SQL builders of §11.3 (their
        // Add(string, CmpOp, …) and Value(…) share the names; the obsolete-tagged build of the inventory found no use there).
        private static readonly string[] gExcludedFolders = { "QueryModel/RemovedApi/", "/Mongo/" };

        private const string RendererNames = "GetSqlFunction|JsonExtract|GeometryFunction|GeometryPredicate|GeometryColumnDDL|FormatValue|" +
                                             "ParameterInQueryPrefix|TableAliasInSelect|GetOp|GetLogOp|CloseLogOp|GetAggFn|PreBlock|PostBlock|" +
                                             "PreQueryInBlock|PostQueryInBlock|StatementTerminator|TerminateWithSemicolon|" +
                                             "SelectRequiresLimitWhenOffsetIsSet";

        private const string NotAFactory = @"(?<!\bSqlExpressions\s*)";

        private const string NotTheGenerator = @"(?<!\b(Generator|base)\s*)";

        private static readonly string[] gUniqueNames =
        {
            "AddExpressionToResultset", "AddOrderByExpr", "AddGroupByExpr", "AddUpdateColumnExpression", "AddUpdateColumnByExpression",
            "SetColumnValueExpressions", "RawSqlQueryBuilder", "GetRawSqlQueryBuilder", "ParameterGroupQueryBuilder", "GetParameterGroupBuilder",
            "QueryNameResolver", "ResolveNames", "WhereParamPrefix", "CopyParametersFrom", "SuppressScalarProtection",
            "MssqlTableDdlBuilder", "TableDdlBuilder",
        };

        private static readonly string[] gTextHelpers = { "PropertyName", "PropertyOfName", "ReferenceName", "ParameterName", "ParameterList" };

        /// <summary>The member of §11.3 (or the form of it) -> the pattern of a use, over the blanked text.</summary>
        public static readonly IReadOnlyList<(string Key, Regex Pattern)> Patterns = BuildPatterns();

        private static List<(string, Regex)> BuildPatterns()
        {
            var patterns = new List<(string, string)>
            {
                ("GetAlias", @"\.\s*GetAlias\s*\("),
                // QueryBuilderEntity.Alias, InQueryName.Alias, IInQueryFieldReference.Alias, EntityQueryWithWhereBuilder.Alias(…);
                // not the alias of a column of the result, which stays
                ("Alias", @"(?<!\bResultColumn\s*\([^()]*\)\s*)\??\.\s*Alias\b"),
                ("Raw", @"\.\s*Raw\s*\("),
                // Add(LogOp, string) with the text written in place
                ("Add(LogOp, text)", @"\.\s*Add\s*\(\s*\(?\s*LogOp\b[^,;]*,\s*\$?@?"""),
                // Add(string left, CmpOp, string right) with the left side written in place (or null)
                ("Add(text, CmpOp, text)", @"\.\s*Add\s*\(\s*(\$?@?""[^""]*""|null|[^,;()]*\?\s*""[^""]*""\s*:\s*null)\s*,\s*[\w.]+\s*,"),
                // the low-level Value(string) extension; the entity Value(object) with a string shares the form (rows of
                // status "kept" in the table)
                ("Value(string)", NotAFactory + @"\.\s*Value\s*\(\s*\$?@?""[^""]*""\s*\)"),
                // the Query(builder) that returns the text of a subquery: used as a value (after =, a comma or a
                // parenthesis), where the verb Query(builder) of a single condition is a statement or a link of a chain
                ("Query(builder) as text", @"(?<=[=,(]\s*[\w.]+?)\.\s*Query\s*\("),
                ("ResultsetItem.Expression", @"(\bResultColumn\s*\([^()]*\)|\bResultset\s*\[[^\]]*\])\s*\.\s*Expression\b"),
                // decision 5 b of the plan: QueryTableDescriptor stays as a description of the columns; a select used as a
                // source by its descriptor goes (AddTable(AQueryBuilder, …))
                ("AddTable(QueryTableDescriptor)", @"\bAddTable\s*\(\s*[\w.]+\s*\.\s*QueryTableDescriptor\b"),
                ("QueryNames", @"\bQueryNames\s*\."),
                // a renderer of the language specifics; the same member of the generator (§9.5, Phase 9 step 4), reached
                // as Generator.X or overridden internally in a generator, is not one
                ("Renderer", NotAFactory + NotTheGenerator + @"\.\s*(" + RendererNames + @")\b"),
                ("Renderer override", @"\bpublic\s+override\s+[^;{=()]*?\b(" + RendererNames + @")\s*\("),
            };
            foreach (string name in gUniqueNames)
                patterns.Add((name, @"\b" + name + @"\b"));
            // the text helpers of the condition builders are methods; ParameterName is also a property of DbParameter
            foreach (string name in gTextHelpers)
                patterns.Add((name, @"\.\s*" + name + @"\s*\("));
            return patterns.Select(p => (p.Item1, new Regex(p.Item2, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5)))).ToList();
        }

        public static string SolutionFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return folder.FullName;
        }

        /// <summary>(file relative to the solution, member of the test, key) -> occurrences.</summary>
        public static Dictionary<(string Path, string Member, string Key), int> Scan(string solutionFolder)
        {
            var result = new Dictionary<(string, string, string), int>();
            foreach (string project in Projects)
            {
                string folder = Path.Combine(solutionFolder, project);
                foreach (string file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(solutionFolder, file).Replace('\\', '/');
                    if (relative.Contains("/obj/") || relative.Contains("/bin/") || gExcludedFolders.Any(e => relative.Contains(e)))
                        continue;
                    foreach (var (member, key) in Uses(File.ReadAllText(file)))
                    {
                        var k = (relative, member, key);
                        result[k] = result.TryGetValue(k, out int n) ? n + 1 : 1;
                    }
                }
            }
            return result;
        }

        /// <summary>The uses in one source: (member they are in, key), one per occurrence.</summary>
        public static IEnumerable<(string Member, string Key)> Uses(string source)
        {
            string code = Blank(source.Replace("\r\n", "\n"));
            var members = Members(code);
            foreach (var (key, pattern) in Patterns)
            {
                foreach (Match m in pattern.Matches(code))
                {
                    string owner = "(type)";
                    foreach (var (start, end, name) in members)
                    {
                        if (start <= m.Index && m.Index < end)
                            owner = name;
                    }
                    yield return (owner, key);
                }
            }
        }

        /// <summary>
        /// Comments and the text of literals become spaces (line breaks kept); the code inside the holes of an
        /// interpolated string stays, its braces become spaces.
        /// </summary>
        public static string Blank(string s)
        {
            var b = new StringBuilder(s);
            new Blanker(s, b).Code(0, false);
            return b.ToString();
        }

        private sealed class Blanker
        {
            private readonly string s;
            private readonly StringBuilder b;

            public Blanker(string source, StringBuilder target)
            {
                s = source;
                b = target;
            }

            private void Clear(int from, int to)
            {
                for (int k = from; k < to && k < s.Length; k++)
                {
                    if (s[k] != '\n')
                        b[k] = ' ';
                }
            }

            private bool At(int i, string text) => string.CompareOrdinal(s, i, text, 0, text.Length) == 0;

            // i at the opening quote; returns the index after the closing quote
            private int String(int i, bool verbatim, bool interpolated)
            {
                int j = i + 1;
                while (j < s.Length)
                {
                    char c = s[j];
                    if (interpolated && c == '{')
                    {
                        if (At(j, "{{"))
                        {
                            Clear(j, j + 2);
                            j += 2;
                            continue;
                        }
                        Clear(j, j + 1);
                        j = Code(j + 1, true);
                        continue;
                    }
                    if (c == '"')
                    {
                        if (verbatim && At(j, "\"\""))
                        {
                            Clear(j, j + 2);
                            j += 2;
                            continue;
                        }
                        return j + 1;
                    }
                    if (!verbatim && c == '\\')
                    {
                        Clear(j, j + 2);
                        j += 2;
                        continue;
                    }
                    Clear(j, j + 1);
                    j++;
                }
                return j;
            }

            // code from i; in a hole, up to and after its closing brace
            public int Code(int i, bool hole)
            {
                int depth = 0;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (At(i, "//"))
                    {
                        int e = s.IndexOf('\n', i);
                        e = e < 0 ? s.Length : e;
                        Clear(i, e);
                        i = e;
                    }
                    else if (At(i, "/*"))
                    {
                        int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        e = e < 0 ? s.Length : e + 2;
                        Clear(i, e);
                        i = e;
                    }
                    else if (c == '"')
                        i = String(i, false, false);
                    else if (At(i, "@\""))
                        i = String(i + 1, true, false);
                    else if (At(i, "$\""))
                        i = String(i + 1, false, true);
                    else if (At(i, "$@\"") || At(i, "@$\""))
                        i = String(i + 2, true, true);
                    else if (c == '\'')
                    {
                        int e = i + 1;
                        while (e < s.Length && s[e] != '\'')
                            e += s[e] == '\\' ? 2 : 1;
                        Clear(i + 1, e);
                        i = e + 1;
                    }
                    else
                    {
                        if (hole && c == '{')
                            depth++;
                        else if (hole && c == '}')
                        {
                            if (depth == 0)
                            {
                                Clear(i, i + 1);
                                return i + 1;
                            }
                            depth--;
                        }
                        i++;
                    }
                }
                return i;
            }
        }

        // not the constraint of a generic method (where T : class)
        [GeneratedRegex(@"(?<![:,]\s*)\b(class|struct|record|interface|namespace|enum)\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex TypeKeyword();

        [GeneratedRegex(@"(\w+)\s*(<[^<>]*>)?\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex CalledName();

        [GeneratedRegex(@"\[[^\]]*\]", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Attribute();

        [GeneratedRegex(@"(\w+)\s*(?:=|$)", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex DeclaredName();

        // the declaration before its initializer or expression body: up to the first = outside parentheses
        private static string Declaration(string header)
        {
            int depth = 0;
            for (int i = 0; i < header.Length; i++)
            {
                char c = header[i];
                if (c == '(' || c == '[')
                    depth++;
                else if (c == ')' || c == ']')
                    depth--;
                else if (c == '=' && depth == 0)
                    return header.Substring(0, i);
            }
            return header;
        }

        private static string MemberName(string header)
        {
            string signature = Declaration(Attribute().Replace(header, " "));
            var call = CalledName().Match(signature);
            if (call.Success)
                return call.Groups[1].Value;
            var names = DeclaredName().Matches(signature.Trim());
            return names.Count > 0 ? names[^1].Groups[1].Value : "?";
        }

        private enum Scope
        {
            Type,
            Member,
            Inner,
        }

        /// <summary>The members declared in the types of a blanked source: (start, end, name), a method, a constructor, a property or a field.</summary>
        public static List<(int Start, int End, string Name)> Members(string code)
        {
            var spans = new List<(int, int, string)>();
            var scopes = new Stack<(Scope Kind, string Name, int Start)>();
            int segment = 0;
            int? memberStart = null;
            bool InType() => scopes.Count == 0 || scopes.Peek().Kind == Scope.Type;

            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '{')
                {
                    string header = code.Substring(segment, i - segment);
                    if (InType() && TypeKeyword().IsMatch(header))
                        scopes.Push((Scope.Type, null, i));
                    else if (InType())
                    {
                        int start = memberStart ?? segment;
                        scopes.Push((Scope.Member, MemberName(code.Substring(start, i - start)), start));
                    }
                    else
                        scopes.Push((Scope.Inner, null, i));
                    segment = i + 1;
                }
                else if (c == '}')
                {
                    if (scopes.Count > 0)
                    {
                        var top = scopes.Pop();
                        if (top.Kind == Scope.Member)
                        {
                            spans.Add((top.Start, i + 1, top.Name));
                            memberStart = null;
                        }
                    }
                    segment = i + 1;
                }
                else if (c == ';')
                {
                    if (InType())
                    {
                        int start = memberStart ?? segment;
                        string header = code.Substring(start, i - start).Trim();
                        if (header.Length > 0 && !header.StartsWith("using", StringComparison.Ordinal))
                            spans.Add((start, i + 1, MemberName(header)));
                        memberStart = null;
                    }
                    segment = i + 1;
                }
                else if (c == '=' && scopes.Count > 0 && scopes.Peek().Kind == Scope.Type && memberStart == null)
                {
                    // an initializer or an expression body: the member runs to its semicolon, over the braces in it
                    memberStart = segment;
                }
            }
            return spans;
        }
    }
}
