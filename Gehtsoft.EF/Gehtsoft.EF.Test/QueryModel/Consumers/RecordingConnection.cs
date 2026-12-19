using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Test.Utils.DummyDb;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// The commands a consumer sends, as it sends them: the text and the parameters (name, type, value) at the moment
    /// of the execution. Used by the golden of the consumers (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md, step 0).
    /// </summary>
    internal sealed partial class CommandLog
    {
        // a command (its text and parameters) or a note (Parameters null: a line written as it is)
        private readonly List<(string Text, List<(string Name, DbType Type, object Value)> Parameters)> mCommands = new();

        public int Count => mCommands.Count;

        public void Add(DbCommand command)
        {
            var parameters = command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, p.DbType, p.Value)).ToList();
            mCommands.Add((command.CommandText, parameters));
        }

        /// <summary>A line of the consumer's outcome (an error it returns instead of throwing), in order with the commands.</summary>
        public void Note(string text) => mCommands.Add((text, null));

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        private static string Bare(string name) => name.TrimStart('@', ':', '?');

        private static string Value(object value) => value switch
        {
            null => "null",
            DBNull => "DBNull",
            // the owner token of the instance lock: a new GUID each time
            string s when s.Length == 32 && s.All(Uri.IsHexDigit) => "<token>",
            string s => "'" + s + "'",
            // a local time is written as UTC, so the record does not depend on the time zone of the machine
            DateTime d => (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "/" + d.Kind,
            byte[] b => "0x" + Convert.ToHexString(b),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) + " (" + value.GetType().Name + ")",
            _ => value + " (" + value.GetType().Name + ")",
        };

        /// <summary>
        /// The commands, one block each: the text with the parameter names replaced by <c>p1</c>, <c>p2</c>… in order
        /// of first appearance (the same names in the list of parameters), then one line per parameter.
        /// </summary>
        public string Format(string parameterPrefix)
        {
            var output = new StringBuilder();
            foreach (var (text, parameters) in mCommands)
            {
                if (parameters == null)
                {
                    output.Append(Whitespace().Replace(text, " ").Trim()).Append('\n');
                    continue;
                }
                var names = new Dictionary<string, string>(StringComparer.Ordinal);
                var parameter = new Regex($@"(?<![\w{Regex.Escape(parameterPrefix)}]){Regex.Escape(parameterPrefix)}(\w+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                string normalized = parameter.Replace(text ?? "", m =>
                {
                    if (!names.TryGetValue(m.Groups[1].Value, out string name))
                        names[m.Groups[1].Value] = name = "p" + (names.Count + 1);
                    return parameterPrefix + name;
                });
                output.Append(Whitespace().Replace(normalized, " ").Trim()).Append('\n');
                foreach (var (name, type, value) in parameters
                    .Select(p => (Name: Bare(p.Name), p.Type, p.Value))
                    .OrderBy(p => names.TryGetValue(p.Name, out string n) ? int.Parse(n.Substring(1), CultureInfo.InvariantCulture) : int.MaxValue))
                {
                    if (!names.TryGetValue(name, out string n))
                        names[name] = n = "p" + (names.Count + 1);
                    output.Append("  ").Append(n).Append(' ').Append(type).Append(" = ").Append(Value(value)).Append('\n');
                }
            }
            return output.ToString();
        }
    }

    /// <summary>A command that records itself when it is executed and returns no rows.</summary>
    internal sealed class RecordingDbCommand : DummyDbCommand
    {
        private readonly CommandLog mLog;

        public RecordingDbCommand(CommandLog log) => mLog = log;

        private bool IsInsert => CommandText?.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) == true;

        // no rows; an insert returns the generated key 1 (the drivers that read it back)
        private DbDataReader Result()
        {
            var reader = new DummyDbDataReader();
            var columns = new DummyDbDataReaderColumnCollection();
            var rows = new DummyDbDataReaderColumnDataRows();
            if (IsInsert)
            {
                columns.Add("id", DbType.Int32);
                rows.Add(1);
            }
            reader.Add(new DummyDbDataReaderResult { Columns = columns, Data = rows });
            return reader;
        }

        public override int ExecuteNonQuery()
        {
            mLog.Add(this);
            return 1;
        }

        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) => Task.FromResult(ExecuteNonQuery());

        public override object ExecuteScalar()
        {
            mLog.Add(this);
            return IsInsert ? 1 : null;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            mLog.Add(this);
            return Result();
        }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
            Task.FromResult(ExecuteDbDataReader(behavior));
    }

    internal sealed class RecordingDbConnection : DummyDbConnection
    {
        private readonly CommandLog mLog;

        public RecordingDbConnection(CommandLog log) => mLog = log;

        protected override DbCommand CreateDbCommand() => new RecordingDbCommand(mLog) { Connection = this };
    }

    /// <summary>
    /// A connection of one dialect (its language specifics and its connection type) that records what it is asked to
    /// execute instead of executing it.
    /// </summary>
    internal sealed class RecordingConnection : DummySqlConnection
    {
        public static readonly (string Name, string Type, Func<SqlDbLanguageSpecifics> Create)[] Dialects =
        {
            ("mssql", "mssql", () => new MssqlDbLanguageSpecifics()),
            ("oracle", "oracle", () => new OracleDbLanguageSpecifics()),
            ("pgsql", "npgsql", () => new PostgresDbLanguageSpecifics()),
            ("sqlite", "sqlite", () => new SqliteDbLanguageSpecifics()),
            ("mysql8", "mysql", () => new MySql8LanguageSpecifics()),
            ("mariadb", "mysql", () => new MariaDbLanguageSpecifics()),
        };

        private readonly SqlDbLanguageSpecifics mSpecifics;
        private readonly string mType;

        public CommandLog Log { get; }

        private RecordingConnection(string type, SqlDbLanguageSpecifics specifics, CommandLog log) : base(new RecordingDbConnection(log))
        {
            mType = type;
            mSpecifics = specifics;
            Log = log;
        }

        public RecordingConnection(string type, SqlDbLanguageSpecifics specifics) : this(type, specifics, new CommandLog())
        {
        }

        public override string ConnectionType => mType;

        public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mSpecifics;
    }
}
