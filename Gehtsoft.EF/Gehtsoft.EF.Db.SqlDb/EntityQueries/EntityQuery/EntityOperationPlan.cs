using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

#pragma warning disable S6966 // false positive: the steps use the sync/async branching pattern

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// An entity operation that needs several statements (CLAUDE/QUERY_MODEL/DESIGN.md section 8): ordered steps, run
    /// one after another, optionally inside a transaction (nested in the active one where the driver supports it).
    /// </summary>
    /// <remarks>
    /// Each step compiles its own statement when it runs and runs it on a query of its own, created then (inside the
    /// transaction, so it enlists). The values of a statement are its value nodes, bound by its compile; the only
    /// parameters copied from elsewhere are those the caller bound by name on the query of the operation, and only to
    /// the steps that hold the caller's condition or values. The result of the plan is the sum of the steps that count.
    /// One implementation serves the synchronous and the asynchronous call: synchronously, every await meets a finished
    /// task.
    /// </remarks>
    internal sealed class EntityOperationPlan
    {
        private delegate Task<int> StepAction(bool sync, CancellationToken? token);

        private readonly SqlDbConnection mConnection;
        private readonly SqlDbQuery mCallerParameters;
        private readonly List<StepAction> mSteps = new List<StepAction>();
        private bool mInTransaction;
        private List<object> mKeys;
        private bool mStopped;

        /// <param name="connection">The connection the statements run on.</param>
        /// <param name="callerParameters">The query of the operation, which holds the parameters the caller bound by
        /// name; null when there are none.</param>
        public EntityOperationPlan(SqlDbConnection connection, SqlDbQuery callerParameters = null)
        {
            mConnection = connection ?? throw new ArgumentNullException(nameof(connection));
            mCallerParameters = callerParameters;
        }

        /// <summary>The keys the last <see cref="MaterializeKeys"/> step read.</summary>
        public IReadOnlyList<object> Keys => mKeys;

        /// <summary>Runs the steps inside a transaction.</summary>
        public EntityOperationPlan InTransaction()
        {
            mInTransaction = true;
            return this;
        }

        /// <summary>Executes a statement built when the step runs.</summary>
        /// <param name="statement">Builds the statement (one statement or a batch).</param>
        /// <param name="counted">Its count of affected rows is a part of the result.</param>
        /// <param name="callerParameters">It holds the caller's condition or values: the parameters the caller bound
        /// by name are copied to it.</param>
        public EntityOperationPlan Execute(Func<AQueryBuilder> statement, bool counted = false, bool callerParameters = false)
        {
            if (statement == null)
                throw new ArgumentNullException(nameof(statement));
            mSteps.Add(async (sync, token) =>
            {
                int affected = await ExecuteNoData(statement(), callerParameters, sync, token);
                return counted ? affected : 0;
            });
            return this;
        }

        /// <summary>Runs an action of the operation itself, such as its own statement bound to an entity.</summary>
        /// <param name="action">The action; it returns its count.</param>
        /// <param name="counted">Its count is a part of the result.</param>
        public EntityOperationPlan Call(Func<bool, CancellationToken?, Task<int>> action, bool counted = false)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));
            mSteps.Add(async (sync, token) =>
            {
                int affected = await action(sync, token);
                return counted ? affected : 0;
            });
            return this;
        }

        /// <summary>Reads the keys a select returns (its first column) and keeps them for the steps that follow.</summary>
        /// <param name="select">Builds the select.</param>
        /// <param name="counted">The number of keys is a part of the result.</param>
        /// <param name="stopWhenNone">No key: the steps that follow do not run.</param>
        public EntityOperationPlan MaterializeKeys(Func<AQueryBuilder> select, bool counted = false, bool stopWhenNone = false)
        {
            if (select == null)
                throw new ArgumentNullException(nameof(select));
            mSteps.Add(async (sync, token) =>
            {
                var keys = new List<object>();
                using (SqlDbQuery query = Query(select(), true))
                {
                    if (sync)
                        query.ExecuteReader();
                    else
                        await query.ExecuteReaderAsync(token);
                    while (sync ? query.ReadNext() : await query.ReadNextAsync(token))
                        keys.Add(query.GetValue<object>(0));
                }
                mKeys = keys;
                mStopped = stopWhenNone && keys.Count == 0;
                return counted ? keys.Count : 0;
            });
            return this;
        }

        /// <summary>
        /// Executes a statement for each batch of the materialized keys, so that a list of keys stays well under the
        /// smallest limit of a driver.
        /// </summary>
        /// <param name="size">The most keys in one batch.</param>
        /// <param name="template">Builds the statement of one batch.</param>
        /// <param name="counted">Its counts of affected rows are a part of the result.</param>
        public EntityOperationPlan ForEachBatch(int size, Func<IReadOnlyList<object>, AQueryBuilder> template, bool counted = false)
        {
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(size));
            if (template == null)
                throw new ArgumentNullException(nameof(template));
            mSteps.Add(async (sync, token) =>
            {
                if (mKeys == null)
                    throw new InvalidOperationException("A batch step needs the keys of an earlier step");
                int affected = 0;
                for (int start = 0; start < mKeys.Count; start += size)
                {
                    List<object> batch = mKeys.GetRange(start, Math.Min(size, mKeys.Count - start));
                    affected += await ExecuteNoData(template(batch), false, sync, token);
                }
                return counted ? affected : 0;
            });
            return this;
        }

        /// <summary>Runs the steps; returns the sum of the counts of the steps that count.</summary>
        public int Run() => Run(true, null).GetAwaiter().GetResult();

        /// <summary>Asynchronous version of <see cref="Run()"/>.</summary>
        /// <param name="token"></param>
        public Task<int> RunAsync(CancellationToken? token) => Run(false, token);

        private async Task<int> Run(bool sync, CancellationToken? token)
        {
            mKeys = null;
            mStopped = false;
            if (!mInTransaction)
                return await RunSteps(sync, token);

            using (SqlDbTransaction transaction = mConnection.BeginTransaction())
            {
                int result = await RunSteps(sync, token);
                if (sync)
                    transaction.Commit();
                else
                    await transaction.CommitAsync();
                return result;
            }
        }

        private async Task<int> RunSteps(bool sync, CancellationToken? token)
        {
            int result = 0;
            foreach (StepAction step in mSteps)
            {
                if (mStopped)
                    break;
                result += await step(sync, token);
            }
            return result;
        }

        private async Task<int> ExecuteNoData(AQueryBuilder statement, bool callerParameters, bool sync, CancellationToken? token)
        {
            using (SqlDbQuery query = Query(statement, callerParameters))
                return sync ? query.ExecuteNoData() : await query.ExecuteNoDataAsync(token);
        }

        // The query of a step: the statement compiled, its values bound by the compile, and, where the step holds the
        // caller's condition or values, the parameters the caller bound by name (decision 2 of the Phase 5 plan).
        private SqlDbQuery Query(AQueryBuilder statement, bool callerParameters)
        {
            SqlDbQuery query = mConnection.GetQuery(statement);
            if (callerParameters && mCallerParameters != null)
                query.CopyParametersFrom(mCallerParameters, callerBoundOnly: true);
            return query;
        }
    }
}
