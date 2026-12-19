using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The query to delete multiple entities by the condition.
    ///
    /// Use <see cref="EntityConnectionExtension.GetMultiDeleteEntityQuery(SqlDbConnection, System.Type)"/> to get
    /// an instance of this query.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class MultiDeleteEntityQuery : ConditionEntityQueryBase
    {
        internal MultiDeleteEntityQuery(SqlDbQuery query, DeleteEntityQueryBuilder builder) : base(query, builder)
        {
        }

        /// <summary>
        /// Prepares the command of the query.
        ///
        /// For an owner of dynamic properties whose condition does not read the property rows, the command deletes the
        /// property rows of the matched owners first (FK order) and then the owners. When the condition reads the property
        /// rows, the command is the delete of the owners alone: the execution runs commands of its own.
        /// </summary>
        public override void PrepareQuery()
        {
            if (!EntityQueryBuilder.Descriptor.HasDynamicProperties || !string.IsNullOrEmpty(mQuery.CommandText) || TakesKeysFirst())
            {
                base.PrepareQuery();
                return;
            }

            // one command of two statements over the same condition: its values are one parameter each
            MultiSqlQueryBuilder cascade = DynamicPropertiesPlanner.DeleteCascade(mQuery.Connection, EntityQueryBuilder.Descriptor,
                                                                                 mConditionQueryBuilder.Where.ConditionBuilder, mBuilder.QueryBuilder);
            cascade.PrepareQuery();
            mQuery.CommandText = cascade.Query;
            mQuery.UseCompiled(cascade.Compiled);
            // the command is set once: a change of the builder from now on would be lost (Phase 4, step 8)
            mBuilder.QueryBuilder.Freeze("the entity query is compiled");
        }

        /// <summary>
        /// Deletes the matching entities - and, for an owner of dynamic properties, their property
        /// rows first (FK order), driven by the same condition.
        /// </summary>
        public override int Execute()
        {
            if (!TakesKeysFirst())
                return base.Execute();
            return Done(KeysFirstPlan().Run());
        }

        /// <summary>
        /// Asynchronous version of <see cref="Execute"/>.
        /// </summary>
        /// <param name="token"></param>
        public override async Task<int> ExecuteAsync(CancellationToken? token = null)
        {
            if (!TakesKeysFirst())
                return await base.ExecuteAsync(token);
            return Done(await KeysFirstPlan().RunAsync(token));
        }

        // An owner of dynamic properties whose condition reads the property rows: the rows delete would destroy what the
        // condition reads, so the keys of the matched owners are read first (DynamicPropertiesPlanner.DeleteByKeys).
        private bool TakesKeysFirst()
        {
            if (!EntityQueryBuilder.Descriptor.HasDynamicProperties)
                return false;
            Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            return DynamicPropertiesPlanner.ReadsSideTable(EntityQueryBuilder.Descriptor, mConditionQueryBuilder.Where.ConditionBuilder);
        }

        private EntityOperationPlan KeysFirstPlan()
        {
            // the condition is read by the plan's statements as it is now: a change from now on would be lost
            mBuilder.QueryBuilder.Freeze("the entity query is compiled");
            return DynamicPropertiesPlanner.DeleteByKeys(mQuery.Connection, EntityQueryBuilder.Descriptor, mConditionQueryBuilder.Where.ConditionBuilder, mQuery);
        }

        private int Done(int affected)
        {
            RowsAffected = affected;
            Executed = true;
            return affected;
        }
    }
}
