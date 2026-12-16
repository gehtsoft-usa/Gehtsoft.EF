using System;
using System.Collections.Generic;
using Oracle.ManagedDataAccess.Client;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using System.Threading.Tasks;
using System.Threading;

#pragma warning disable S6966 // false positive: methods use sync/async branching pattern

namespace Gehtsoft.EF.Db.OracleDb
{
    public class OracleDbConnection : SqlDbConnection
    {
        protected OracleConnection mSqlConnection;
        protected OracleTransaction mCurrentTransaction;

        public override string ConnectionType => "oracle";

        public OracleDbConnection(OracleConnection connection) : base(connection)
        {
            mSqlConnection = connection;
        }

        protected override SqlDbQuery ConstructQuery()
            => new OracleDbQuery(this, CreateCommand(), gSpecifics);

        protected override SqlDbQuery ConstructQuery(string queryText)
            => new OracleDbQuery(this, CreateCommand(), gSpecifics) { CommandText = queryText };

        private OracleCommand CreateCommand()
        {
            OracleCommand command = mSqlConnection.CreateCommand();
            command.BindByName = true;
            // The client statement cache keeps the column description of a statement. The same text runs again
            // after its table is recreated or altered (the query names are stable, see QueryNames), so a cached
            // description fails with ORA-00932. The server still shares the cursor of the same text.
            command.AddToStatementCache = false;
            return command;
        }

        private static readonly OracleDbLanguageSpecifics gSpecifics = new OracleDbLanguageSpecifics();

        public override SqlDbTransaction BeginTransaction()
        {
            // a transaction inside the active one is a savepoint
            if (mCurrentTransaction != null)
                return new OracleDbTransaction(this, mCurrentTransaction, true);

            mCurrentTransaction = mSqlConnection.BeginTransaction();
            return new OracleDbTransaction(this, mCurrentTransaction, false);
        }

        public override SqlDbTransaction BeginTransaction(System.Data.IsolationLevel level)
        {
            if (mCurrentTransaction != null)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported, "The isolation level cannot be set of nested transactions");

            mCurrentTransaction = mSqlConnection.BeginTransaction(level);
            return new OracleDbTransaction(this, mCurrentTransaction, false);
        }

        // Clears the active transaction if it is still the given one (a later transaction may be active already).
        internal void EndTransaction(OracleTransaction transaction)
        {
            if (mCurrentTransaction == transaction)
                mCurrentTransaction = null;
        }

        public override SqlDbLanguageSpecifics GetLanguageSpecifics()
        {
            return gSpecifics;
        }

        public override CreateTableBuilder GetCreateTableBuilder(TableDescriptor descriptor)
        {
            return new OracleCreateTableBuilder(gSpecifics, descriptor);
        }

        public override DropTableBuilder GetDropTableBuilder(TableDescriptor descriptor)
        {
            return new OracleDropTableBuilder(gSpecifics, descriptor);
        }

        public override DropViewBuilder GetDropViewBuilder(string name)
        {
            return new OracleDropViewBuilder(gSpecifics, name);
        }

        public override DropIndexBuilder GetDropIndexBuilder(TableDescriptor descriptor, string name)
        {
            return new OracleDropIndexBuilder(gSpecifics, descriptor.Name, name);
        }

        public override InsertQueryBuilder GetInsertQueryBuilder(TableDescriptor descriptor, bool ignoreAutoIncrement = false)
        {
            return new OracleInsertQueryBuilder(gSpecifics, descriptor, ignoreAutoIncrement);
        }

        public override InsertSelectQueryBuilder GetInsertSelectQueryBuilder(TableDescriptor descriptor, SelectQueryBuilder selectQuery, bool ignoreAutoIncrement = false)
        {
            return new OracleInsertSelectQueryBuilder(gSpecifics, descriptor, selectQuery, ignoreAutoIncrement);
        }

        public override HierarchicalSelectQueryBuilder GetHierarchicalSelectQueryBuilder(TableDescriptor descriptor, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameter = null)
        {
            return new OracleHierarchicalSelectQueryBuilder(gSpecifics, descriptor, parentReferenceColumn, rootParameter);
        }

        public override SelectQueryBuilder GetSelectQueryBuilder(TableDescriptor descriptor)
        {
            return new OracleSelectQueryBuilder(gSpecifics, descriptor);
        }

        protected override async Task<TableDescriptor[]> SchemaCore(bool sync, CancellationToken? token)
        {
            List<TableDescriptor> tables = new List<TableDescriptor>();

            using (SqlDbQuery query = GetQuery("SELECT TABLE_NAME FROM all_tables WHERE OWNER IN (select sys_context(:p1, :p2) from dual) order by table_name"))
            {
                query.BindParam("p1", "userenv");
                query.BindParam("p2", "current_schema");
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
            using (SqlDbQuery query = GetQuery("SELECT view_name FROM all_views WHERE OWNER IN (select sys_context(:p1, :p2) from dual) order by view_name"))
            {
                query.BindParam("p1", "userenv");
                query.BindParam("p2", "current_schema");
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
                var queryText = $"SELECT * FROM user_tab_cols WHERE TABLE_NAME='{descriptor.Name.ToUpper()}' ORDER BY COLUMN_ID";
                using (SqlDbQuery query = GetQuery(queryText, true))
                {
                    if (sync)
                        query.ExecuteReader();
                    else
                        await query.ExecuteReaderAsync();

                    while (true)
                    {
                        bool rc;
                        if (sync)
                            rc = query.ReadNext();
                        else
                            rc = await query.ReadNextAsync();

                        if (!rc)
                            break;

                        var cn = query.GetValue<string>("COLUMN_NAME");
                        descriptor.Add(new TableDescriptor.ColumnInfo() { Name = cn });
                    }
                }
            }

            return tables.ToArray();
        }

        protected override async Task<TableIndexInfo[]> GetTableIndexesCore(string tableName, bool sync, CancellationToken? token)
        {
            var rows = new List<RawIndexColumn>();
            string sql =
                "SELECT i.INDEX_NAME, i.UNIQUENESS, c.COLUMN_NAME, c.COLUMN_POSITION, " +
                "(SELECT COUNT(*) FROM ALL_CONSTRAINTS k WHERE k.OWNER = i.OWNER AND k.INDEX_NAME = i.INDEX_NAME AND k.CONSTRAINT_TYPE = 'P') AS IS_PK " +
                "FROM ALL_INDEXES i " +
                "LEFT JOIN ALL_IND_COLUMNS c ON c.INDEX_OWNER = i.OWNER AND c.INDEX_NAME = i.INDEX_NAME " +
                $"WHERE i.OWNER = (SELECT USER FROM DUAL) AND i.TABLE_NAME = '{tableName.ToUpper()}' " +
                "ORDER BY i.INDEX_NAME, c.COLUMN_POSITION";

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
                    await query.ExecuteReaderAsync();
                    while (await query.ReadNextAsync())
                        AddIndexRow(rows, query);
                }
            }

            return AssembleIndexes(rows);
        }

        private static void AddIndexRow(List<RawIndexColumn> rows, SqlDbQuery query)
        {
            string col = query.IsNull(2) ? null : query.GetValue<string>(2);
            // A function-based index exposes its key parts as hidden SYS_NCnnnnn$ columns -> expression.
            if (col != null && col.StartsWith("SYS_NC", StringComparison.OrdinalIgnoreCase))
                col = null;
            rows.Add(new RawIndexColumn
            {
                IndexName = query.GetValue<string>(0),
                IsUnique = string.Equals(query.GetValue<string>(1), "UNIQUE", StringComparison.OrdinalIgnoreCase),
                IsPrimary = query.GetValue<int>(4) > 0,
                Column = col,
            });
        }

        public override AlterTableQueryBuilder GetAlterTableQueryBuilder()
        {
            return new OracleAlterTableQueryBuilder(GetLanguageSpecifics());
        }

        public void UpdateSequence(TableDescriptor descriptor, TableDescriptor.ColumnInfo column)
        {
            int currentTableMaximum = 0;
            int currentSequenceMaximum = 0;
            string sequenceName = $"{descriptor.Name}_{column.Name}";

            using (SqlDbQuery query = GetQuery($"select MAX({column.Name}) from {descriptor.Name}"))
            {
                query.ExecuteReader();
                if (query.ReadNext())
                    currentTableMaximum = query.GetValue<int>(0);
            }

            using (SqlDbQuery query = GetQuery($"select {sequenceName}.nextval from dual"))
            {
                query.ExecuteReader();
                if (query.ReadNext())
                    currentSequenceMaximum = query.GetValue<int>(0);
            }

            if (currentTableMaximum >= currentSequenceMaximum)
            {
                int step = currentTableMaximum - currentSequenceMaximum + 11;
                using (SqlDbQuery query = GetQuery($"alter sequence {sequenceName} increment by {step}"))
                    query.ExecuteNoData();
                using (SqlDbQuery query = GetQuery($"select {sequenceName}.nextval from dual"))
                    query.ExecuteReader();
                using (SqlDbQuery query = GetQuery($"alter sequence {sequenceName} increment by 1"))
                    query.ExecuteNoData();
            }
        }

        public void UpdateSequence(TableDescriptor descriptor) => UpdateSequence(descriptor, descriptor.PrimaryKey);

        public void UpdateSequence<T>() => UpdateSequence(typeof(T));

        public void UpdateSequence(Type type)
        {
            TableDescriptor descriptor = AllEntities.Inst[type].TableDescriptor;
            if (descriptor == null)
                throw new ArgumentException("The type is not an entity", nameof(type));

            if (descriptor.PrimaryKey == null || !descriptor.PrimaryKey.Autoincrement)
                throw new ArgumentException("The entity does not have auto id", nameof(type));

            UpdateSequence(descriptor);
        }

        protected async override ValueTask<bool> DoesObjectExistCore(string tableName, string objectName, string objectType, bool executeAsync)
        {
            string query;
            if (objectType == "index")
            {
                query = $"SELECT * FROM ALL_INDEXES WHERE OWNER = (SELECT USER FROM DUAL) AND TABLE_NAME='{tableName.ToUpper()}' AND INDEX_NAME='{tableName.ToUpper()}_{objectName.ToUpper()}'";
            }
            else if (objectType == "table")
            {
                query = $"SELECT * FROM ALL_TABLES WHERE OWNER = (SELECT USER FROM DUAL) AND TABLE_NAME='{tableName.ToUpper()}'";
            }
            else if (objectType == "view")
            {
                query = $"SELECT * FROM ALL_VIEWS WHERE OWNER = (SELECT USER FROM DUAL) AND VIEW_NAME='{tableName.ToUpper()}'";
            }
            else if (objectType == "column")
            {
                query = $"SELECT * FROM user_tab_cols WHERE TABLE_NAME='{tableName.ToUpper()}' AND COLUMN_NAME='{objectName.ToUpper()}'";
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

    public static class OracleDbConnectionFactory
    {
        public static SqlDbConnection Create(string connectionString)
        {
            OracleConnection connection = new OracleConnection
            {
                ConnectionString = connectionString
            };
            connection.Open();
            return new OracleDbConnection(connection);
        }

        public static async Task<SqlDbConnection> CreateAsync(string connectionString, CancellationToken? token)
        {
            OracleConnection connection = new OracleConnection
            {
                ConnectionString = connectionString
            };
            if (token == null)
                await connection.OpenAsync();
            else
                await connection.OpenAsync(token.Value);
            return new OracleDbConnection(connection);
        }
    }
}