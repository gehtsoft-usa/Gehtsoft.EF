using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using System.Threading.Tasks;
using System.Threading;
using MySqlConnector;
using System.Data;
using System;

#pragma warning disable S6966 // false positive: methods use sync/async branching pattern

namespace Gehtsoft.EF.Db.MysqlDb
{
    public class MysqlDbConnection : SqlDbConnection
    {
        protected MySqlConnection mSqlConnection;
        protected MySqlTransaction mCurrentTransaction;

        public override string ConnectionType => "mysql";

        public MysqlDbConnection(MySqlConnection connection) : base(connection)
        {
            mSqlConnection = connection;
            // MariaDB and MySQL diverge on spatial column DDL; pick the dialect from the server banner.
            bool mariaDb = connection.ServerVersion != null &&
                connection.ServerVersion.IndexOf("MariaDB", StringComparison.OrdinalIgnoreCase) >= 0;
            mSpecifics = mariaDb ? gSpecificsMariaDb : gSpecificsMySql;
        }

        protected override SqlDbQuery ConstructQuery()
        {
            return new MysqlDbQuery(this, new MySqlCommand("", mSqlConnection, mCurrentTransaction), mSpecifics);
        }

        protected override SqlDbQuery ConstructQuery(string queryText)
        {
            return new MysqlDbQuery(this, new MySqlCommand("", mSqlConnection, mCurrentTransaction), mSpecifics) { CommandText = queryText };
        }

        public override SqlDbTransaction BeginTransaction()
        {
            // a transaction inside the active one is a savepoint
            if (mCurrentTransaction != null)
                return new MysqlDbTransaction(this);

            mCurrentTransaction = mSqlConnection.BeginTransaction();
            return new MysqlDbTransaction(this, mCurrentTransaction);
        }

        public override SqlDbTransaction BeginTransaction(IsolationLevel level)
        {
            if (mCurrentTransaction != null)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported, "The isolation level cannot be set of nested transactions");

            mCurrentTransaction = mSqlConnection.BeginTransaction(level);
            return new MysqlDbTransaction(this, mCurrentTransaction);
        }

        // Clears the active transaction if it is still the given one (a later transaction may be active already).
        internal void EndTransaction(System.Data.Common.DbTransaction transaction)
        {
            if (mCurrentTransaction == transaction)
                mCurrentTransaction = null;
        }

        // MySqlConnector refuses a command whose transaction is not the connection's active one.
        protected override void AttachActiveTransaction(System.Data.Common.DbCommand command)
        {
            if (command is MySqlCommand mysqlCommand)
                mysqlCommand.Transaction = mCurrentTransaction;
        }

        private static readonly MysqlDbLanguageSpecifics gSpecificsMySql = new MySql8LanguageSpecifics();
        private static readonly MysqlDbLanguageSpecifics gSpecificsMariaDb = new MariaDbLanguageSpecifics();
        private readonly MysqlDbLanguageSpecifics mSpecifics;

        public override SqlDbLanguageSpecifics GetLanguageSpecifics()
        {
            return mSpecifics;
        }

        public override CreateTableBuilder GetCreateTableBuilder(TableDescriptor descriptor)
        {
            return new MysqlCreateTableBuilder(mSpecifics, descriptor);
        }

        public override InsertQueryBuilder GetInsertQueryBuilder(TableDescriptor descriptor, bool ignoreAutoIncrement = false)
        {
            return new MysqlInsertQueryBuilder(mSpecifics, descriptor, ignoreAutoIncrement);
        }

        public override InsertSelectQueryBuilder GetInsertSelectQueryBuilder(TableDescriptor descriptor, SelectQueryBuilder selectQuery, bool ignoreAutoIncrement = false)
        {
            return new MysqlInsertSelectQueryBuilder(mSpecifics, descriptor, selectQuery, ignoreAutoIncrement);
        }

        public override HierarchicalSelectQueryBuilder GetHierarchicalSelectQueryBuilder(TableDescriptor descriptor, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameter = null)
        {
            return new MysqlHierarchicalSelectQueryBuilder(mSpecifics, descriptor, parentReferenceColumn, rootParameter);
        }

        protected override async Task<TableDescriptor[]> SchemaCore(bool sync, CancellationToken? token)
        {
            List<TableDescriptor> tables = new List<TableDescriptor>();

            using (SqlDbQuery query = GetQuery("show full tables"))
            {
                if (sync)
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)) { View = query.GetValue<string>(1) == "VIEW" });
                }
                else
                {
                    await query.ExecuteReaderAsync(token);
                    while (await query.ReadNextAsync(token))
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)) { View = query.GetValue<string>(1) == "VIEW" });
                }
            }

            foreach (TableDescriptor descriptor in tables)
            {
                using (SqlDbQuery query = GetQuery($"select * from {descriptor.Name} where false"))
                {
                    if (sync)
                    {
                        query.ExecuteReader();
                        query.ReadNext();
                    }
                    else
                    {
                        await query.ExecuteReaderAsync(token);
                        await query.ReadNextAsync(token);
                    }

                    for (int i = 0; i < query.FieldCount; i++)
                        descriptor.Add(new TableDescriptor.ColumnInfo() { Name = query.Reader.GetName(i) });
                }
            }

            return tables.ToArray();
        }

        protected override async Task<TableIndexInfo[]> GetTableIndexesCore(string tableName, bool sync, CancellationToken? token)
        {
            var rows = new List<RawIndexColumn>();
            string sql =
                "SELECT INDEX_NAME, NON_UNIQUE, COLUMN_NAME " +
                "FROM information_schema.STATISTICS " +
                $"WHERE table_schema = DATABASE() AND table_name = '{tableName}' " +
                "ORDER BY INDEX_NAME, SEQ_IN_INDEX";

            using (SqlDbQuery query = GetQuery(sql, true))
            {
                if (sync)
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        AddIndexRow(rows, query);
                }
                else
                {
                    await query.ExecuteReaderAsync(token);
                    while (await query.ReadNextAsync(token))
                        AddIndexRow(rows, query);
                }
            }

            return AssembleIndexes(rows);
        }

        private static void AddIndexRow(List<RawIndexColumn> rows, SqlDbQuery query)
        {
            string indexName = query.GetValue<string>(0);
            rows.Add(new RawIndexColumn
            {
                IndexName = indexName,
                IsUnique = query.GetValue<int>(1) == 0,
                IsPrimary = string.Equals(indexName, "PRIMARY", StringComparison.OrdinalIgnoreCase),
                Column = query.IsNull(2) ? null : query.GetValue<string>(2),
            });
        }

        public override AlterTableQueryBuilder GetAlterTableQueryBuilder()
        {
            return new MysqlAlterTableQueryBuilder(GetLanguageSpecifics());
        }

        public override DropIndexBuilder GetDropIndexBuilder(TableDescriptor descriptor, string name)
        {
            return mSpecifics.CreateDropIndexBuilder(descriptor.Name, name);
        }

        public override UpdateQueryBuilder GetUpdateQueryBuilder(TableDescriptor descriptor)
        {
            return mSpecifics.CreateUpdateQueryBuilder(descriptor);
        }

        protected async override ValueTask<bool> DoesObjectExistCore(string tableName, string objectName, string objectType, bool executeAsync)
        {
            string query;
            if (objectType == "index")
            {
                if (!await DoesObjectExistCore(tableName, null, "table", executeAsync))
                    return false;
                query = $"SHOW INDEX FROM {tableName} WHERE Key_name = '{tableName}_{objectName}';";
            }
            else if (objectType == "table" || objectType == "view")
            {
                query = $"SHOW TABLES LIKE '{tableName}';";
            }
            else if (objectType == "column")
            {
                if (!await DoesObjectExistCore(tableName, null, "table", executeAsync) && !await DoesObjectExistCore(tableName, null, "view", executeAsync))
                    return false;
                query = $"SHOW COLUMNS FROM {tableName} LIKE '{objectName}'";
            }
            else
                throw new ArgumentException($"Unexpected type {objectType}", nameof(objectType));

            using (var stmt = GetQuery(query, true))
            {
                if (executeAsync)
                    await stmt.ExecuteReaderAsync();
                else
                    stmt.ExecuteReader();

                if (executeAsync)
                    return await stmt.ReadNextAsync();
                else
                    return stmt.ReadNext();
            }
        }
    }

    public static class MysqlDbConnectionFactory
    {
        public static SqlDbConnection Create(string connectionString)
        {
            MySqlConnection connection = new MySqlConnector.MySqlConnection
            {
                ConnectionString = connectionString
            };
            connection.Open();
            return new MysqlDbConnection(connection) { ResiliencyPolicy = ResiliencyPolicyDictionary.Instance.GetPolicy(connectionString) };
        }

        public static async Task<SqlDbConnection> CreateAsync(string connectionString, CancellationToken? token)
        {
            MySqlConnection connection = new MySqlConnector.MySqlConnection
            {
                ConnectionString = connectionString
            };
            if (token == null)
                await connection.OpenAsync();
            else
                await connection.OpenAsync(token.Value);
            return new MysqlDbConnection(connection) { ResiliencyPolicy = ResiliencyPolicyDictionary.Instance.GetPolicy(connectionString) };
        }
    }
}