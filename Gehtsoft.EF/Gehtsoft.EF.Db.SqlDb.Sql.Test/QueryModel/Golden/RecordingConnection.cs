using System;
using System.Collections;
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
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;

namespace Gehtsoft.EF.Db.SqlDb.Sql.Test.QueryModel.Golden
{
    /// <summary>
    /// The commands the SQL parser sends, as it sends them: the text and the parameters (name, type, value) at the moment
    /// of the execution (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md, step 0). The same as the one of Gehtsoft.EF.Test
    /// (QueryModel/Consumers), which builds on the dummy database of that project; keep the two formats in step.
    /// </summary>
    internal sealed partial class CommandLog
    {
        // a command (its text and parameters) or a note (Parameters null: a line written as it is)
        private readonly List<(string Text, List<(string Name, DbType Type, object Value)> Parameters)> mCommands = new();

        public void Add(DbCommand command)
        {
            var parameters = command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, p.DbType, p.Value)).ToList();
            mCommands.Add((command.CommandText, parameters));
        }

        public void Note(string text) => mCommands.Add((text, null));

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        private static string Bare(string name) => name.TrimStart('@', ':', '?');

        private static string Value(object value) => value switch
        {
            null => "null",
            DBNull => "DBNull",
            string s => "'" + s + "'",
            // a local time is written as UTC, so the record does not depend on the time zone of the machine
            DateTime d => (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "/" + d.Kind,
            byte[] b => "0x" + Convert.ToHexString(b),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) + " (" + value.GetType().Name + ")",
            _ => value + " (" + value.GetType().Name + ")",
        };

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

    internal sealed class RecordingDbParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        public override string ParameterName { get; set; }
        public override int Size { get; set; }
        public override string SourceColumn { get; set; }
        public override bool SourceColumnNullMapping { get; set; }
        public override object Value { get; set; }
        public override void ResetDbType() => DbType = DbType.String;
    }

    internal sealed class RecordingDbParameterCollection : DbParameterCollection
    {
        private readonly List<DbParameter> mParameters = new();

        public override int Count => mParameters.Count;
        public override object SyncRoot => mParameters;

        public override int Add(object value)
        {
            mParameters.Add((DbParameter)value);
            return mParameters.Count - 1;
        }

        public override void AddRange(Array values)
        {
            foreach (object value in values)
                Add(value);
        }

        public override void Clear() => mParameters.Clear();
        public override bool Contains(object value) => mParameters.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((ICollection)mParameters).CopyTo(array, index);
        public override IEnumerator GetEnumerator() => mParameters.GetEnumerator();
        public override int IndexOf(object value) => mParameters.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => mParameters.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => mParameters.Insert(index, (DbParameter)value);
        public override void Remove(object value) => mParameters.Remove((DbParameter)value);
        public override void RemoveAt(int index) => mParameters.RemoveAt(index);
        public override void RemoveAt(string parameterName) => mParameters.RemoveAll(p => p.ParameterName == parameterName);
        protected override DbParameter GetParameter(int index) => mParameters[index];
        protected override DbParameter GetParameter(string parameterName) => mParameters.Find(p => p.ParameterName == parameterName);
        protected override void SetParameter(int index, DbParameter value) => mParameters[index] = value;

        protected override void SetParameter(string parameterName, DbParameter value)
        {
            int index = IndexOf(parameterName);
            if (index < 0)
                mParameters.Add(value);
            else
                mParameters[index] = value;
        }
    }

    /// <summary>A command that records itself when it is executed and returns no rows (an insert: the key 1).</summary>
    internal sealed class RecordingDbCommand : DbCommand
    {
        private readonly CommandLog mLog;

        public RecordingDbCommand(CommandLog log) => mLog = log;

        public override string CommandText { get; set; }
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection DbConnection { get; set; }
        protected override DbParameterCollection DbParameterCollection { get; } = new RecordingDbParameterCollection();
        protected override DbTransaction DbTransaction { get; set; }

        private bool IsInsert => CommandText?.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) == true;

        public override void Cancel()
        {
            // nothing runs
        }

        public override void Prepare()
        {
            // nothing runs
        }

        protected override DbParameter CreateDbParameter() => new RecordingDbParameter();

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
            var table = new DataTable();
            if (IsInsert)
            {
                table.Columns.Add("id", typeof(int));
                table.Rows.Add(1);
            }
            return table.CreateDataReader();
        }

        protected override Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken) =>
            Task.FromResult(ExecuteDbDataReader(behavior));
    }

    internal sealed class RecordingDbConnection : DbConnection
    {
        private readonly CommandLog mLog;

        public RecordingDbConnection(CommandLog log) => mLog = log;

        public override string ConnectionString { get; set; } = "recording";
        public override string Database => "recording";
        public override string DataSource => "recording";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName)
        {
            // one database
        }

        public override void Close()
        {
            // never opened
        }

        public override void Open()
        {
            // always open
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException("The recording connection has no transactions");

        protected override DbCommand CreateDbCommand() => new RecordingDbCommand(mLog) { Connection = this };
    }

    /// <summary>
    /// A connection of one dialect (its language specifics and its connection type) that records what it is asked to
    /// execute instead of executing it.
    /// </summary>
    internal sealed class RecordingConnection : SqlDbConnection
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

        protected override ValueTask<bool> DoesObjectExistCore(string tableName, string objectName, string objectType, bool executeAsync) => ValueTask.FromResult(false);

        protected override Task<TableDescriptor[]> SchemaCore(bool sync, CancellationToken? token) => Task.FromResult(Array.Empty<TableDescriptor>());

        protected override Task<TableIndexInfo[]> GetTableIndexesCore(string tableName, bool sync, CancellationToken? token) => Task.FromResult<TableIndexInfo[]>(null);
    }
}
