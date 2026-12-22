using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Running;

namespace Gehtsoft.EF.Benchmark
{
    /// <summary>
    /// Benchmark of the query-model rewrite. See CLAUDE/QUERY_MODEL/PHASE_0/PHASE_0_PLAN.md, step 5.
    /// </summary>
    /// <remarks>
    /// Run in Release from the solution folder:
    /// <c>dotnet run -c Release --project Gehtsoft.EF.Benchmark -- --filter *</c>.
    /// Compare results only between runs on the same machine.
    /// </remarks>
    internal static class Program
    {
        private static void Main(string[] args)
        {
            var config = DefaultConfig.Instance.AddExporter(MarkdownExporter.GitHub);
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
        }
    }
}
