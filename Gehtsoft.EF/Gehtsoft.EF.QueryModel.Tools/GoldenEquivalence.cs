using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Compares two text goldens (blocks headed <c>### case / dialect</c>, one text a line) with
    /// <see cref="SqlEquivalence"/>: the way Phase 6 step 2 checks the text of the new compiler against today's.
    /// </summary>
    internal static class GoldenEquivalence
    {
        private const string Throws = "!throws";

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
            return SqlEquivalence.Equivalent(old, now) ? null : "different";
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
                if (line.StartsWith("###", StringComparison.Ordinal) || line.StartsWith(Throws, StringComparison.Ordinal) || line.Length == 0)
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
