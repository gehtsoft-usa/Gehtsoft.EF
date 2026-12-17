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
    /// Commands are paired by test and order within the test. Equal changes are grouped, so a class of
    /// change is reviewed once. Equivalent SQL may differ in text: the report is a review tool.
    /// </remarks>
    internal static class CorpusDiff
    {
        internal sealed class Command
        {
            public string Test { get; init; }
            public string Connection { get; init; }
            public int N { get; init; }
            public string Sql { get; init; }
            public string Parameters { get; init; }
        }

        private sealed class Group
        {
            public Command Old { get; init; }
            public Command New { get; init; }
            public List<string> Tests { get; } = new List<string>();
        }

        private const int ExamplesPerGroup = 5;

        public static int Run(string baselineFile, string currentFile, string report)
        {
            var baseline = Load(baselineFile, out int baselineDuplicates);
            var current = Load(currentFile, out int currentDuplicates);

            var changed = new Dictionary<string, Group>(StringComparer.Ordinal);
            var missing = new Dictionary<string, Group>(StringComparer.Ordinal);
            var extra = new Dictionary<string, Group>(StringComparer.Ordinal);
            int same = 0, changedCount = 0, missingCount = 0, extraCount = 0;

            foreach (var (key, old) in baseline)
            {
                if (!current.TryGetValue(key, out Command now))
                {
                    missingCount++;
                    Add(missing, old.Sql + "\n" + old.Parameters, old.Test, () => new Group { Old = old });
                    continue;
                }
                if (old.Sql == now.Sql && old.Parameters == now.Parameters)
                {
                    same++;
                    continue;
                }
                changedCount++;
                Add(changed, old.Sql + "\n" + old.Parameters + "\n=>\n" + now.Sql + "\n" + now.Parameters, old.Test, () => new Group { Old = old, New = now });
            }
            foreach (var (key, now) in current)
            {
                if (baseline.ContainsKey(key))
                    continue;
                extraCount++;
                Add(extra, now.Sql + "\n" + now.Parameters, now.Test, () => new Group { New = now });
            }

            var text = new StringBuilder();
            text.AppendLine($"# SQL corpus diff");
            text.AppendLine();
            text.AppendLine($"- baseline: `{baselineFile}`, {baseline.Count} commands ({baselineDuplicates} duplicate keys ignored)");
            text.AppendLine($"- current: `{currentFile}`, {current.Count} commands ({currentDuplicates} duplicate keys ignored)");
            text.AppendLine($"- same: {same}; changed: {changedCount} in {changed.Count} groups; missing: {missingCount} in {missing.Count} groups; extra: {extraCount} in {extra.Count} groups");
            text.AppendLine();

            WriteGroups(text, "Changed", changed.Values.Select(g => (g.Tests, Body: $"before:\n{Show(g.Old)}\nafter:\n{Show(g.New)}")));
            WriteGroups(text, "Missing (in the baseline only)", missing.Values.Select(g => (g.Tests, Body: Show(g.Old))));
            WriteGroups(text, "Extra (in the current corpus only)", extra.Values.Select(g => (g.Tests, Body: Show(g.New))));

            File.WriteAllText(report, text.ToString());
            Console.WriteLine($"same: {same}; changed: {changedCount}; missing: {missingCount}; extra: {extraCount}; report: {report}");
            return changedCount + missingCount + extraCount == 0 ? 0 : 1;
        }

        private static void Add(Dictionary<string, Group> groups, string key, string test, Func<Group> create)
        {
            if (!groups.TryGetValue(key, out Group group))
                groups[key] = group = create();
            group.Tests.Add(test);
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
                var names = new PlaceholderMap();
                string sql = Normalize(root.GetProperty("sql").GetString(), names);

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
                    Parameters = string.Join(", ", parameters),
                };
                if (!commands.TryAdd((test, n), command))
                    duplicates++;
            }
            return commands;
        }

        /// <summary>
        /// Renames the name placeholders of one command by kind and order of first appearance, so that the
        /// numbers drawn from the global counter do not count as a difference.
        /// </summary>
        internal sealed class PlaceholderMap
        {
            private static readonly Regex gPlaceholder = new Regex(@"\{__ef_([a-z]+)\d+\}", RegexOptions.CultureInvariant | RegexOptions.Compiled);
            private readonly Dictionary<string, string> mNames = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, int> mNext = new Dictionary<string, int>(StringComparer.Ordinal);

            public string Apply(string text) => text == null ? null : gPlaceholder.Replace(text, Rename);

            private string Rename(Match match)
            {
                if (mNames.TryGetValue(match.Value, out string name))
                    return name;
                string kind = match.Groups[1].Value;
                mNext.TryGetValue(kind, out int number);
                mNext[kind] = number + 1;
                name = $"<{kind}{number}>";
                mNames[match.Value] = name;
                return name;
            }
        }

        private static readonly Regex gSpaces = new Regex(@"\s+", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex gPunctuation = new Regex(@"\s*([(),])\s*", RegexOptions.CultureInvariant | RegexOptions.Compiled);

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
