using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Compares two text goldens (blocks headed <c>### case / dialect</c>, one text a line) with
    /// <see cref="SqlEquivalence"/>: the way Phase 6 step 2 checks the text of the new compiler against today's.
    /// The lines of the bound values a golden writes under a text (<c>  p1 Int32 = 5 (Int32)</c>) belong to that text:
    /// two texts are compared with the values put in place of their parameters, so a constant that became a bound
    /// value of the same value is the same statement.
    /// </summary>
    internal static partial class GoldenEquivalence
    {
        private const string Throws = "!throws";
        private const string ValueIndent = "  ";

        [GeneratedRegex(@"^\s*(p\d+) (\w+) = (.*)$", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex ValueLine();

        [GeneratedRegex(@"^(-?[0-9.E+-]+|True|False) \(\w+\)$", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Number();

        [GeneratedRegex(@"(?<![\w@:])[@:](p\d+)\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Placeholder();

        internal static Dictionary<string, List<string>> Blocks(string file)
        {
            var blocks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            List<string> current = null;
            foreach (string line in File.ReadLines(file))
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    current = new List<string>();
                    blocks[line.Substring(4)] = current;
                }
                else if (current != null && line.StartsWith(ValueIndent, StringComparison.Ordinal) && current.Count > 0)
                    current[current.Count - 1] += "\n" + line;
                else if (current != null && line.Length > 0)
                    current.Add(line);
            }
            return blocks;
        }

        // null when the two texts are the same statement (or the same throw), otherwise why not
        internal static string Compare(string old, string now)
        {
            bool oldThrows = old.StartsWith(Throws, StringComparison.Ordinal), nowThrows = now.StartsWith(Throws, StringComparison.Ordinal);
            if (oldThrows || nowThrows)
                return old == now ? null : "a throw on one side";
            if (old == now)
                return null;
            if (!SqlEquivalence.Equivalent(WithValues(old), WithValues(now)))
                return "different";
            return SameTypes(old, now) ? null : "a value bound with another type";
        }

        /// <summary>
        /// Whether a value bound on both sides is bound with the same type: for each value written on both sides, the
        /// types of the side that binds it fewer times are among the types of the other side. A value that one side
        /// writes as a constant has no type there, so a constant that became a bound value passes.
        /// </summary>
        internal static bool SameTypes(string old, string now)
        {
            Dictionary<string, List<string>> before = TypesByValue(old), after = TypesByValue(now);
            foreach (var (value, typesBefore) in before)
            {
                if (!after.TryGetValue(value, out List<string> typesAfter))
                    continue;
                List<string> fewer = typesBefore.Count <= typesAfter.Count ? typesBefore : typesAfter;
                var more = new List<string>(typesBefore.Count <= typesAfter.Count ? typesAfter : typesBefore);
                foreach (string type in fewer)
                    if (!more.Remove(type))
                        return false;
            }
            return true;
        }

        private static Dictionary<string, List<string>> TypesByValue(string entry)
        {
            var types = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string line in entry.Split('\n').Skip(1))
            {
                Match m = ValueLine().Match(line);
                if (!m.Success)
                    continue;
                string value = Literal(m.Groups[3].Value);
                if (!types.TryGetValue(value, out List<string> list))
                    types[value] = list = new List<string>();
                list.Add(m.Groups[2].Value);
            }
            return types;
        }

        /// <summary>
        /// The text of a golden entry with its bound values in place of the parameters: a number or a boolean as it
        /// is, a string quoted (its quotes doubled), null as NULL, anything else (a date, a token) quoted as written.
        /// A text with no values is returned as it is.
        /// </summary>
        internal static string WithValues(string entry)
        {
            string[] lines = entry.Split('\n');
            if (lines.Length == 1)
                return entry;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < lines.Length; i++)
            {
                Match m = ValueLine().Match(lines[i]);
                if (m.Success)
                    values[m.Groups[1].Value] = Literal(m.Groups[3].Value);
            }
            return Placeholder().Replace(lines[0], m => values.TryGetValue(m.Groups[1].Value, out string v) ? v : m.Value);
        }

        private static string Literal(string value)
        {
            if (value == "null" || value == "DBNull")
                return "NULL";
            Match number = Number().Match(value);
            if (number.Success)
                return number.Groups[1].Value.ToUpperInvariant();
            if (value.Length >= 2 && value[0] == '\'' && value[value.Length - 1] == '\'')
                value = value.Substring(1, value.Length - 2);
            return "'" + value.Replace("'", "''") + "'";
        }

        public static int Run(string oldFile, string newFile, string report)
        {
            var before = Blocks(oldFile);
            var after = Blocks(newFile);
            int same = 0, equivalent = 0;
            var problems = new List<string>();
            var changed = new List<string>();
            foreach (string key in before.Keys.Union(after.Keys, StringComparer.Ordinal))
            {
                if (!before.TryGetValue(key, out List<string> old))
                {
                    problems.Add($"### {key}: in the new golden only");
                    continue;
                }
                if (!after.TryGetValue(key, out List<string> now))
                {
                    problems.Add($"### {key}: in the old golden only");
                    continue;
                }
                if (old.Count != now.Count)
                {
                    problems.Add($"### {key}: {old.Count} text(s) before, {now.Count} after");
                    continue;
                }
                for (int i = 0; i < old.Count; i++)
                {
                    string why = Compare(old[i], now[i]);
                    if (why != null)
                        problems.Add($"### {key}, text {i + 1}: {why}\nbefore: {old[i]}\nafter:  {now[i]}\ncanonical before: {SqlEquivalence.Canonical(old[i])}\ncanonical after:  {SqlEquivalence.Canonical(now[i])}");
                    else if (old[i] == now[i])
                        same++;
                    else
                    {
                        equivalent++;
                        changed.Add($"### {key}, text {i + 1}\nbefore: {old[i]}\nafter:  {now[i]}");
                    }
                }
            }

            var text = new StringBuilder();
            text.AppendLine("# Golden equivalence");
            text.AppendLine();
            text.AppendLine($"- old: `{oldFile}`; new: `{newFile}`");
            text.AppendLine($"- same text: {same}; changed and equivalent: {equivalent}; problems: {problems.Count}");
            text.AppendLine();
            if (problems.Count > 0)
            {
                text.AppendLine("## Problems");
                text.AppendLine();
                foreach (string problem in problems)
                    text.AppendLine("```").AppendLine(problem).AppendLine("```").AppendLine();
            }
            if (changed.Count > 0)
            {
                text.AppendLine("## Changed and equivalent");
                text.AppendLine();
                foreach (string change in changed)
                    text.AppendLine("```").AppendLine(change).AppendLine("```").AppendLine();
            }
            File.WriteAllText(report, text.ToString());
            Console.WriteLine($"same: {same}; equivalent: {equivalent}; problems: {problems.Count}; report: {report}");
            return problems.Count == 0 ? 0 : 1;
        }

        public static int Canonical(string file)
        {
            foreach (string line in File.ReadLines(file))
            {
                if (line.StartsWith("###", StringComparison.Ordinal) || line.StartsWith(Throws, StringComparison.Ordinal) || line.Length == 0 ||
                    line.StartsWith(ValueIndent, StringComparison.Ordinal))
                    Console.WriteLine(line);
                else
                {
                    string canonical = SqlEquivalence.Canonical(line, out int unplaced, out string first);
                    Console.WriteLine(unplaced == 0 ? canonical : $"{canonical}    <<< {unplaced} unplaced, first '{first}'");
                }
            }
            return 0;
        }
    }
}
