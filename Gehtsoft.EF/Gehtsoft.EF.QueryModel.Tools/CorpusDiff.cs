using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Compares two SQL corpora recorded by the tests (SqlCorpusRecorder) after normalisation.
    /// </summary>
    /// <remarks>
    /// Commands are compared per test as a multiset; what is left on each side is paired in order. Equal
    /// changes are grouped, so a class of change is reviewed once. A changed command is marked equivalent or different
    /// (SqlEquivalence on the texts as sent, and the same parameters); the different groups come first.
    /// </remarks>
    internal static partial class CorpusDiff
    {
        internal sealed class Command
        {
            public string Test { get; init; }
            public string Connection { get; init; }
            public int N { get; init; }
            public string Sql { get; init; }
            public string RawSql { get; init; }
            public string Parameters { get; init; }
        }

        private sealed class Group
        {
            public Command Old { get; init; }
            public Command New { get; init; }
            public List<string> Tests { get; } = new List<string>();
            public bool Different { get; set; }
        }

        // a changed command is equivalent when the texts as sent are the same statement (SqlEquivalence) and the
        // parameters are the same: the text alone cannot show a swap of the type or the null of two values
        internal static bool Equivalent(Command old, Command now) =>
            old.Parameters == now.Parameters && SqlEquivalence.Equivalent(old.RawSql, now.RawSql);

        private const int ExamplesPerGroup = 5;

        public static int Run(string baselineFile, string currentFile, string report, string exclusionsFile)
        {
            List<Regex> exclusions = Exclusions(exclusionsFile);
            var baseline = Load(baselineFile, out int baselineDuplicates);
            var current = Load(currentFile, out int currentDuplicates);
            int excluded = Exclude(baseline, exclusions) + Exclude(current, exclusions);

            var changed = new Dictionary<string, Group>(StringComparer.Ordinal);
            var missing = new Dictionary<string, Group>(StringComparer.Ordinal);
            var extra = new Dictionary<string, Group>(StringComparer.Ordinal);
            int same = 0, changedCount = 0, missingCount = 0, extraCount = 0, differentCount = 0;

            // Within a test the commands are compared as a multiset, so one command more or less does not shift
            // the rest. What is left on each side is paired in order and reported as changed; the surplus of the
            // longer side is missing or extra.
            var byTestBaseline = ByTest(baseline.Values);
            var byTestCurrent = ByTest(current.Values);
            foreach (string test in byTestBaseline.Keys.Union(byTestCurrent.Keys, StringComparer.Ordinal))
            {
                byTestBaseline.TryGetValue(test, out List<Command> before);
                byTestCurrent.TryGetValue(test, out List<Command> after);
                before ??= new List<Command>();
                after ??= new List<Command>();

                var pool = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Command command in after)
                    pool[Key(command)] = pool.TryGetValue(Key(command), out int n) ? n + 1 : 1;
                var removed = new List<Command>();
                foreach (Command command in before)
                {
                    string key = Key(command);
                    if (pool.TryGetValue(key, out int n) && n > 0)
                    {
                        pool[key] = n - 1;
                        same++;
                    }
                    else
                        removed.Add(command);
                }
                var added = new List<Command>();
                var unmatched = new Dictionary<string, int>(pool, StringComparer.Ordinal);
                foreach (Command command in after)
                {
                    string key = Key(command);
                    if (unmatched.TryGetValue(key, out int n) && n > 0)
                    {
                        unmatched[key] = n - 1;
                        added.Add(command);
                    }
                }

                int pairs = Math.Min(removed.Count, added.Count);
                for (int i = 0; i < pairs; i++)
                {
                    changedCount++;
                    Command old = removed[i], now = added[i];
                    Group group = Add(changed, Key(old) + "\n=>\n" + Key(now), test, () => new Group { Old = old, New = now });
                    if (!Equivalent(old, now))
                    {
                        differentCount++;
                        group.Different = true;
                    }
                }
                foreach (Command old in removed.Skip(pairs))
                {
                    missingCount++;
                    Add(missing, Key(old), test, () => new Group { Old = old });
                }
                foreach (Command now in added.Skip(pairs))
                {
                    extraCount++;
                    Add(extra, Key(now), test, () => new Group { New = now });
                }
            }

            var text = new StringBuilder();
            text.AppendLine($"# SQL corpus diff");
            text.AppendLine();
            text.AppendLine($"- baseline: `{baselineFile}`, {baseline.Count} commands ({baselineDuplicates} duplicate keys ignored)");
            text.AppendLine($"- current: `{currentFile}`, {current.Count} commands ({currentDuplicates} duplicate keys ignored)");
            text.AppendLine($"- excluded: {excluded} commands of tests matching `{exclusionsFile ?? "(none)"}`");
            text.AppendLine($"- same: {same}; changed: {changedCount} in {changed.Count} groups; missing: {missingCount} in {missing.Count} groups; extra: {extraCount} in {extra.Count} groups");
            text.AppendLine($"- changed and equivalent: {changedCount - differentCount} in {changed.Values.Count(g => !g.Different)} groups; changed and different: {differentCount} in {changed.Values.Count(g => g.Different)} groups");
            text.AppendLine();

            WriteGroups(text, "Changed, different", changed.Values.Where(g => g.Different).Select(g => (g.Tests, Body: $"before:\n{Show(g.Old)}\nafter:\n{Show(g.New)}")));
            WriteGroups(text, "Changed, equivalent", changed.Values.Where(g => !g.Different).Select(g => (g.Tests, Body: $"before:\n{Show(g.Old)}\nafter:\n{Show(g.New)}")));
            WriteGroups(text, "Missing (in the baseline only)", missing.Values.Select(g => (g.Tests, Body: Show(g.Old))));
            WriteGroups(text, "Extra (in the current corpus only)", extra.Values.Select(g => (g.Tests, Body: Show(g.New))));

            File.WriteAllText(report, text.ToString());
            Console.WriteLine($"same: {same}; changed: {changedCount} (equivalent {changedCount - differentCount}, different {differentCount}); missing: {missingCount}; extra: {extraCount}; report: {report}");
            return changedCount + missingCount + extraCount == 0 ? 0 : 1;
        }

        private static List<Regex> Exclusions(string file)
        {
            var list = new List<Regex>();
            if (file == null)
                return list;
            foreach (string line in File.ReadLines(file))
            {
                string pattern = line.Trim();
                if (pattern.Length > 0 && !pattern.StartsWith("#", StringComparison.Ordinal))
                    list.Add(new Regex(pattern, RegexOptions.CultureInvariant));
            }
            return list;
        }

        private static int Exclude(Dictionary<(string Test, int N), Command> commands, List<Regex> exclusions)
        {
            if (exclusions.Count == 0)
                return 0;
            var keys = commands.Keys.Where(k => exclusions.Any(e => e.IsMatch(k.Test))).ToList();
            foreach (var key in keys)
                commands.Remove(key);
            return keys.Count;
        }

        private static string Key(Command command) => command.Sql + "\n" + command.Parameters;

        private static Dictionary<string, List<Command>> ByTest(IEnumerable<Command> commands)
        {
            var tests = new Dictionary<string, List<Command>>(StringComparer.Ordinal);
            foreach (Command command in commands.OrderBy(c => c.N))
            {
                if (!tests.TryGetValue(command.Test, out List<Command> list))
                    tests[command.Test] = list = new List<Command>();
                list.Add(command);
            }
            return tests;
        }

        private static Group Add(Dictionary<string, Group> groups, string key, string test, Func<Group> create)
        {
            if (!groups.TryGetValue(key, out Group group))
                groups[key] = group = create();
            group.Tests.Add(test);
            return group;
        }

        private static string Show(Command command) => $"```sql\n{command.Sql}\n```\nparameters: {(command.Parameters.Length == 0 ? "none" : command.Parameters)}";

        private static void WriteGroups(StringBuilder text, string title, IEnumerable<(List<string> Tests, string Body)> groups)
        {
            var list = groups.OrderByDescending(g => g.Tests.Count).ToList();
            if (list.Count == 0)
                return;
            text.AppendLine($"## {title}");
            text.AppendLine();
            int index = 1;
            foreach (var (tests, body) in list)
            {
                text.AppendLine($"### {title} {index++} — {tests.Count} command(s)");
                text.AppendLine();
                foreach (string test in tests.Distinct().Take(ExamplesPerGroup))
                    text.AppendLine($"- `{test}`");
                if (tests.Count > ExamplesPerGroup)
                    text.AppendLine($"- … and {tests.Count - ExamplesPerGroup} more");
                text.AppendLine();
                text.AppendLine(body);
                text.AppendLine();
            }
        }

        internal static Dictionary<(string Test, int N), Command> Load(string file, out int duplicates)
        {
            var commands = new Dictionary<(string Test, int N), Command>();
            duplicates = 0;
            foreach (string line in File.ReadLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                string test = root.GetProperty("test").GetString();
                int n = root.GetProperty("n").GetInt32();
                string rawSql = root.GetProperty("sql").GetString();
                var names = new PlaceholderMap(GeneratedParameters(rawSql));
                string sql = Normalize(rawSql, names);

                var parameters = new List<string>();
                foreach (JsonElement p in root.GetProperty("parameters").EnumerateArray())
                {
                    parameters.Add(string.Join(":",
                        names.Apply(p.GetProperty("name").GetString()),
                        p.GetProperty("type").GetString(),
                        p.GetProperty("direction").GetString(),
                        p.GetProperty("isNull").GetBoolean() ? "null" : "value"));
                }
                parameters.Sort(StringComparer.Ordinal);

                var command = new Command
                {
                    Test = test,
                    Connection = root.GetProperty("connection").GetString(),
                    N = n,
                    Sql = sql,
                    RawSql = rawSql,
                    Parameters = string.Join(", ", parameters),
                };
                if (!commands.TryAdd((test, n), command))
                    duplicates++;
            }
            return commands;
        }

        /// <summary>
        /// Renames the name placeholders of one command by kind and order of first appearance, so that the
        /// numbers drawn from the global counter do not count as a difference. The names the generator writes itself
        /// (Phase 9 decision 2: <c>entity0</c>, <c>cte0</c>, <c>hier0</c>, the name a placeholder of the same kind
        /// resolves to) are renamed the same way, so a placeholder and the name it became are the same name.
        /// </summary>
        internal sealed partial class PlaceholderMap
        {
            [GeneratedRegex(@"\{__ef_(?<kind>[a-z]+)\d+\}|(?<![A-Za-z0-9_@:$#])(?<kind>entity|cte|hier)\d+(?![A-Za-z0-9])", RegexOptions.CultureInvariant, 1000)]
            private static partial Regex Placeholder();

            private static readonly Regex gPlaceholder = Placeholder();
            private readonly Dictionary<string, string> mNames = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> mNext = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> mParameters;

            public PlaceholderMap(Dictionary<string, string> generatedParameters = null)
            {
                mParameters = generatedParameters ?? new Dictionary<string, string>(StringComparer.Ordinal);
            }

            // Generated parameter names first (the whole name, whatever placeholder kind it is made of), then
            // the remaining placeholders by kind.
            public string Apply(string text)
            {
                if (text == null)
                    return null;
                if (mParameters.Count > 0)
                    text = gGeneratedParameter.Replace(text, m => mParameters.TryGetValue(m.Value, out string name) ? name : m.Value);
                return gPlaceholder.Replace(text, Rename);
            }

            private string Rename(Match match)
            {
                if (mNames.TryGetValue(match.Value, out string name))
                    return name;
                string kind = match.Groups["kind"].Value;
                mNext.TryGetValue(kind, out int number);
                mNext[kind] = number + 1;
                name = $"<{kind}{number}>";
                mNames[match.Value] = name;
                return name;
            }
        }

        // A parameter name the library generates: made of a name placeholder ({__ef_auto5}_1, {__ef_qmp9},
        // {__ef_leq3}, ...), the name such a placeholder resolves to and the generator writes itself (Phase 9
        // decision 2: auto0_1, qmp0, leq0, treeroot0) or a counter of a consumer (Phase 7 step 0: the SQL parser's
        // p_param_p_0, OData's const_param_0, the generic accessor's autoparamsq0). Names chosen by callers do not
        // match.
        [GeneratedRegex(@"\{__ef_[a-z]+\d+\}(?:_\d+)?|(?<![A-Za-z0-9_])(?:(?:qmp|leq|treeroot|p_param_p_|const_param_|autoparamsq)\d+|auto\d+_\d+)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex GeneratedParameter();

        [GeneratedRegex(@"[@:](\{__ef_[a-z]+\d+\}(?:_\d+)?|(?:(?:qmp|leq|treeroot|p_param_p_|const_param_|autoparamsq)\d+|auto\d+_\d+)(?![A-Za-z0-9_]))", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex ParameterReference();

        private static readonly Regex gGeneratedParameter = GeneratedParameter();
        private static readonly Regex gParameterReference = ParameterReference();

        /// <summary>
        /// The generated parameters referenced in a command, renamed by order of first appearance in the text
        /// (&lt;gp0&gt;, &lt;gp1&gt;, ...), whatever the placeholder kind they are made of. So a value the generator
        /// names differs in nothing from the same value named by a builder before.
        /// </summary>
        internal static Dictionary<string, string> GeneratedParameters(string sql)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            if (sql == null)
                return names;
            foreach (Match match in gParameterReference.Matches(sql))
            {
                string name = match.Groups[1].Value;
                if (!names.ContainsKey(name))
                    names[name] = $"<gp{names.Count}>";
            }
            return names;
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Spaces();

        [GeneratedRegex(@"\s*([(),])\s*", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Punctuation();

        private static readonly Regex gSpaces = Spaces();
        private static readonly Regex gPunctuation = Punctuation();

        /// <summary>
        /// Placeholders renamed, whitespace collapsed (none around parentheses and commas), and everything
        /// outside quoted literals upper-cased.
        /// </summary>
        internal static string Normalize(string sql, PlaceholderMap names)
        {
            if (sql == null)
                return "";
            sql = names.Apply(sql);
            var text = new StringBuilder(sql.Length);
            int start = 0;
            while (start < sql.Length)
            {
                int quote = sql.IndexOf('\'', start);
                string outside = quote < 0 ? sql.Substring(start) : sql.Substring(start, quote - start);
                outside = gSpaces.Replace(outside, " ");
                outside = gPunctuation.Replace(outside, "$1");
                text.Append(outside.ToUpperInvariant());
                if (quote < 0)
                    break;
                int end = quote + 1;
                while (end < sql.Length)
                {
                    if (sql[end] == '\'')
                    {
                        if (end + 1 < sql.Length && sql[end + 1] == '\'')
                        {
                            end += 2;
                            continue;
                        }
                        break;
                    }
                    end++;
                }
                end = Math.Min(end + 1, sql.Length);
                text.Append(sql, quote, end - quote);
                start = end;
            }
            return text.ToString().Trim();
        }
    }
}
