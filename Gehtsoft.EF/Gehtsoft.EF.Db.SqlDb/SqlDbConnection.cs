using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Context;
using Gehtsoft.EF.Utils;
using Gehtsoft.Tools2.Structure;

namespace Gehtsoft.EF.Db.SqlDb
{
    /// <summary>
    /// The delegate to the function that creates a connection.
    /// </summary>
    /// <param name="connectionString"></param>
    /// <returns></returns>
    public delegate SqlDbConnection SqlDbConnectionFactory(string connectionString);

    /// <summary>
    /// The delegate to the function that creates a connection asynchronously.
    /// </summary>
    /// <param name="connectionString"></param>
    /// <param name="token"></param>
    /// <returns></returns>
    public delegate Task<SqlDbConnection> SqlDbConnectionFactoryAsync(string connectionString, CancellationToken? token);

    /// <summary>
    /// The connection to the SQL database.
    /// </summary>
    public abstract partial class SqlDbConnection : IEntityContext
    {
        protected DbConnection mConnection;

        /// <summary>
        /// Gets underlying ADO.NET connection.
        /// </summary>
        public DbConnection Connection => mConnection;

        protected MutexSlim SyncRoot { get; private set; } = new MutexSlim();

        /// <summary>
        /// Locks the connection object.
        /// </summary>
        /// <returns></returns>
        public IDisposable Lock() => SyncRoot.Lock();

        /// <summary>
        /// Locks the connection object asynchronously.
        /// </summary>
        /// <returns></returns>
        public Task<IDisposable> LockAsync() => SyncRoot.LockAsync();

        /// <summary>
        /// Returns the name of the associated driver.
        ///
        /// Check <see cref="UniversalSqlDbFactory"/> for supported drivers.
        /// </summary>
        public abstract string ConnectionType { get; }

        /// <summary>
        /// The resiliency policy associated with the connection.
        ///
        /// The resiliency policy will be used for all executions.
        ///
        /// Use <see cref="ResiliencyPolicyDictionary"/> to set the resiliency policy. The connection uses the policy set
        /// for the connection string it was created with, then the one set for its current connection string, then the
        /// global one. The policy is looked up for every query, so a policy set later is used by the next queries.
        /// </summary>
        public IResiliencyPolicy ResiliencyPolicy
        {
            get
            {
                var policies = ResiliencyPolicyDictionary.Instance;
                if (policies.TryGetRegisteredPolicy(mCreatedWithConnectionString, out IResiliencyPolicy policy))
                    return policy;
                if (policies.TryGetRegisteredPolicy(mConnection.ConnectionString, out policy))
                    return policy;
                return policies.GlobalPolicy;
            }
        }

        private string mCreatedWithConnectionString;

        /// <summary>
        /// Sets the connection string the connection was created with, to find its resiliency policy.
        /// <para>
        /// The connection factories call it. A driver can remove the password from the connection string once the
        /// connection is open, and a policy set for the connection string with the password would not be found by the
        /// changed string.
        /// </para>
        /// </summary>
        /// <param name="connectionString">The connection string given to the factory.</param>
        /// <returns>The connection itself.</returns>
        public SqlDbConnection CreatedWith(string connectionString)
        {
            mCreatedWithConnectionString = connectionString;
            return this;
        }

        protected SqlDbConnection(DbConnection connection)
        {
            mConnection = connection;
        }

        /// <summary>
        /// Disposes the object.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposing)
                return;

            if (mConnection != null)
            {
                mConnection.Dispose();
                mConnection = null;
            }
            if (SyncRoot != null)
            {
                SyncRoot.Dispose();
                SyncRoot = null;
            }
        }

        /// <summary>
        /// <para>Attaches the transaction active on the connection to a command right before the command runs.</para>
        /// <para>A query may be created before a transaction begins and run inside it, or the other way round.
        /// Drivers whose commands must carry the connection's active transaction (MySQL, MSSQL) override this
        /// method; the default does nothing, for drivers that use the active transaction by themselves.</para>
        /// </summary>
        /// <param name="command">The command about to run.</param>
        protected internal virtual void AttachActiveTransaction(DbCommand command)
        {
        }

        /// <summary>
        /// Begins the transaction.
        /// </summary>
        /// <returns></returns>
        public virtual SqlDbTransaction BeginTransaction()
        {
            return new SqlDbTransaction(mConnection.BeginTransaction());
        }

        /// <summary>
        /// Begins the transaction of the specified isolation level.
        /// </summary>
        /// <param name="level"></param>
        /// <returns></returns>
        public virtual SqlDbTransaction BeginTransaction(IsolationLevel level)
        {
            return new SqlDbTransaction(mConnection.BeginTransaction(level));
        }

        /// <summary>
        /// Creates a query object.
        /// </summary>
        /// <returns></returns>
        public SqlDbQuery GetQuery() => ConstructQuery();

        /// <summary>
        /// Creates a query object with the specified command text.
        /// </summary>
        /// <param name="queryText"></param>
        /// <returns></returns>
        public SqlDbQuery GetQuery(string queryText) => GetQuery(queryText, false);

        /// <summary>
        /// Creates a query suppressing the SQL injection protection.
        /// </summary>
        /// <param name="queryText"></param>
        /// <param name="suppressScalarProtection"></param>
        /// <returns></returns>
        public SqlDbQuery GetQuery(string queryText, bool suppressScalarProtection)
        {
            if (!suppressScalarProtection)
                CheckForScalars(queryText);

            return ConstructQuery(queryText);
        }

        protected internal void CheckForScalars(string queryText)
        {
            if (SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                if (queryText.ContainsScalar(true))
                    throw new ArgumentException("The query cannot contains string scalars", nameof(queryText));
        }

        /// <summary>
        /// Creates a query object with the specified command text defined by a query builder.
        /// </summary>
        /// <param name="builder"></param>
        /// <returns></returns>
        public SqlDbQuery GetQuery(QueryBuilder.AQueryBuilder builder)
        {
            if (builder.Query == null)
                builder.PrepareQuery();
            SqlDbQuery query = ConstructQuery(builder.Query);
            // the values the compiled command carries go with its text (the bound values of the query model), and its
            // kind with the query
            if (builder.Compiled != null)
                query.UseCompiled(builder.Compiled);
            query.TextOfBuilder = true;
            return query;
        }

        // A query for a command compiled from the query model (CLAUDE/QUERY_MODEL): the text, the values the
        // command carries bound with their types, the compiled command kept on the query. The caller binds the
        // parameters it named itself.
        internal SqlDbQuery GetQuery(QueryModel.CompiledCommand command)
        {
            var query = ConstructQuery(command.Text);
            query.UseCompiled(command);
            return query;
        }

        protected virtual SqlDbQuery ConstructQuery()
        {
            return new SqlDbQuery(this, mConnection.CreateCommand(), GetLanguageSpecifics());
        }

        protected virtual SqlDbQuery ConstructQuery(string queryText)
        {
            var query = ConstructQuery();
            query.CommandText = queryText;
            return query;
        }

        /// <summary>
        /// Returns the object with dialect rules specific for the curent driver.
        /// </summary>
        /// <returns></returns>
        public abstract SqlDbLanguageSpecifics GetLanguageSpecifics();

        /// <summary>
        /// Returns a query builder to create a table.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <returns></returns>
        public CreateTableBuilder GetCreateTableBuilder(TableDescriptor descriptor)
        {
            return new CreateTableBuilder(GetLanguageSpecifics(), descriptor);
        }

        /// <summary>
        /// Returns a query builder to create an index.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <param name="index"></param>
        /// <returns></returns>
        public CreateIndexBuilder GetCreateIndexBuilder(TableDescriptor descriptor, CompositeIndex index)
        {
            return new CreateIndexBuilder(GetLanguageSpecifics(), descriptor, index);
        }

        /// <summary>
        /// Returns a query builder to drop a table.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <returns></returns>
        public DropTableBuilder GetDropTableBuilder(TableDescriptor descriptor)
        {
            return new DropTableBuilder(GetLanguageSpecifics(), descriptor);
        }

        /// <summary>
        /// Returns a query builder to insert a row.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <param name="ignoreAutoIncrement"></param>
        /// <returns></returns>
        public InsertQueryBuilder GetInsertQueryBuilder(TableDescriptor descriptor, bool ignoreAutoIncrement = false)
        {
            return new InsertQueryBuilder(GetLanguageSpecifics(), descriptor, ignoreAutoIncrement);
        }

        /// <summary>
        /// Returns a query builder to insert a select resultset into the table.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <param name="selectQuery"></param>
        /// <param name="ignoreAutoIncrement"></param>
        /// <returns></returns>
        public InsertSelectQueryBuilder GetInsertSelectQueryBuilder(TableDescriptor descriptor, SelectQueryBuilder selectQuery, bool ignoreAutoIncrement = false)
        {
            return new InsertSelectQueryBuilder(GetLanguageSpecifics(), descriptor, selectQuery, ignoreAutoIncrement);
        }

        /// <summary>
        /// Returns a query builder to update the table.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <returns></returns>
        public UpdateQueryBuilder GetUpdateQueryBuilder(TableDescriptor descriptor)
        {
            return new UpdateQueryBuilder(GetLanguageSpecifics(), descriptor);
        }

        /// <summary>
        /// Returns a query builder to delete rows from the table.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <returns></returns>
        public DeleteQueryBuilder GetDeleteQueryBuilder(TableDescriptor descriptor)
        {
            return new DeleteQueryBuilder(GetLanguageSpecifics(), descriptor);
        }

        /// <summary>
        /// Returns a query builder for hierarchical (self-connected) table select.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <param name="parentReferenceColumn"></param>
        /// <param name="rootParameter"></param>
        /// <returns></returns>
        public HierarchicalSelectQueryBuilder GetHierarchicalSelectQueryBuilder(TableDescriptor descriptor, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameter = null)
            => new HierarchicalSelectQueryBuilder(GetLanguageSpecifics(), descriptor, parentReferenceColumn, rootParameter);

        /// <summary>
        /// Returns a query builder for an ordinary select.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <returns></returns>
        public SelectQueryBuilder GetSelectQueryBuilder(TableDescriptor descriptor)
        {
            return new SelectQueryBuilder(GetLanguageSpecifics(), descriptor);
        }

        /// <summary>
        /// Returns a query builder for a select from the rows of another query (a derived table as the main source).
        ///
        /// The query is the first entity of the select, [c]select.Entities[0][/c]. Its
        /// [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryBuilderEntity.Table.GdG]Table[/clink] lists the result columns of
        /// the query, by the names the query gives them and their types; use them as the columns of the entity, for example
        /// [c]select.AddToResultset(select.Entities[0].Table["total"])[/c]. Other tables and queries are joined as to a
        /// select from a table.
        ///
        /// The query is taken as it is now: a change of it afterwards throws, as for a subquery. A named parameter of the
        /// query is bound on the query that uses it.
        /// </summary>
        /// <param name="source">The query: a select, a union or a hierarchical select.</param>
        /// <returns>The select builder.</returns>
        public SelectQueryBuilder GetSelectQueryBuilder(AQueryBuilder source)
        {
            return new SelectQueryBuilder(GetLanguageSpecifics(), source);
        }

        /// <summary>
        /// Returns the schema (list of tables).
        /// </summary>
        /// <returns></returns>
        public virtual TableDescriptor[] Schema() => SchemaCore(true, null).ConfigureAwait(false).GetAwaiter().GetResult();

        /// <summary>
        /// Checks whether the object exists.
        /// </summary>
        /// <param name="tableName">The name of the object (table or view).</param>
        /// <param name="objectName">The optional name of the sub-object, e.g. index</param>
        /// <param name="objectType">The type of the object. The type could be `"table"`, `"index"` or `"view"`.</param>
        /// <returns></returns>
        public bool DoesObjectExist(string tableName, string objectName, string objectType)
        {
            CheckForScalars(tableName);
            if (!string.IsNullOrEmpty(objectType))
                CheckForScalars(objectName);

            return DoesObjectExistCore(tableName, objectName, objectType, false).Result;
        }

        /// <summary>
        /// Checks whether the object exists.
        /// </summary>
        /// <param name="tableName">The name of the object (table or view).</param>
        /// <param name="objectName">The optional name of the sub-object, e.g. index</param>
        /// <param name="objectType">The type of the object. The type could be `"table"`, `"index"` or `"view"`.</param>
        /// <returns></returns>
        public Task<bool> DoesObjectExistAsync(string tableName, string objectName, string objectType)
        {
            CheckForScalars(tableName);
            if (!string.IsNullOrEmpty(objectType))
                CheckForScalars(objectName);

            return DoesObjectExistCore(tableName, objectName, objectType, true).AsTask();
        }

        protected abstract ValueTask<bool> DoesObjectExistCore(string tableName, string objectName, string objectType, bool executeAsync);

        /// <summary>
        /// Returns the schema asynchronously.
        /// </summary>
        /// <param name="token"></param>
        /// <returns></returns>
        public virtual Task<TableDescriptor[]> SchemaAsync(CancellationToken? token = null) => SchemaCore(false, token);

        protected abstract Task<TableDescriptor[]> SchemaCore(bool sync, CancellationToken? token);

        /// <summary>
        /// Returns the indexes that exist on the specified table.
        ///
        /// Every index is reported, including the indexes backing the primary key and unique
        /// constraints; use <see cref="TableIndexInfo.IsPrimary"/> / <see cref="TableIndexInfo.IsUnique"/>
        /// to tell them apart from plain (<c>CREATE INDEX</c>) indexes.
        ///
        /// A `null` return value means the connection does not support index enumeration; automatic
        /// index reconciliation in <see cref="CreateEntityController.UpdateTables"/> is skipped for
        /// such a connection.
        /// </summary>
        /// <param name="tableName">The name of the table to inspect.</param>
        /// <returns></returns>
        public TableIndexInfo[] GetTableIndexes(string tableName)
        {
            CheckForScalars(tableName);
            return GetTableIndexesCore(tableName, true, null).ConfigureAwait(false).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Returns the indexes that exist on the specified table (asynchronous version).
        /// </summary>
        /// <param name="tableName">The name of the table to inspect.</param>
        /// <param name="token"></param>
        /// <returns></returns>
        public Task<TableIndexInfo[]> GetTableIndexesAsync(string tableName, CancellationToken? token = null)
        {
            CheckForScalars(tableName);
            return GetTableIndexesCore(tableName, false, token);
        }

        protected abstract Task<TableIndexInfo[]> GetTableIndexesCore(string tableName, bool sync, CancellationToken? token);

        /// <summary>
        /// A single (index, column) row read from a driver's catalog by
        /// <see cref="GetTableIndexesCore"/>. A driver fills a list of these (one per indexed
        /// column, ordered by key position) and hands it to <see cref="AssembleIndexes"/>.
        /// </summary>
        protected sealed class RawIndexColumn
        {
            /// <summary>The physical index name.</summary>
            public string IndexName { get; set; }
            /// <summary>The indexed column name, or `null`/empty when this key part is an expression.</summary>
            public string Column { get; set; }
            /// <summary>Whether the index is unique.</summary>
            public bool IsUnique { get; set; }
            /// <summary>Whether the index backs the primary key.</summary>
            public bool IsPrimary { get; set; }
        }

        private sealed class IndexAccumulator
        {
            public string Name;
            public readonly List<string> Columns = new List<string>();
            public bool IsExpression;
            public bool IsUnique;
            public bool IsPrimary;
        }

        /// <summary>
        /// Groups the flat (index, column) rows produced by a driver into one
        /// <see cref="TableIndexInfo"/> per index, preserving both index and column order.
        /// </summary>
        /// <param name="rows">The rows, ordered by index then key position.</param>
        protected static TableIndexInfo[] AssembleIndexes(List<RawIndexColumn> rows)
        {
            var order = new List<string>();
            var map = new Dictionary<string, IndexAccumulator>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rows.Count; i++)
            {
                RawIndexColumn r = rows[i];
                if (!map.TryGetValue(r.IndexName, out IndexAccumulator acc))
                {
                    acc = new IndexAccumulator { Name = r.IndexName, IsUnique = r.IsUnique, IsPrimary = r.IsPrimary };
                    map[r.IndexName] = acc;
                    order.Add(r.IndexName);
                }
                if (string.IsNullOrEmpty(r.Column))
                    acc.IsExpression = true;
                else
                    acc.Columns.Add(r.Column.ToLowerInvariant());
            }

            var result = new TableIndexInfo[order.Count];
            for (int i = 0; i < order.Count; i++)
            {
                IndexAccumulator acc = map[order[i]];
                result[i] = new TableIndexInfo(acc.Name, acc.Columns, acc.IsExpression, acc.IsUnique, acc.IsPrimary);
            }
            return result;
        }

        /// <summary>
        /// Gets query builder to modify the table.
        /// </summary>
        /// <returns></returns>
        public AlterTableQueryBuilder GetAlterTableQueryBuilder()
        {
            return new AlterTableQueryBuilder(GetLanguageSpecifics());
        }

        /// <summary>
        /// Gets builder to create a view.
        /// </summary>
        /// <param name="name"></param>
        /// <param name="selectBuilder"></param>
        /// <returns></returns>
        public CreateViewBuilder GetCreateViewBuilder(string name, SelectQueryBuilder selectBuilder)
        {
            return new CreateViewBuilder(GetLanguageSpecifics(), name, selectBuilder);
        }

        /// <summary>
        /// Gets query builder to drop a view.
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public DropViewBuilder GetDropViewBuilder(string name)
        {
            return new DropViewBuilder(GetLanguageSpecifics(), name);
        }

        /// <summary>
        /// Gets query builder to drop an index.
        /// </summary>
        /// <param name="descriptor"></param>
        /// <param name="name"></param>
        /// <returns></returns>
        public DropIndexBuilder GetDropIndexBuilder(TableDescriptor descriptor, string name)
        {
            return new DropIndexBuilder(GetLanguageSpecifics(), descriptor.Name, name);
        }

        private TagCollection mTags = null;
        public TagCollection Tags => mTags ?? (mTags = new TagCollection());

        /// <summary>
        /// Gets a tag to the connection.
        ///
        /// A tag is any user-defined value. You can use tags to keep connection-related data.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        [DocgenIgnore]
        [Obsolete("Use Tags property instead")]
        public object GetTag(object key) => mTags.GetTag(key, typeof(object));

        /// <summary>
        /// Gets a tag to the connection (generic method).
        ///
        /// A tag is any user-defined value. You can use tags to keep connection-related data.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="key"></param>
        /// <param name="defaultValue"></param>
        /// <returns></returns>
        [DocgenIgnore]
        [Obsolete("Use Tags property instead")]
        public T GetTag<T>(object key, T defaultValue = default) => mTags.GetTag<T>(key, defaultValue);

        /// <summary>
        /// Sets a tag to the connection.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        [DocgenIgnore]
        [Obsolete("Use Tags property instead")]
        public void SetTag(object key, object value) => mTags.SetTag(key, value);

        internal class ExistingTable : IEntityTable
        {
            public string Name { get; set; }
            public Type EntityType { get; set; }
        }

        IEntityTable[] IEntityContext.ExistingTables()
        {
            var tables = Schema();
            var r = new ExistingTable[tables.Length];
            var entities = AllEntities.Inst.All();
            for (int i = 0; i < tables.Length; i++)
            {
                r[i] = new ExistingTable()
                {
                    Name = tables[i].Name,
                    EntityType = Array.Find(entities, e => e.TableDescriptor.Name.Equals(tables[i].Name, StringComparison.OrdinalIgnoreCase))?.EntityType
                };
            }
            return r;
        }

        /// <summary>
        /// Gets query builder for union query.
        /// </summary>
        /// <param name="firstQuery">The first query in union</param>
        /// <returns></returns>
        public UnionQueryBuilder GetUnionQueryBuilder(SelectQueryBuilder firstQuery)
        {
            var u = new UnionQueryBuilder(GetLanguageSpecifics());
            u.AddQuery(firstQuery, false);
            return u;
        }
    }
}