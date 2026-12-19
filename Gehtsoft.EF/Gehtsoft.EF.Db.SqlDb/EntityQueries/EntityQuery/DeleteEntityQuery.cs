using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The class to delete an entity.
    ///
    /// Use <see cref="EntityConnectionExtension.GetDeleteEntityQuery(SqlDbConnection, System.Type)"/>
    /// to get the instance of this class.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class DeleteEntityQuery : ModifyEntityQuery
    {
        internal DeleteEntityQuery(SqlDbQuery query, DeleteEntityQueryBuilder builder) : base(query, builder)
        {
            builder.PrepareBinder();
            mBinder = builder.Binder;
        }

        [DocgenIgnore]
        public override bool IsInsert => false;

        /// <summary>
        /// <para>Deletes the entity - first its dynamic property rows (if any), then the entity row.</para>
        /// <para>For an entity with dynamic properties both deletes run in one transaction (nested in the
        /// active transaction, if any), so when the entity row cannot be deleted (for example, another table
        /// still references it by a foreign key) its dynamic property rows stay too.</para>
        /// </summary>
        /// <param name="entity"></param>
        public override void Execute(object entity)
        {
            if (!EntityQueryBuilder.Descriptor.HasDynamicProperties)
            {
                base.Execute(entity);
                return;
            }
            Plan(entity).Run();
        }

        /// <summary>
        /// Asynchronous version of <see cref="Execute(object)"/>.
        /// </summary>
        /// <param name="entity"></param>
        /// <param name="token"></param>
        public override async Task ExecuteAsync(object entity, CancellationToken? token = null)
        {
            if (!EntityQueryBuilder.Descriptor.HasDynamicProperties)
            {
                await base.ExecuteAsync(entity, token);
                return;
            }
            await Plan(entity).RunAsync(token);
        }

        // In a transaction: the property rows of the entity (whether its bag was ever read or not), then the entity row.
        private EntityOperationPlan Plan(object entity)
        {
            EntityDescriptor descriptor = EntityQueryBuilder.Descriptor;
            SqlDbConnection connection = mQuery.Connection;
            object ownerKey = descriptor.PrimaryKey.PropertyAccessor.GetValue(entity);
            return new EntityOperationPlan(connection)
                .InTransaction()
                .Execute(() => DynamicPropertiesPlanner.DeleteRows(connection, descriptor, ownerKey))
                .Call(async (sync, token) =>
                {
                    if (sync)
                        base.Execute(entity);
                    else
                        await base.ExecuteAsync(entity, token);
                    return 0;
                });
        }
    }
}
