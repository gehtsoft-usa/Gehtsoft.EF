using System;
using System.Threading;
using System.Threading.Tasks;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The base class for all queries with a condition.
    ///
    /// This is a base abstract base class. Use <see cref="MultiUpdateEntityQuery"/>, <see cref="MultiDeleteEntityQuery"/>,
    /// <see cref="SelectEntitiesQueryBase"/>, <see cref="SelectEntitiesCountQuery"/> or <see cref="SelectEntitiesQuery"/>
    /// instead.
    ///
    /// The object instance must be disposed after use. Some databases requires the query to be disposed before the next query may be executed.
    /// </summary>
    public class ConditionEntityQueryBase : EntityQuery
    {
        private int mAutoParam = 1;

        /// <summary>
        /// The prefix for the parameters.
        /// </summary>
        public string WhereParamPrefix { get; set; } = QueryNames.Placeholder("auto") + "_";

        protected internal string NextParam => $"{WhereParamPrefix}{mAutoParam++}";

        internal readonly EntityQueryWithWhereBuilder mConditionQueryBuilder;

        internal EntityQueryWithWhereBuilder ConditionQueryBuilder => mConditionQueryBuilder;

        /// <summary>
        /// The where condition.
        /// </summary>
        public EntityQueryConditionBuilder Where { get; protected set; }

        protected virtual bool IsReader => false;

        internal ConditionEntityQueryBase(SqlDbQuery query, EntityQueryWithWhereBuilder builder) : base(query, builder)
        {
            mConditionQueryBuilder = builder;
            Where = new EntityQueryConditionBuilder(this, builder.Where);
        }

        protected bool Executed { get; set; } = false;

        [DocgenIgnore]
        public override int Execute()
        {
            PrepareQuery();
            if (IsReader)
                mQuery.ExecuteReader();
            else
                RowsAffected = mQuery.ExecuteNoData();
            Executed = true;
            return RowsAffected;
        }

        [DocgenIgnore]
        public override async Task<int> ExecuteAsync(CancellationToken? token = null)
        {
            PrepareQuery();
            if (IsReader)
                await mQuery.ExecuteReaderAsync(token);
            else
                RowsAffected = await mQuery.ExecuteNoDataAsync(token);
            Executed = true;
            return RowsAffected;
        }

        internal EntityQueryWithWhereBuilder.EntityQueryItem GetItem(string path)
        {
            return mConditionQueryBuilder.FindPath(path);
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            base.PrepareQuery();
        }

        internal EntityQueryWithWhereBuilder.EntityQueryItem GetItem(Type type, string property, int occurrence = 0)
        {
            return mConditionQueryBuilder.FindItem(property, type, occurrence);
        }

        /// <summary>
        /// The reference to an entity property in the query
        /// </summary>
        public class InQueryName : IInQueryFieldReference
        {
            internal EntityQueryWithWhereBuilder.EntityQueryItem Item { get; }

            /// <summary>
            /// The path to the property for them query root
            /// </summary>
            public string Path => Item.Path;

            /// <summary>
            /// Alias of the field in the query.
            /// </summary>
            public string Alias { get; }

            /// <summary>
            /// The expression of the property, for an expression of this query or of a subquery of it.
            ///
            /// Use it with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink]. It names the
            /// entity occurrence of this query, not its alias.
            /// </summary>
            public SqlExpr Expression => new SqlColumnRef(Item.QueryEntity.Source, Item.Column);

            internal InQueryName(EntityQueryWithWhereBuilder.EntityQueryItem item, string alias)
            {
                if (alias == null)
                    Alias = $"{Item.QueryEntity.Alias}.{Item.Column.Name}";

                Alias = alias;
                Item = item;
            }
        }

        /// <summary>
        /// Gets the reference by the property path.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public InQueryName GetReference(string path) => GetReference(mConditionQueryBuilder.FindPath(path));

        /// <summary>
        /// Gets the reference of the specified property of the first occurrence of the specified type.
        /// </summary>
        /// <param name="type"></param>
        /// <param name="property"></param>
        /// <returns></returns>
        public InQueryName GetReference(Type type, string property) => GetReference(type, 0, property);

        /// <summary>
        /// Gets the reference of the specified property of the specified occurrence of the specified type.
        ///
        /// Use this method when the entity is included into the query more than once.
        /// </summary>
        /// <param name="type"></param>
        /// <param name="occurence"></param>
        /// <param name="property"></param>
        /// <returns></returns>
        public InQueryName GetReference(Type type, int occurence, string property) => GetReference(mConditionQueryBuilder.FindItem(property, type, occurence));

        internal InQueryName GetReference(EntityQueryWithWhereBuilder.EntityQueryItem queryItem)
        {
            string alias = mConditionQueryBuilder.GetAlias(queryItem);
            return new InQueryName(queryItem, alias);
        }

        internal void CopyParametersFrom(SelectEntitiesQueryBase query) => mQuery.CopyParametersFrom(query.mQuery);

        /// <summary>
        /// Embeds an entity select into this query (Phase 4, step 4): its statement as it is now, with the conditions
        /// being written pushed; its values travel in the statement. Until Phase 5 the parameters bound on it by name
        /// (the eager binding of its dynamic-property conditions, or the caller's own) are copied here, and only those.
        /// <paramref name="text"/> is its text, which the callers still check as they checked the text they embedded.
        /// </summary>
        internal SqlQueryStatement Embed(SelectEntitiesQueryBase query, out string text)
        {
            query.PushPendingConditions();
            CopyParametersFrom(query);
            AQueryBuilder inner = query.EntityQueryBuilder.QueryBuilder;
            SqlQueryStatement statement = inner.EmbeddedStatement();
            inner.PrepareQuery();
            text = inner.Query;
            return statement;
        }
    }
}