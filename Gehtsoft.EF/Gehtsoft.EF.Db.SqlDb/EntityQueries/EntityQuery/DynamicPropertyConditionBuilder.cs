using System;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The intermediate builder returned by <see cref="EntityQueryConditionBuilderDynamicPropertiesExtension.DynamicPropertyOf{T}(EntityQueryConditionBuilder, string, int)"/>.
    ///
    /// It collects the comparison operator and value for a single dynamic-property predicate and adds the comparison
    /// of the property with the value to the condition. When the query is compiled, the comparison becomes a subquery
    /// on the owner (the owner's key is in the owners of the property with the name and a matching value), or a
    /// comparison of the joined value column when the query reads the property in its resultset, order, groups or
    /// having. It composes with the ordinary And/Or/Not of the condition builder.
    /// </summary>
    public sealed class DynamicPropertyConditionBuilder
    {
        private readonly SingleEntityQueryConditionBuilder mSingle;
        private readonly Type mEntityType;
        private readonly string mPropertyName;
        private readonly int mOccurrence;

        internal DynamicPropertyConditionBuilder(SingleEntityQueryConditionBuilder single, Type entityType, string propertyName, int occurrence)
        {
            mSingle = single;
            mEntityType = entityType;
            mPropertyName = propertyName;
            mOccurrence = occurrence;
        }

        /// <summary>Property value equals the value.</summary>
        public SingleEntityQueryConditionBuilder Eq(object value) => Apply(CmpOp.Eq, value);

        /// <summary>Property value does not equal the value (the property must be set).</summary>
        public SingleEntityQueryConditionBuilder Neq(object value) => Apply(CmpOp.Neq, value);

        /// <summary>Property value is greater than the value.</summary>
        public SingleEntityQueryConditionBuilder Gt(object value) => Apply(CmpOp.Gt, value);

        /// <summary>Property value is greater than or equal to the value.</summary>
        public SingleEntityQueryConditionBuilder Ge(object value) => Apply(CmpOp.Ge, value);

        /// <summary>Property value is less than the value.</summary>
        public SingleEntityQueryConditionBuilder Ls(object value) => Apply(CmpOp.Ls, value);

        /// <summary>Property value is less than or equal to the value.</summary>
        public SingleEntityQueryConditionBuilder Le(object value) => Apply(CmpOp.Le, value);

        /// <summary>Property value is like the pattern.</summary>
        public SingleEntityQueryConditionBuilder Like(string value) => Apply(CmpOp.Like, value);

        /// <summary>
        /// The owner does not have the property.
        ///
        /// The property is absent when the owner has no value of it of any type. The check has two values only, so
        /// it gives the same owners wherever it stands: negated, it is the same as [c]NotNull[/c].
        /// </summary>
        public SingleEntityQueryConditionBuilder IsNull() => Presence(true);

        /// <summary>
        /// The owner has the property, a value of any type.
        /// </summary>
        public SingleEntityQueryConditionBuilder NotNull() => Presence(false);

        // owner NOT IN / IN (SELECT owner FROM props WHERE name = @name): a plain condition of the model, no type to
        // choose a value column by, so nothing to lower (DESIGN.md §7.1, the absence check)
        private SingleEntityQueryConditionBuilder Presence(bool absent)
        {
            if (mPropertyName == null)
                throw new InvalidOperationException("The name of the dynamic property is not set");
            SqlExpr ownerKey = DynamicPropertyReferences.OwnerKey(mSingle.Builder.BaseQuery.Where, mEntityType, mOccurrence, out TableDescriptor side);
            return mSingle.Expression(DynamicPropertyLowering.OwnersWithName(ownerKey, side, new SqlValue(mPropertyName, System.Data.DbType.String), absent));
        }

        private SingleEntityQueryConditionBuilder Apply(CmpOp op, object value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            // the value column and the stored form of the value, chosen by the value (Phase 5 plan, rule 5)
            (DynamicPropertyValueType valueType, string _, object encoded) = DynamicPropertiesValueMapper.Encode(value);
            SqlDynamicPropertyRef reference = DynamicPropertyReferences.Of(mSingle.Builder.BaseQuery.Where, mEntityType, mPropertyName, mOccurrence, valueType);

            // property op value; the lowering makes it a subquery on the owner, or a comparison of the joined column
            // when the query reads the property elsewhere. The And/Or/Not the caller chose is carried by mSingle.
            return mSingle.Expression(reference).Is(op).Value(encoded);
        }
    }

    /// <summary>The references to dynamic properties the fluent API makes (Phase 5).</summary>
    internal static class DynamicPropertyReferences
    {
        /// <summary>
        /// A reference to a dynamic property of an occurrence of an entity of the query; the builder of the query is
        /// marked, so the statements it builds are lowered.
        /// </summary>
        public static SqlDynamicPropertyRef Of(EntityQueryConditionBuilder where, Type entityType, string name, int occurrence, DynamicPropertyValueType type)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            SqlExpr ownerKey = OwnerKey(where, entityType, occurrence, out TableDescriptor side);
            where.BaseQuery.EntityQueryBuilder.QueryBuilder.NeedsLowering = true;
            return new SqlDynamicPropertyRef(ownerKey, side, name, type, side[ColumnIdFor(type)]);
        }

        /// <summary>The identifier of the value column of the side table that stores a value type.</summary>
        internal static string ColumnIdFor(DynamicPropertyValueType type)
        {
            switch (type)
            {
                case DynamicPropertyValueType.String:
                    return DynamicPropertiesTableBuilder.StringValueColumnId;
                case DynamicPropertyValueType.Real:
                    return DynamicPropertiesTableBuilder.RealValueColumnId;
                default:
                    // Integer, Long, Boolean, DateTime are all stored in v_int.
                    return DynamicPropertiesTableBuilder.IntValueColumnId;
            }
        }

        /// <summary>
        /// The primary key of an occurrence of an owner in the query, as a reference to its source, and the side table
        /// of its dynamic properties.
        /// </summary>
        public static SqlExpr OwnerKey(EntityQueryConditionBuilder where, Type entityType, int occurrence, out TableDescriptor side)
        {
            EntityDescriptor descriptor = AllEntities.Get(entityType);
            side = descriptor.DynamicPropertiesTable;
            if (side == null)
                throw new InvalidOperationException($"The entity '{entityType.FullName}' does not own a dynamic property set");

            string key = descriptor.PrimaryKey.ID;
            if (!where.BaseWhere.EntityInfoProvider.TryResolveColumn(entityType, occurrence, key, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity))
                throw new EfSqlException(EfExceptionCode.ColumnNotFound, key);
            return where.BaseWhere.ConditionBuilder.ColumnExpression(AggFn.None, entity, column);
        }
    }

    /// <summary>
    /// Extension methods that start a dynamic-property predicate in an entity query condition.
    /// </summary>
    public static class EntityQueryConditionBuilderDynamicPropertiesExtension
    {
        /// <summary>
        /// Starts a dynamic-property predicate, connected to the other conditions with logical and.
        /// </summary>
        /// <typeparam name="T">The entity type that owns the dynamic property.</typeparam>
        /// <param name="builder"></param>
        /// <param name="name">The dynamic property name.</param>
        /// <param name="occurrence">The occurrence of the entity in the query.</param>
        public static DynamicPropertyConditionBuilder DynamicPropertyOf<T>(this EntityQueryConditionBuilder builder, string name, int occurrence = 0)
        {
            SingleEntityQueryConditionBuilder single = new SingleEntityQueryConditionBuilder(LogOp.And, builder);
            return new DynamicPropertyConditionBuilder(single, typeof(T), name, occurrence);
        }

        /// <summary>
        /// Continues a dynamic-property predicate on a condition started with `And`/`Or`/`AndNot`/`OrNot`.
        /// </summary>
        /// <typeparam name="T">The entity type that owns the dynamic property.</typeparam>
        /// <param name="single"></param>
        /// <param name="name">The dynamic property name.</param>
        /// <param name="occurrence">The occurrence of the entity in the query.</param>
        public static DynamicPropertyConditionBuilder DynamicPropertyOf<T>(this SingleEntityQueryConditionBuilder single, string name, int occurrence = 0)
            => new DynamicPropertyConditionBuilder(single, typeof(T), name, occurrence);
    }
}
