using System;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The query to insert an entity to the DB.
    ///
    /// Use <see cref="EntityConnectionExtension.GetInsertEntityQuery(SqlDbConnection, System.Type, bool)"/>
    /// to get an instance of this object.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class InsertEntityQuery : ModifyEntityQuery
    {
        private readonly InsertEntityQueryBuilder mInsertBuilder;

        internal InsertEntityQuery(SqlDbQuery query, InsertEntityQueryBuilder builder) : base(query, builder)
        {
            mInsertBuilder = builder;
            mBinder = builder.Binder;
        }

        [DocgenIgnore]
        public override bool IsInsert => !mInsertBuilder.IgnoreAutoIncrement;

        /// <summary>
        /// Inserts the entity and then, if it owns dynamic properties, its property rows.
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

        // Inserts every current property of a freshly-inserted entity's bag - as one combined
        // multi-statement command - then accepts the bag's changes (resetting tracking and clearing
        // the new flag). A no-op when the entity has no bag.
        private void SaveDynamicProperties(object entity)
        {
            (DynamicPropertyBag bag, EntityOperationPlan plan) = PrepareInsert(entity);
            plan?.Run();
            bag?.AcceptChanges();
        }

        private async Task SaveDynamicPropertiesAsync(object entity, CancellationToken? token)
        {
            (DynamicPropertyBag bag, EntityOperationPlan plan) = PrepareInsert(entity);
            if (plan != null)
                await plan.RunAsync(token);
            bag?.AcceptChanges();
        }

        // Returns (bag, plan): the bag whose changes to accept after execution, and the plan that inserts its property
        // rows (null when there is nothing to insert). Both null == nothing to do. Throws (e.g. NoPrimaryKeyInTable) if
        // the entity's side table cannot be resolved.
        private (DynamicPropertyBag bag, EntityOperationPlan plan) PrepareInsert(object entity)
        {
            EntityDescriptor descriptor = EntityQueryBuilder.Descriptor;
            DynamicPropertyBag bag = DynamicPropertiesSaver.GetBag(descriptor, entity);
            if (bag == null)
                return (null, null);

            DynamicPropertiesSaver.RequireNewBag(bag);

            SqlDbConnection connection = mQuery.Connection;
            AQueryBuilder rows = DynamicPropertiesPlanner.InsertRows(connection, descriptor, descriptor.PrimaryKey.PropertyAccessor.GetValue(entity), bag);
            return (bag, rows == null ? null : new EntityOperationPlan(connection).Execute(() => rows));
        }
    }

    /// <summary>
    /// The query to insert the result of entity select query into another entity.
    ///
    /// Use <see cref="EntityConnectionExtension.GetInsertSelectEntityQuery(SqlDbConnection, Type, SelectEntitiesQueryBase, bool, string[])"/>
    /// to get an instance of the query.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class InsertSelectEntityQuery : EntityQuery
    {
        private readonly Type mType;
        private readonly SelectEntitiesQueryBase mSelect;

        internal InsertSelectEntityQuery(SqlDbQuery query, Type type, SelectEntitiesQueryBase selectQuery, bool ignoreAutoIncrement, string[] includeOnlyProperties) : base(query, new InsertSelectEntityQueryBuilder(type, query.Connection, selectQuery.SelectBuilder, ignoreAutoIncrement, includeOnlyProperties))
        {
            mType = type;
            mSelect = selectQuery;
        }

        public override void PrepareQuery()
        {
            // the select is compiled into the insert with its values; the condition being written on it goes in too
            mSelect.PushPendingConditions();
            base.PrepareQuery();

            if (mQuery.Connection.GetLanguageSpecifics().AutoincrementReturnedAs == SqlDbLanguageSpecifics.AutoincrementReturnStyle.Parameter)
                mQuery.BindOutput("id", AllEntities.Get(mType).TableDescriptor.PrimaryKey.DbType);
        }
    }
}
