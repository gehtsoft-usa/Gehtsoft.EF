using System;
using System.Collections.Generic;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The statements and plans of the operations that write the property rows of an owner of dynamic properties
    /// (CLAUDE/QUERY_MODEL/DESIGN.md section 8): insert, update and delete of one entity, and delete and update by a
    /// condition.
    /// </summary>
    /// <remarks>
    /// A delete by a condition that does not read the side table is one command: the rows of the matched owners, then the
    /// owners. A condition that reads the side table cannot be evaluated again once the rows are gone, so the keys of the
    /// matched owners are read first and both tables are deleted by them, in a transaction. An update with property
    /// changes always reads the keys first: the owner update runs by the condition, the property changes by the keys.
    /// </remarks>
    internal static class DynamicPropertiesPlanner
    {
        // Owner keys go in batches so that the IN lists stay well under the smallest driver cap. Dynamic properties are
        // for flexible storage and occasional filtering, not mass changes.
        internal const int KeyBatchSize = 50;

        // ---- the condition of an operation by a condition ----

        /// <summary>
        /// Whether the condition of the owner statement reads the side table: a dynamic property of the owner, a
        /// reference to the side table or a source of it in a nested statement, or a text leaf, which nothing can look
        /// into (decision 3 of the Phase 5 plan: such a condition always takes the way that is correct for any condition).
        /// </summary>
        public static bool ReadsSideTable(EntityDescriptor descriptor, ConditionBuilder ownerWhere)
        {
            SqlExpr condition = ownerWhere.Expression;
            return condition != null && ReadsTable(condition, descriptor.DynamicPropertiesTable);
        }

        private static bool ReadsTable(SqlExpr expression, TableDescriptor table)
        {
            foreach (SqlExpr node in SqlWalk.Expressions(expression))
            {
                switch (node)
                {
                    case SqlDynamicPropertyRef property when property.SideTable == table:
                    case SqlColumnRef reference when reference.Source.Table == table:
                    case SqlTransitionalText _:
                        return true;
                    case SqlSubquery subquery when StatementReadsTable(subquery.Query, table):
                        return true;
                }
            }
            return false;
        }

        private static bool StatementReadsTable(SqlStatement statement, TableDescriptor table)
        {
            foreach (SqlStatement nested in SqlWalk.Statements(statement))
            {
                if (nested is SqlHierarchyQuery)
                    return true;    // its source is not a FROM item: not looked into
                if (nested is SqlSelect select)
                    foreach (SqlFromItem item in select.From)
                        if (item.Source is SqlTableSource source && source.Table == table)
                            return true;
                foreach (SqlExpr root in nested.OwnExpressions())
                    if (ReadsTable(root, table))
                        return true;
            }
            return false;
        }

        /// <summary>
        /// SELECT &lt;owner&gt;.&lt;pk&gt; FROM &lt;owner&gt; WHERE &lt;the condition of the owner statement&gt;. The
        /// select takes the target source of the owner statement as its own, so the condition, whose references point
        /// at that source, is its condition as it is: the same nodes, not a copy. Each command that holds it names and
        /// binds its values when it compiles.
        /// </summary>
        public static SelectQueryBuilder MatchedIdsSelect(SqlDbConnection connection, EntityDescriptor descriptor, ConditionBuilder ownerWhere)
        {
            var owner = (SingleTableQueryWithWhereBuilder)ownerWhere.InfoProvider;
            SelectQueryBuilder idsSelect = connection.GetSelectQueryBuilder(descriptor.TableDescriptor);
            QueryBuilderEntity from = idsSelect.Entities[0];
            from.Source = owner.Target;
            from.Alias = owner.Target.TransitionalName;
            idsSelect.AddToResultset(descriptor.PrimaryKey);
            idsSelect.Where.AddExpression(LogOp.And, ownerWhere.Expression);
            // the condition holds the dynamic properties of the owner statement: lowered as the select's (Phase 5)
            idsSelect.NeedsLowering = owner.NeedsLowering;
            idsSelect.NormalizesBooleans = owner.NormalizesBooleans;
            return idsSelect;
        }

        // <column> IN (the select of matched ids), as a condition of the builder: the select is a statement nested in
        // the condition, not its text.
        private static void AddInMatchedIds(QueryWithWhereBuilder builder, TableDescriptor.ColumnInfo column, SelectQueryBuilder idsSelect)
        {
            SqlExpr operand = builder.Where.ColumnExpression(AggFn.None, null, column);
            builder.Where.AddExpression(LogOp.And, new SqlIn(operand, new SqlSubquery(idsSelect.BuildStatement(false))));
        }

        // ---- delete by a condition ----

        /// <summary>
        /// The delete by a condition that does not read the side table, as one command: the rows of the matched owners
        /// (all rows when there is no condition), then the owners (FK order). The rows delete reads the owner table, not
        /// the side table, so one command is enough.
        /// </summary>
        public static MultiSqlQueryBuilder DeleteCascade(SqlDbConnection connection, EntityDescriptor descriptor, ConditionBuilder ownerWhere, AQueryBuilder ownerDelete)
        {
            TableDescriptor propsTable = descriptor.DynamicPropertiesTable;
            DeleteQueryBuilder rowsDelete = connection.GetDeleteQueryBuilder(propsTable);
            if (!ownerWhere.IsEmpty)
                AddInMatchedIds(rowsDelete, propsTable[DynamicPropertiesTableBuilder.OwnerColumnId], MatchedIdsSelect(connection, descriptor, ownerWhere));

            var cascade = new MultiSqlQueryBuilder(connection.GetLanguageSpecifics());
            cascade.Add(rowsDelete);
            cascade.Add(ownerDelete);
            return cascade;
        }

        /// <summary>
        /// The delete by a condition that reads the side table: in a transaction, the keys of the matched owners are read
        /// first (the rows delete would destroy what the condition reads), then the rows and the owners are deleted by
        /// them. The rows go by the condition in one statement where the dialect lets a delete read its own table, by the
        /// keys otherwise (MySQL, error 1093). The result is the count of the owners deleted.
        /// </summary>
        public static EntityOperationPlan DeleteByKeys(SqlDbConnection connection, EntityDescriptor descriptor, ConditionBuilder ownerWhere, SqlDbQuery callerParameters)
        {
            TableDescriptor propsTable = descriptor.DynamicPropertiesTable;
            TableDescriptor.ColumnInfo owner = propsTable[DynamicPropertiesTableBuilder.OwnerColumnId];
            TableDescriptor.ColumnInfo pk = descriptor.PrimaryKey;

            var plan = new EntityOperationPlan(connection, callerParameters)
                .InTransaction()
                .MaterializeKeys(() => MatchedIdsSelect(connection, descriptor, ownerWhere), stopWhenNone: true);

            if (connection.GetLanguageSpecifics().SelfReferenceInDeleteAllowed)
            {
                plan.Execute(() =>
                {
                    DeleteQueryBuilder rowsDelete = connection.GetDeleteQueryBuilder(propsTable);
                    AddInMatchedIds(rowsDelete, owner, MatchedIdsSelect(connection, descriptor, ownerWhere));
                    return rowsDelete;
                }, callerParameters: true);
            }
            else
            {
                plan.ForEachBatch(KeyBatchSize, keys => DynamicPropertiesSaver.ByKeys(connection, propsTable, owner, DynamicPropertiesSaver.Keys(keys, pk.DbType)));
            }

            return plan.ForEachBatch(KeyBatchSize, keys => DynamicPropertiesSaver.ByKeys(connection, descriptor.TableDescriptor, pk, DynamicPropertiesSaver.Keys(keys, pk.DbType)), counted: true);
        }

        // ---- update by a condition ----

        /// <summary>
        /// The update by a condition with property changes: in a transaction, the keys of the matched owners are read,
        /// the owner columns (if any) are updated by the condition (before the property changes, so that a property being
        /// set cannot change what the condition matches), and the property changes are applied by the keys. The result
        /// is the count of the matched owners.
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="descriptor">The owner.</param>
        /// <param name="ownerWhere">The condition of the owner statement.</param>
        /// <param name="callerParameters">The query of the operation, which holds the parameters the caller bound by name.</param>
        /// <param name="ownerUpdate">Gives the owner update; null when no owner column changes.</param>
        /// <param name="set">The properties to set, with their values.</param>
        /// <param name="removed">The properties to remove.</param>
        public static EntityOperationPlan UpdateByKeys(SqlDbConnection connection, EntityDescriptor descriptor, ConditionBuilder ownerWhere, SqlDbQuery callerParameters,
                                                       Func<AQueryBuilder> ownerUpdate, IReadOnlyList<(string Name, object Value)> set, IReadOnlyList<string> removed)
        {
            DbType keyType = descriptor.PrimaryKey.DbType;
            var plan = new EntityOperationPlan(connection, callerParameters)
                .InTransaction()
                .MaterializeKeys(() => MatchedIdsSelect(connection, descriptor, ownerWhere), counted: true);
            if (ownerUpdate != null)
                plan.Execute(ownerUpdate, callerParameters: true);
            return plan.ForEachBatch(KeyBatchSize, keys => PropertyChanges(connection, descriptor.DynamicPropertiesTable, DynamicPropertiesSaver.Keys(keys, keyType), set, removed));
        }

        // For one batch of owners: clear every touched name (set and removed) of those owners, then insert the value of
        // each set property for each owner. A name and a value are one node each, whatever the number of owners.
        private static MultiSqlQueryBuilder PropertyChanges(SqlDbConnection connection, TableDescriptor propsTable, List<SqlValue> owners,
                                                            IReadOnlyList<(string Name, object Value)> set, IReadOnlyList<string> removed)
        {
            var names = new List<string>();
            var nameNodes = new Dictionary<string, SqlValue>(StringComparer.Ordinal);
            foreach (string name in Names(set, removed))
            {
                if (nameNodes.ContainsKey(name))
                    continue;
                names.Add(name);
                nameNodes.Add(name, DynamicPropertiesSaver.Name(name));
            }

            var multi = new MultiSqlQueryBuilder(connection.GetLanguageSpecifics());
            foreach (string name in names)
                multi.Add(DynamicPropertiesSaver.DeleteRows(connection, propsTable, owners, nameNodes[name]));
            foreach ((string name, object value) in set)
            {
                var values = DynamicPropertiesSaver.ValueColumns(propsTable, value);
                foreach (SqlValue owner in owners)
                    multi.Add(DynamicPropertiesSaver.InsertRow(connection, propsTable, owner, nameNodes[name], values));
            }
            return multi;
        }

        private static IEnumerable<string> Names(IReadOnlyList<(string Name, object Value)> set, IReadOnlyList<string> removed)
        {
            foreach ((string name, object _) in set)
                yield return name;
            foreach (string name in removed)
                yield return name;
        }

        // ---- one entity ----

        /// <summary>The insert of the properties of a new entity, as one command; null when there is none.</summary>
        public static AQueryBuilder InsertRows(SqlDbConnection connection, EntityDescriptor descriptor, object ownerKey, DynamicPropertyBag bag)
        {
            TableDescriptor propsTable = descriptor.DynamicPropertiesTable;
            SqlValue owner = DynamicPropertiesSaver.Key(propsTable, ownerKey);
            var multi = new MultiSqlQueryBuilder(connection.GetLanguageSpecifics());
            bool any = false;
            foreach ((string name, object value) in bag)
            {
                multi.Add(DynamicPropertiesSaver.InsertRow(connection, propsTable, owner, DynamicPropertiesSaver.Name(name), DynamicPropertiesSaver.ValueColumns(propsTable, value)));
                any = true;
            }
            return any ? multi : null;
        }

        /// <summary>The net changes of the bag of an entity (added, changed, removed), as one command.</summary>
        public static AQueryBuilder ChangeRows(SqlDbConnection connection, EntityDescriptor descriptor, object ownerKey, DynamicPropertyBag bag)
        {
            TableDescriptor propsTable = descriptor.DynamicPropertiesTable;
            SqlValue owner = DynamicPropertiesSaver.Key(propsTable, ownerKey);
            var multi = new MultiSqlQueryBuilder(connection.GetLanguageSpecifics());
            foreach ((string name, object value) in bag.Added)
                multi.Add(DynamicPropertiesSaver.InsertRow(connection, propsTable, owner, DynamicPropertiesSaver.Name(name), DynamicPropertiesSaver.ValueColumns(propsTable, value)));
            foreach ((string name, object value) in bag.Changed)
                multi.Add(DynamicPropertiesSaver.UpdateRow(connection, propsTable, owner, DynamicPropertiesSaver.Name(name), value));
            foreach (string name in bag.Removed)
                multi.Add(DynamicPropertiesSaver.DeleteRows(connection, propsTable, owner, DynamicPropertiesSaver.Name(name)));
            return multi;
        }

        /// <summary>The delete of every property row of an entity, whether its bag was ever read or not.</summary>
        public static AQueryBuilder DeleteRows(SqlDbConnection connection, EntityDescriptor descriptor, object ownerKey)
        {
            TableDescriptor propsTable = descriptor.DynamicPropertiesTable;
            return DynamicPropertiesSaver.DeleteRows(connection, propsTable, DynamicPropertiesSaver.Key(propsTable, ownerKey));
        }
    }
}
