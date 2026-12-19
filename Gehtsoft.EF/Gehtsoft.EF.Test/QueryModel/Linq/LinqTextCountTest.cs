using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>
    /// The measure of Phase 6 (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md §6 item 2): LINQ stops writing SQL text. The
    /// test counts, in the files of <c>EntityQueries/Linq</c>, the calls of the dialect for text
    /// (<c>Specifics.Something(</c>), the appends to a text (<c>.Append(</c>) and the placeholders of the transitional
    /// naming (<c>QueryNames.Placeholder</c>), and holds each to the number the current step allows; the gate allows 0.
    /// </summary>
    public partial class LinqTextCountTest
    {
        // what is counted -> the number allowed at this step (step 0: 58, 122, 2; step 2: 2, 0, 1). Step 3: the read path
        // goes by the column of the result and the builder names the projected columns: none is left.
        private static readonly Dictionary<string, int> gAllowed = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["specifics"] = 0,
            ["append"] = 0,
            ["placeholder"] = 0,
        };

        [GeneratedRegex(@"Specifics\s*\.\s*\w+\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex SpecificsCall();

        [GeneratedRegex(@"\.Append\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Append();

        [GeneratedRegex(@"\bQueryNames\s*\.\s*Placeholder\b", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Placeholder();

        private static string LinqFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Db.SqlDb", "EntityQueries", "Linq");
        }

        private static Dictionary<string, int> Counts()
        {
            var counts = gAllowed.Keys.ToDictionary(k => k, _ => 0, StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(LinqFolder(), "*.cs", SearchOption.AllDirectories))
            {
                foreach (string line in File.ReadLines(file))
                {
                    string code = line.Split(new[] { "//" }, StringSplitOptions.None)[0];
                    counts["specifics"] += SpecificsCall().Count(code);
                    counts["append"] += Append().Count(code);
                    counts["placeholder"] += Placeholder().Count(code);
                }
            }
            return counts;
        }

        [Fact]
        public void TheTextLinqWrites_IsWithinWhatTheStepAllows()
        {
            var counts = Counts();
            foreach (var (what, allowed) in gAllowed)
                counts[what].Should().BeLessThanOrEqualTo(allowed, $"Linq/ has {counts[what]} of {what}");
        }
    }
}
