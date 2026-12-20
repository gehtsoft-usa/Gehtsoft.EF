using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    internal interface IEntityInfoProvider
    {
        string Alias(string path, out DbType columnType);
        string Alias(Type type, int occurrence, string propertyName, out DbType columnType);

        /// <summary>
        /// Resolves a property to its column and the query entity it belongs to. The conditions of an entity query
        /// build their column references from it; the alias text of <see cref="Alias(string, out DbType)"/> is kept
        /// for the public string helpers. Returns <c>false</c> when the path is unknown.
        /// </summary>
        bool TryResolveColumn(string path, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);

        /// <summary>
        /// The <c>(type, occurrence, propertyName)</c> overload of
        /// <see cref="TryResolveColumn(string, out TableDescriptor.ColumnInfo, out QueryBuilderEntity)"/>.
        /// </summary>
        bool TryResolveColumn(Type type, int occurrence, string propertyName, out TableDescriptor.ColumnInfo column, out QueryBuilderEntity entity);
    }

    /// <summary>
    /// The condition of an entity query builder: the low-level condition and the resolution of the entity's properties.
    /// Its string API went in Phase 7 step 2 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md); FTS, its last user, builds nodes.
    /// </summary>
    internal class EntityConditionBuilder
    {
        public ConditionBuilder ConditionBuilder { get; }
        public IEntityInfoProvider EntityInfoProvider { get; }

        internal EntityConditionBuilder(ConditionBuilder builder, IEntityInfoProvider entityInfoProvider)
        {
            ConditionBuilder = builder;
            EntityInfoProvider = entityInfoProvider;
        }

        public override string ToString()
        {
            return ConditionBuilder.ToString();
        }
    }
}
