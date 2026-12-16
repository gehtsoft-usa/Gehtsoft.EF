using System.Collections.Generic;
using Npgsql;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using System.Threading.Tasks;
using System.Threading;
using System.Data;
using System;

#pragma warning disable S6966 // false positive: methods use sync/async branching pattern

namespace Gehtsoft.EF.Db.PostgresDb
{
    public class PostgresDbConnection : SqlDbConnection
    {
        protected NpgsqlConnection mSqlConnection;
        protected NpgsqlTransaction mCurrentTransaction;


        public override string ConnectionType => "npgsql";

        public PostgresDbConnection(NpgsqlConnection connection) : base(connection)
        {
            mSqlConnection = connection;
        }

        protected override SqlDbQuery ConstructQuery()
        {
            return new PostgresDbQuery(this, new NpgsqlCommand("", mSqlConnection, mCurrentTransaction), gSpecifics);
        }

        protected override SqlDbQuery ConstructQuery(string queryText)
        {
            return new PostgresDbQuery(this, new NpgsqlCommand("", mSqlConnection, mCurrentTransaction), gSpecifics) { CommandText = queryText };
        }

        public override SqlDbTransaction BeginTransaction()
        {
            if (mCurrentTransaction != null)
            {
                //create savepoint transaction
                return new PostgresDbTransaction(this);
            }
            else
            {
                mCurrentTransaction = mSqlConnection.BeginTransaction();
                return new PostgresDbTransaction(this, mCurrentTransaction);
            }
        }

        public override SqlDbTransaction BeginTransaction(IsolationLevel level)
        {
            if (mCurrentTransaction != null)
            {
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported, "The isolation level cannot be set of nested transactions");
            }
            else
            {
                mCurrentTransaction = mSqlConnection.BeginTransaction(level);
                return new PostgresDbTransaction(this, mCurrentTransaction);
            }
        }

        internal bool IsActiveTransaction(System.Data.Common.DbTransaction transaction)
            => transaction != null && mCurrentTransaction == transaction;

        // Clears the active transaction if it is still the given one (a later transaction may be active already).
        internal void EndTransaction(PostgresDbTransaction transaction)
        {
            if (!transaction.IsSavePoint && mCurrentTransaction == transaction.DbTransaction)
                mCurrentTransaction = null;
        }

        private static readonly PostgresDbLanguageSpecifics gSpecifics = new PostgresDbLanguageSpecifics();

        public override SqlDbLanguageSpecifics GetLanguageSpecifics()
        {
            return gSpecifics;
        }

        public override InsertQueryBuilder GetInsertQueryBuilder(TableDescriptor descriptor, bool ignoreAutoIncrement = false)
        {
            return new PostgresInsertQueryBuilder(gSpecifics, descriptor, ignoreAutoIncrement);
        }

        public override InsertSelectQueryBuilder GetInsertSelectQueryBuilder(TableDescriptor descriptor, SelectQueryBuilder selectQuery, bool ignoreAutoIncrement = false)
        {
            return new PostgresInsertSelectQueryBuilder(gSpecifics, descriptor, selectQuery, ignoreAutoIncrement);
        }

        public override HierarchicalSelectQueryBuilder GetHierarchicalSelectQueryBuilder(TableDescriptor descriptor, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameter = null)
        {
            return new PostgresHierarchicalSelectQueryBuilder(gSpecifics, descriptor, parentReferenceColumn, rootParameter);
        }

        protected override async Task<TableDescriptor[]> SchemaCore(bool sync, CancellationToken? token)
        {
            List<TableDescriptor> tables = new List<TableDescriptor>();

            using (SqlDbQuery query = GetQuery("select tablename from pg_catalog.pg_tables where schemaname=current_schema()"))
            {
                if (sync)
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)));
                }
                else
                {
                    await query.ExecuteReaderAsync(token);
                    while (await query.ReadNextAsync(token))
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)));
                }
            }

            using (SqlDbQuery query = GetQuery("select viewname from pg_catalog.pg_views where schemaname=current_schema()"))
            {
                if (sync)
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)) { View = true });
                }
                else
                {
                    await query.ExecuteReaderAsync(token);
                    while (await query.ReadNextAsync(token))
                        tables.Add(new TableDescriptor(query.GetValue<string>(0)) { View = true });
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
                        for (int i = 0; i < query.FieldCount; i++)
                            descriptor.Add(new TableDescriptor.ColumnInfo() { Name = query.Reader.GetName(i) });
                    }
                    else
                    {
                        await query.ExecuteReaderAsync(token);
                        await query.ReadNextAsync(token);
                        for (int i = 0; i < query.FieldCount; i++)
                            descriptor.Add(new TableDescriptor.ColumnInfo() { Name = query.Reader.GetName(i) });
                    }
                }
            }

            return tables.ToArray();
        }

        protected override async Task<TableIndexInfo[]> GetTableIndexesCore(string tableName, bool sync, CancellationToken? token)
        {
            var rows = new List<RawIndexColumn>();
            string sql =
                "SELECT i.relname, ix.indisunique, ix.indisprimary, a.attname " +
                "FROM pg_class t " +
                "JOIN pg_index ix ON t.oid = ix.indrelid " +
                "JOIN pg_class i ON i.oid = ix.indexrelid " +
                "LEFT JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY k(attnum, ordinality) ON true " +
                "LEFT JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum " +
                $"WHERE t.relname = '{tableName}' AND t.relnamespace = current_schema()::regnamespace " +
                "ORDER BY i.relname, k.ordinality";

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
            rows.Add(new RawIndexColumn
            {
                IndexName = query.GetValue<string>(0),
                IsUnique = query.GetValue<bool>(1),
                IsPrimary = query.GetValue<bool>(2),
                Column = query.IsNull(3) ? null : query.GetValue<string>(3),
            });
        }

        public override AlterTableQueryBuilder GetAlterTableQueryBuilder()
        {
            return new PostgresAlterTableQueryBuilder(GetLanguageSpecifics());
        }

        public override DropIndexBuilder GetDropIndexBuilder(TableDescriptor descriptor, string name)
        {
            return new PostgresDropIndexBuilder(GetLanguageSpecifics(), descriptor.Name, name);
        }

        public override CreateTableBuilder GetCreateTableBuilder(TableDescriptor descriptor)
        {
            return new PostgresCreateTableBuilder(GetLanguageSpecifics(), descriptor);
        }

        protected async override ValueTask<bool> DoesObjectExistCore(string tableName, string objectName, string objectType, bool executeAsync)
        {
            string query;
            if (objectType == "index")
            {
                query = $"SELECT * FROM pg_indexes WHERE tablename='{tableName}' AND indexname='{tableName}_{objectName}';";
            }
            else if (objectType == "table")
            {
                query = $"SELECT * FROM pg_tables WHERE schemaname = current_schema()  AND tablename = '{tableName}';";
            }
            else if (objectType == "view")
            {
                query = $"SELECT * FROM pg_views WHERE schemaname = current_schema()  AND viewname = '{tableName}';";
            }
            else if (objectType == "column")
            {
                query = $"SELECT * FROM information_schema.columns WHERE table_schema = current_schema() and table_name='{tableName}' and column_name='{objectName}';";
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

    public static class PostgresDbConnectionFactory
    {
        public static bool LegacyTimestampBehavior { get; set; } = true;
        private static bool mLegacyTimestampBehaviorSet = false;

        /// <summary>
        /// When set, opening a connection verifies that the PostGIS extension is installed and throws
        /// if it is not (fail fast). Opt-in because geometry support is not needed by every application.
        /// </summary>
        public static bool EnableSpatial { get; set; } = false;

        private static void UpdateLegacyTimestampBehavior()
        {
            if (!mLegacyTimestampBehaviorSet && LegacyTimestampBehavior)
                AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        }

        private static void VerifyPostgis(NpgsqlConnection connection)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT 1 FROM pg_extension WHERE extname = 'postgis'";
                object result = command.ExecuteScalar();
                if (result == null || result is DBNull)
                    throw new InvalidOperationException(
                        "PostgreSQL spatial support is enabled but the PostGIS extension is not installed in this database. " +
                        "Run 'CREATE EXTENSION postgis;' (or disable PostgresDbConnectionFactory.EnableSpatial).");
            }
        }

        public static SqlDbConnection Create(string connectionString)
        {
            UpdateLegacyTimestampBehavior();

            NpgsqlConnection connection = new NpgsqlConnection
            {
                ConnectionString = connectionString
            };
            connection.Open();
            if (EnableSpatial)
                VerifyPostgis(connection);
            return new PostgresDbConnection(connection) { ResiliencyPolicy = ResiliencyPolicyDictionary.Instance.GetPolicy(connectionString) };
        }

        public static async Task<SqlDbConnection> CreateAsync(string connectionString, CancellationToken? token)
        {
            UpdateLegacyTimestampBehavior();

            NpgsqlConnection connection = new NpgsqlConnection
            {
                ConnectionString = connectionString
            };
            if (token == null)
                await connection.OpenAsync();
            else
                await connection.OpenAsync(token.Value);
            if (EnableSpatial)
                VerifyPostgis(connection);
            return new PostgresDbConnection(connection) { ResiliencyPolicy = ResiliencyPolicyDictionary.Instance.GetPolicy(connectionString) };
        }
    }
}

