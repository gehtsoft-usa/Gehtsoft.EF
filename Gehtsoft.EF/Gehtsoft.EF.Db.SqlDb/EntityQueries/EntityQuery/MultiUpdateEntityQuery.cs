using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The query to update multiple entities by the condition.
    ///
    /// Use <see cref="EntityConnectionExtension.GetMultiUpdateEntityQuery(SqlDbConnection, Type)"/> to get
    /// an instance of this query.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class MultiUpdateEntityQuery : ConditionEntityQueryBase
    {
        internal readonly UpdateEntityQueryBuilder mUpdateBuilder;
        private readonly List<(string Name, object Value)> mSetProperties = new List<(string, object)>();
        private readonly List<string> mRemoveProperties = new List<string>();
        private bool mHasOwnerColumnUpdates;

        internal MultiUpdateEntityQuery(SqlDbQuery query, UpdateEntityQueryBuilder builder) : base(query, builder)
        {
            mUpdateBuilder = builder;
        }

        /// <summary>
        /// Add the value to set to all the records for the specified property.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="propertyName"></param>
        /// <param name="value"></param>
        public void AddUpdateColumn<T>(string propertyName, T value)
        {
            mUpdateBuilder.AddUpdateColumn(propertyName);
            mQuery.BindParam(propertyName, value);
            mHasOwnerColumnUpdates = true;
        }

        /// <summary>
        /// Sets the specified property of all the records to the value of an expression.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="propertyName">The property.</param>
        /// <param name="expression">The new value.</param>
        public void AddUpdateColumn(string propertyName, Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpr expression)
        {
            if (expression == null)
                throw new ArgumentNullException(nameof(expression));
            mUpdateBuilder.AddUpdateColumn(propertyName, expression);
            mHasOwnerColumnUpdates = true;
        }

        /// <summary>
        /// Add the value to set to all the records for the specified property.
        /// </summary>
        /// <param name="propertyName"></param>
        /// <param name="rawExpression"></param>
        public void AddUpdateColumnByExpression(string propertyName, string rawExpression)
        {
            mUpdateBuilder.AddUpdateColumnByExpression(propertyName, rawExpression);
            mHasOwnerColumnUpdates = true;
        }

        /// <summary>
        /// Sets a dynamic property to <paramref name="value"/> for every matched entity (replacing any
        /// existing value). The value type must be one of the supported dynamic-property types.
        /// </summary>
        /// <param name="name"></param>
        /// <param name="value"></param>
        public void SetDynamicProperty(string name, object value)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (value == null)
                throw new ArgumentNullException(nameof(value), "Use RemoveDynamicProperty to clear a property.");
            mSetProperties.Add((name, value));
        }

        /// <summary>
        /// Removes a dynamic property from every matched entity.
        /// </summary>
        /// <param name="name"></param>
        public void RemoveDynamicProperty(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            mRemoveProperties.Add(name);
        }

        private bool HasPropertyChanges => mSetProperties.Count > 0 || mRemoveProperties.Count > 0;

        /// <summary>
        /// Updates the matching entities' columns and/or dynamic properties.
        /// </summary>
        public override int Execute()
        {
            if (!HasPropertyChanges)
                return base.Execute(); // owner columns only - one statement, any condition (incl. dynamic-property filter)
            return Done(PropertyChangesPlan().Run());
        }

        /// <summary>
        /// Asynchronous version of <see cref="Execute"/>.
        /// </summary>
        /// <param name="token"></param>
        public override async Task<int> ExecuteAsync(CancellationToken? token = null)
        {
            if (!HasPropertyChanges)
                return await base.ExecuteAsync(token);
            return Done(await PropertyChangesPlan().RunAsync(token));
        }

        // Setting or removing dynamic properties touches the property rows of every matched owner, so - like the delete by
        // a condition that reads them - the keys of the matched owners are read first, then the owner columns are updated
        // by the condition and the property changes applied by the keys (DynamicPropertiesPlanner.UpdateByKeys). The
        // condition is flushed but the owner update is not compiled here: the SET may be empty (a properties-only
        // update), which is not a valid UPDATE.
        private EntityOperationPlan PropertyChangesPlan()
        {
            Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            Func<AQueryBuilder> ownerUpdate = null;
            if (mHasOwnerColumnUpdates)
            {
                // the plan compiles the owner update when it runs: a change of the builder from now on would be lost
                mBuilder.QueryBuilder.Freeze("the entity query is compiled");
                ownerUpdate = () => mBuilder.QueryBuilder;
            }
            return DynamicPropertiesPlanner.UpdateByKeys(mQuery.Connection, EntityQueryBuilder.Descriptor, mConditionQueryBuilder.Where.ConditionBuilder, mQuery,
                                                         ownerUpdate, mSetProperties, mRemoveProperties);
        }

        private int Done(int matched)
        {
            RowsAffected = matched;
            Executed = true;
            return matched;
        }
    }
}
