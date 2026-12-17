using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Turns the TRX files of a test run into a table of results per connection, and lists the failures.
    /// </summary>
    /// <remarks>
    /// A theory's display name carries its arguments, so a result is given to the connection whose name
    /// appears in it as a quoted argument. A result that names no connection goes to "(no connection)".
    /// </remarks>
    internal static class TrxSummary
    {
        private static readonly XNamespace gNs = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        private const string NoConnection = "(no connection)";
        private const string DefaultConnections = "mssql@25,oracle18@25,pgsql@25,sqlite-file,mariadb@25,mysql8@25";

        private sealed class Row
        {
            public int Passed, Failed, Skipped;
            public TimeSpan Duration;
        }

        public static int Run(string folder, string report, string connections)
        {
            string[] names = (connections ?? DefaultConnections).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var rows = new SortedDictionary<string, Row>(StringComparer.Ordinal);
            var failures = new List<(string File, string Test, string Message)>();
            var files = Directory.GetFiles(folder, "*.trx", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            var totals = new List<(string File, string Start, string Finish)>();

            foreach (string file in files)
            {
                XDocument doc = XDocument.Load(file);
                XElement times = doc.Root?.Element(gNs + "Times");
                totals.Add((Path.GetFileName(file), (string)times?.Attribute("start"), (string)times?.Attribute("finish")));

                foreach (XElement result in doc.Descendants(gNs + "UnitTestResult"))
                {
                    string test = (string)result.Attribute("testName") ?? "";
                    string outcome = (string)result.Attribute("outcome") ?? "";
                    string connection = FindConnection(test, names);
                    if (!rows.TryGetValue(connection, out Row row))
                        rows[connection] = row = new Row();

                    if (TimeSpan.TryParse((string)result.Attribute("duration"), CultureInfo.InvariantCulture, out TimeSpan duration))
                        row.Duration += duration;

                    switch (outcome)
                    {
                        case "Passed":
                            row.Passed++;
                            break;
                        case "NotExecuted":
                            row.Skipped++;
                            break;
                        default:
                            row.Failed++;
                            string message = result.Descendants(gNs + "Message").FirstOrDefault()?.Value ?? outcome;
                            failures.Add((Path.GetFileName(file), test, FirstLine(message)));
                            break;
                    }
                }
            }

            var text = new StringBuilder();
            text.AppendLine("| Connection | Passed | Failed | Skipped | Test time |");
            text.AppendLine("|---|---:|---:|---:|---:|");
            foreach (var (connection, row) in rows)
                text.AppendLine($"| {connection} | {row.Passed} | {row.Failed} | {row.Skipped} | {row.Duration:hh\\:mm\\:ss} |");
            text.AppendLine();
            text.AppendLine("| Run | Start | Finish |");
            text.AppendLine("|---|---|---|");
            foreach (var (file, start, finish) in totals)
                text.AppendLine($"| {file} | {start} | {finish} |");
            text.AppendLine();
            text.AppendLine($"Failures: {failures.Count}");
            text.AppendLine();
            foreach (var (file, test, message) in failures.OrderBy(f => f.Test, StringComparer.Ordinal))
                text.AppendLine($"- `{test}` ({file}): {message}");

            File.WriteAllText(report, text.ToString());
            Console.WriteLine(text.ToString());
            return 0;
        }

        private static string FindConnection(string test, string[] names)
        {
            foreach (string name in names)
                if (test.Contains('"' + name + '"', StringComparison.Ordinal))
                    return name;
            return NoConnection;
        }

        private static string FirstLine(string message)
        {
            message = message.Trim();
            int end = message.IndexOfAny(new[] { '\r', '\n' });
            return (end < 0 ? message : message.Substring(0, end)).Replace("|", "\\|");
        }
    }
}
