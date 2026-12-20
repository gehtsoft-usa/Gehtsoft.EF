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
    /// The transitional text node (CLAUDE/QUERY_MODEL/PLAN.md §1.4) must disappear by the end of the work. This test
    /// counts where library code creates it, per project, and holds each count to the number the current phase
    /// allows. A phase that moves a caller to the model lowers its number; Phase 9 requires 0 everywhere.
    /// </summary>
    public partial class TransitionalNodeCountTest
    {
        // project folder -> the number of places allowed in this phase (Phase 1: the node exists, nothing uses it;
        // Phase 2: the facades of the low-level builders carry the text of their string API)
        private static readonly Dictionary<string, int> gAllowed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Gehtsoft.EF.Db.SqlDb"] = 1,
            ["Gehtsoft.EF.Db.MssqlDb"] = 0,
            ["Gehtsoft.EF.Db.MysqlDb"] = 0,
            ["Gehtsoft.EF.Db.OracleDb"] = 0,    // the sequence value of the generated key is a node of its own (Phase 9 step 1)
            ["Gehtsoft.EF.Db.PostgresDb"] = 0,
            ["Gehtsoft.EF.Db.SqliteDb"] = 0,
            ["Gehtsoft.EF.Db.SqlDb.OData"] = 0,
            ["Gehtsoft.EF.Db.SqlDb.Sql"] = 0,
            ["Gehtsoft.EF.FTS"] = 0,
        };

        [GeneratedRegex(@"new\s+SqlTransitionalText\s*\(", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Creation();

        private static string SolutionFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            return folder?.FullName ?? throw new InvalidOperationException("The solution folder is not found above the test binaries");
        }

        private static int Count(string projectFolder)
        {
            int count = 0;
            foreach (string file in Directory.EnumerateFiles(projectFolder, "*.cs", SearchOption.AllDirectories))
            {
                string relative = file.Substring(projectFolder.Length);
                if (relative.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) ||
                    relative.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                    continue;
                count += Creation().Count(File.ReadAllText(file));
            }
            return count;
        }

        [Fact]
        public void UsesOfTheTransitionalNode_AreWithinWhatThePhaseAllows()
        {
            string solution = SolutionFolder();
            var counts = gAllowed.Keys.ToDictionary(p => p, p => Count(Path.Combine(solution, p)));
            foreach (var (project, allowed) in gAllowed)
                counts[project].Should().BeLessThanOrEqualTo(allowed, $"{project} creates the transitional node {counts[project]} times");
        }
    }
}
