using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The query to update an entity.
    ///
    /// Use <see cref="EntityConnectionExtension.GetUpdateEntityQuery(SqlDbConnection, System.Type)"/> to
    /// get an instance of this object.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class UpdateEntityQuery : ModifyEntityQuery
    {
        internal UpdateEntityQuery(SqlDbQuery query, UpdateEntityQueryBuilder builder) : base(query, builder)
        {
            builder.PrepareBinder();
            mBinder = builder.Binder;
        }

        /// <summary>
        /// Updates the entity and then, if it owns dynamic properties, applies the net changes of its
        /// property bag (added / changed / removed).
        /// </summary>
        /// <param name="entity"></param>
        public override void Execute(object entity)
        {
            base.Execute(entity);
            if (EntityQueryBuilder.Descriptor.HasDynamicProperties)
                SaveDynamicProperties(entity);
        }

        /// <summary>
        /// Asynchronous version of <see cref="Execute(object)"/>.
        /// </summary>
        /// <param name="entity"></param>
        /// <param name="token"></param>
        public override async Task ExecuteAsync(object entity, CancellationToken? token = null)
        {
            await base.ExecuteAsync(entity, token);
            if (EntityQueryBuilder.Descriptor.HasDynamicProperties)
                await SaveDynamicPropertiesAsync(entity, token);
        }

        // Applies the bag's net changes as one combined command, then accepts the changes. A no-op
        // when the entity has no bag or nothing changed. (The owner update needs no read-back, so -
        // unlike insert - there is no reader to close before this runs.)
        private void SaveDynamicProperties(object entity)
        {
            (DynamicPropertyBag bag, EntityOperationPlan plan) = PrepareUpdate(entity);
            plan?.Run();
            bag?.AcceptChanges();
        }

        private async Task SaveDynamicPropertiesAsync(object entity, CancellationToken? token)
        {
            (DynamicPropertyBag bag, EntityOperationPlan plan) = PrepareUpdate(entity);
            if (plan != null)
                await plan.RunAsync(token);
            bag?.AcceptChanges();
        }

        // Returns (bag, plan): the bag whose changes to accept, and the plan that applies the net changes (added: insert,
        // changed: update, removed: delete; null when there is nothing to apply). A null bag = nothing to do; a NEW bag is
        // rejected (it belongs to an insert, and on update signals a never-loaded bag).
        private (DynamicPropertyBag bag, EntityOperationPlan plan) PrepareUpdate(object entity)
        {
            EntityDescriptor descriptor = EntityQueryBuilder.Descriptor;
            DynamicPropertyBag bag = DynamicPropertiesSaver.GetBag(descriptor, entity);
            if (bag == null)
                return (null, null);

            DynamicPropertiesSaver.RequireExistingBag(bag);

            if (!bag.AnyModified)
                return (bag, null);

            SqlDbConnection connection = mQuery.Connection;
            AQueryBuilder changes = DynamicPropertiesPlanner.ChangeRows(connection, descriptor, descriptor.PrimaryKey.PropertyAccessor.GetValue(entity), bag);
            return (bag, new EntityOperationPlan(connection).Execute(() => changes));
        }
    }
}
