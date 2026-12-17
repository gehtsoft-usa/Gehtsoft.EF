using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Gehtsoft.EF.Db.SqlDb;
using Xunit;

namespace Gehtsoft.EF.Db.SqlDb.Sql.Test.QueryModel.Corpus
{
    /// <summary>
    /// Records every SQL command the tests send, for the query-model rewrite (CLAUDE/QUERY_MODEL/PHASE_0).
    /// Active only when the environment variable EF_SQL_CORPUS names a folder.
    /// </summary>
    /// <remarks>
    /// One JSON object per line: the test, the connection type, the order of the command within the test,
    /// the command text before the name placeholders are resolved, and the parameter shapes (no values).
    /// The same file exists in Gehtsoft.EF.Test; keep the two in step.
    /// </remarks>
    internal static class SqlCorpusRecorder
    {
        public const string FolderVariable = "EF_SQL_CORPUS";

        private static readonly object gLock = new object();
        private static readonly Dictionary<string, int> gCommandCount = new Dictionary<string, int>(StringComparer.Ordinal);
        private static StreamWriter gWriter;

        // readable output: quotes and non-ASCII characters of the SQL text are written as they are
        private static readonly JsonSerializerOptions gJson = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

#pragma warning disable CA2255 // a module initializer is the way to hook every test of the assembly without touching them
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Initialize()
        {
            string folder = Environment.GetEnvironmentVariable(FolderVariable);
            if (string.IsNullOrEmpty(folder))
                return;

            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, typeof(SqlCorpusRecorder).Assembly.GetName().Name + ".jsonl");
            gWriter = new StreamWriter(file, false) { AutoFlush = true };
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Close();
            SqlDbQuery.CommandObserver = Record;
        }

        private static void Close()
        {
            lock (gLock)
            {
                gWriter?.Dispose();
                gWriter = null;
            }
        }

        private static string CurrentTest()
        {
            var context = TestContext.Current;
            return context?.Test?.TestDisplayName
                ?? context?.TestClass?.TestClassName
                ?? context?.TestAssembly?.AssemblyName
                ?? "(none)";
        }

        private static void Record(SqlDbQuery query)
        {
            string test = CurrentTest();

            var parameters = new List<object>();
            foreach (var (name, dbType, direction, isNull) in query.ObservedParameters())
                parameters.Add(new { name, type = dbType.ToString(), direction = direction.ToString(), isNull });

            lock (gLock)
            {
                if (gWriter == null)
                    return;
                gCommandCount.TryGetValue(test, out int n);
                gCommandCount[test] = n + 1;

                var line = new
                {
                    test,
                    connection = query.Connection?.ConnectionType,
                    n,
                    sql = query.CommandText,
                    parameters,
                };
                gWriter.WriteLine(JsonSerializer.Serialize(line, gJson));
            }
        }
    }
}
