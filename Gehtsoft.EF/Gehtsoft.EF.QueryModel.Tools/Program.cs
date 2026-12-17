using System;
using System.IO;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Development tools of the query-model rewrite. See CLAUDE/QUERY_MODEL/PHASE_0/PHASE_0_PLAN.md.
    /// </summary>
    internal static class Program
    {
        private const string Usage =
@"Usage:
  trx-summary <folder with .trx files> <report.md> [connection,connection,...]
      Test results per connection. The default connections are
      mssql@25,oracle18@25,pgsql@25,sqlite-file,mariadb@25,mysql8@25.
  corpus-diff <baseline.jsonl> <current.jsonl> <report.md> [exclusions.txt]
      Compares two recorded SQL corpora after normalisation. Exit code 1 when they differ.
      The exclusions file lists regular expressions of test names to leave out, one per line;
      lines starting with # are comments.";

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length >= 3 && args[0] == "trx-summary")
                    return TrxSummary.Run(args[1], args[2], args.Length > 3 ? args[3] : null);
                if ((args.Length == 4 || args.Length == 5) && args[0] == "corpus-diff")
                    return CorpusDiff.Run(args[1], args[2], args[3], args.Length == 5 ? args[4] : null);
                Console.Error.WriteLine(Usage);
                return 2;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException)
            {
                Console.Error.WriteLine(e.Message);
                return 2;
            }
        }
    }
}
