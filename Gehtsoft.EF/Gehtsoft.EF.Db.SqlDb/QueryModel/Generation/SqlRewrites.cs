using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// Tree passes of the standard generator (Phase 1, step 5). Each works on one statement (nested statements are
    /// rewritten when they are rendered), never changes its input, and returns the same instance when it has
    /// nothing to do. A rewritten statement shares the sources of the original, so references stay valid, and a
    /// changed result column is a copy linked to the original one.
    /// </summary>
    internal static class SqlRewrites
    {
        /// <summary>
        /// The statement with every expression of its own replaced by <paramref name="map"/> (the flag says whether
        /// the slot expects a condition), or the same instance when no expression changed.
        /// </summary>
        public static SqlStatement MapExpressions(SqlStatement statement, Func<SqlExpr, bool, SqlExpr> map)
        {
            switch (statement)
            {
                case SqlSelect select:
                    return MapSelect(select, map);
                case SqlUpdate update:
                    return MapUpdate(update, map);
                case SqlDelete delete:
                    return MapDelete(delete, map);
                case SqlInsert insert:
                    return MapInsert(insert, map);
                default:
                    return statement;   // a union or a batch has no expressions of its own
            }
        }

        private static SqlExpr Apply(SqlExpr expr, bool condition, Func<SqlExpr, bool, SqlExpr> map, ref bool changed)
        {
            if (expr == null)
                return null;
            SqlExpr result = map(expr, condition);
            if (!ReferenceEquals(result, expr))
                changed = true;
            return result;
        }

        private static SqlSelect MapSelect(SqlSelect select, Func<SqlExpr, bool, SqlExpr> map)
        {
            bool changed = false;
            var on = select.From.Select(item => Apply(item.On, true, map, ref changed)).ToList();
            var columns = select.Columns.Select(c => Apply(c.Expression, false, map, ref changed)).ToList();
            SqlExpr where = Apply(select.Where, true, map, ref changed);
            var groupBy = select.GroupBy.Select(g => Apply(g, false, map, ref changed)).ToList();
            SqlExpr having = Apply(select.Having, true, map, ref changed);
            var orderBy = select.OrderBy.Select(o => Apply(o.Expression, false, map, ref changed)).ToList();
            if (!changed)
                return select;

            SqlSelect result = CopyShape(select);
            for (int i = 0; i < select.From.Count; i++)
                result.From.Add(ReferenceEquals(on[i], select.From[i].On) ? select.From[i] : select.From[i].WithOn(on[i]));
            for (int i = 0; i < select.Columns.Count; i++)
                result.Columns.Add(ReferenceEquals(columns[i], select.Columns[i].Expression) ? select.Columns[i] : select.Columns[i].Copy(columns[i]));
            result.Where = where;
            result.GroupBy.AddRange(groupBy);
            result.Having = having;
            for (int i = 0; i < select.OrderBy.Count; i++)
                result.OrderBy.Add(ReferenceEquals(orderBy[i], select.OrderBy[i].Expression) ? select.OrderBy[i] : new SqlOrderItem(orderBy[i], select.OrderBy[i].Direction));
            return result;
        }

        // A new select with the CTEs, DISTINCT and paging of the original; the caller fills the rest. A dialect copies
        // a nested select before it is rendered (and lowered): the copy keeps the mark of the original (Phase 5).
        private static SqlSelect CopyShape(SqlSelect select)
        {
            var result = new SqlSelect
            {
                Distinct = select.Distinct,
                Skip = select.Skip,
                Limit = select.Limit,
                Marks = select.Marks,
            };
            result.With.AddRange(select.With);
            return result;
        }

        /// <summary>
        /// The query without its ORDER BY when it is a select that is not paged, for a dialect that takes no order in an
        /// embedded query (the order of the rows of an embedded query means nothing to the query that embeds it).
        /// </summary>
        internal static SqlQueryStatement WithoutOrderUnlessPaged(SqlQueryStatement query)
        {
            if (!(query is SqlSelect select) || select.OrderBy.Count == 0 || select.Limit > 0 || select.Skip > 0)
                return query;
            SqlSelect copy = CopySelect(select);
            copy.OrderBy.Clear();
            return copy;
        }

        /// <summary>A new select with everything of the original (the same items, sources and expressions).</summary>
        internal static SqlSelect CopySelect(SqlSelect select)
        {
            SqlSelect result = CopyShape(select);
            result.From.AddRange(select.From);
            result.Columns.AddRange(select.Columns);
            result.Where = select.Where;
            result.GroupBy.AddRange(select.GroupBy);
            result.Having = select.Having;
            result.OrderBy.AddRange(select.OrderBy);
            return result;
        }

        private static SqlUpdate MapUpdate(SqlUpdate update, Func<SqlExpr, bool, SqlExpr> map)
        {
            bool changed = false;
            var values = update.Set.Select(a => Apply(a.Value, false, map, ref changed)).ToList();
            SqlExpr where = Apply(update.Where, true, map, ref changed);
            if (!changed)
                return update;
            var result = new SqlUpdate(update.Target) { Where = where, Marks = update.Marks };
            for (int i = 0; i < update.Set.Count; i++)
                result.Set.Add(ReferenceEquals(values[i], update.Set[i].Value) ? update.Set[i] : new SqlAssignment(update.Set[i].Column, values[i]));
            return result;
        }

        private static SqlDelete MapDelete(SqlDelete delete, Func<SqlExpr, bool, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr where = Apply(delete.Where, true, map, ref changed);
            return changed ? new SqlDelete(delete.Target) { Where = where, Marks = delete.Marks } : delete;
        }

        private static SqlInsert MapInsert(SqlInsert insert, Func<SqlExpr, bool, SqlExpr> map)
        {
            bool changed = false;
            var values = insert.Values.Select(a => Apply(a.Value, false, map, ref changed)).ToList();
            if (!changed)
                return insert;
            var result = new SqlInsert(insert.Target) { Source = insert.Source, IdentityMode = insert.IdentityMode, ReturnGeneratedKey = insert.ReturnGeneratedKey };
            result.SourceColumns.AddRange(insert.SourceColumns);
            for (int i = 0; i < insert.Values.Count; i++)
                result.Values.Add(ReferenceEquals(values[i], insert.Values[i].Value) ? insert.Values[i] : new SqlAssignment(insert.Values[i].Column, values[i]));
            return result;
        }

        // ---- logical nodes ---------------------------------------------------------------------------------

        /// <summary>
        /// Lowers the logical nodes of the statement by the pass they name, or returns the statement when it holds none
        /// itself (a nested statement is lowered when it is rendered, by its own mark).
        /// </summary>
        public static SqlStatement LowerLogicalNodes(SqlStatement statement)
        {
            foreach (SqlExpr root in statement.OwnExpressions())
            {
                ISqlLowering lowering = LoweringOf(root);
                if (lowering != null)
                    return lowering.Lower(statement);
            }
            return statement;
        }

        /// <summary>
        /// The condition with its logical nodes lowered as a condition read on its own, outside any statement; null for null.
        /// </summary>
        public static SqlExpr LowerCondition(SqlExpr condition)
        {
            ISqlLowering lowering = LoweringOf(condition);
            return lowering == null ? condition : lowering.LowerCondition(condition);
        }

        // The pass of the first logical node of the expression, or null when it has none.
        private static ISqlLowering LoweringOf(SqlExpr expression)
        {
            foreach (SqlExpr node in SqlWalk.Expressions(expression))
                if (node is SqlLoweredExpr logical)
                    return logical.Lowering;
            return null;
        }

        // ---- GROUP BY completion -------------------------------------------------------------------------

        /// <summary>
        /// Where the dialect needs every non-aggregate result column in GROUP BY, adds the missing ones; as today,
        /// only for a query that has a GROUP BY and an aggregate. Compares by structure.
        /// </summary>
        public static SqlStatement CompleteGroupBy(SqlStatement statement, SqlDbLanguageSpecifics specifics)
        {
            if (!(statement is SqlSelect select) || !specifics.AllNonAggregatesInGroupBy || select.GroupBy.Count == 0)
                return statement;
            if (!select.Columns.Any(c => c.Expression != null && c.Expression.HasAggregate))
                return statement;
            var missing = new List<SqlExpr>();
            foreach (SqlResultColumn column in select.Columns)
            {
                SqlExpr e = column.Expression;
                if (e == null || e.HasAggregate || select.GroupBy.Contains(e) || missing.Contains(e))
                    continue;
                missing.Add(e);
            }
            if (missing.Count == 0)
                return statement;
            SqlSelect result = CopySelect(select);
            result.GroupBy.AddRange(missing);
            return result;
        }

        // ---- boolean normalisation (Phase 0, spike B) ------------------------------------------------------

        /// <summary>
        /// A bool value where a condition is expected becomes <c>(value = @true)</c>; a condition where a value is
        /// expected becomes <c>CASE WHEN condition THEN @true ELSE @false END</c>, unless the dialect takes a
        /// condition as a value. The bool constants are bound values: the driver encodes them (Oracle stores
        /// 'true' / 'false').
        /// </summary>
        public static SqlStatement NormalizeBooleans(SqlStatement statement, bool booleanIsValue) =>
            MapExpressions(statement, (expr, condition) => Normalize(expr, condition, booleanIsValue));

        internal static SqlExpr Normalize(SqlExpr expr, bool condition, bool booleanIsValue)
        {
            SqlExpr e = NormalizeChildren(expr, booleanIsValue);

            if (condition)
            {
                if (!e.IsCondition && e.DbType == DbType.Boolean)
                    return new SqlBinary(SqlBinaryOp.Eq, e, new SqlValue(true, DbType.Boolean));
                return e;
            }

            if (e is SqlLiteral literal && literal.Value is bool b)
                return new SqlValue(b, DbType.Boolean);
            if (e.IsCondition && !booleanIsValue)
                return new SqlCase(new[] { (e, (SqlExpr)new SqlValue(true, DbType.Boolean)) }, new SqlValue(false, DbType.Boolean));
            return e;
        }

        private static SqlExpr NormalizeChildren(SqlExpr expr, bool booleanIsValue)
        {
            switch (expr)
            {
                case SqlLogical logical:
                    return logical.MapChildren(o => Normalize(o, true, booleanIsValue));
                case SqlNot not:
                    return not.MapChildren(o => Normalize(o, true, booleanIsValue));
                case SqlCase sqlCase:
                {
                    bool changed = false;
                    var whens = new List<(SqlExpr When, SqlExpr Then)>(sqlCase.Whens.Count);
                    foreach (var (when, then) in sqlCase.Whens)
                    {
                        SqlExpr w = Normalize(when, true, booleanIsValue), t = Normalize(then, false, booleanIsValue);
                        changed |= !ReferenceEquals(w, when) || !ReferenceEquals(t, then);
                        whens.Add((w, t));
                    }
                    SqlExpr otherwise = sqlCase.Else == null ? null : Normalize(sqlCase.Else, false, booleanIsValue);
                    changed |= !ReferenceEquals(otherwise, sqlCase.Else);
                    return changed ? new SqlCase(whens, otherwise) : sqlCase;
                }
                default:
                    return expr.MapChildren(c => Normalize(c, false, booleanIsValue));
            }
        }

        // ---- geometry values -------------------------------------------------------------------------------

        /// <summary>
        /// A plain value or parameter assigned to a geometry column is WKB; the column's engine type is the native
        /// spatial type, so the value is wrapped in the dialect's constructor. This is the only place that does it:
        /// the insert and update builders assign the plain parameter. An expression of another kind is left as is.
        /// </summary>
        public static SqlStatement WrapGeometryValues(SqlStatement statement)
        {
            IList<SqlAssignment> assignments;
            if (statement is SqlInsert insert)
                assignments = insert.Values;
            else if (statement is SqlUpdate update)
                assignments = update.Set;
            else
                return statement;
            bool any = false;
            foreach (SqlAssignment assignment in assignments)
                any |= NeedsWrap(assignment);
            if (!any)
                return statement;

            var byValue = new Dictionary<SqlAssignment, SqlExpr>();
            foreach (SqlAssignment assignment in assignments)
                if (NeedsWrap(assignment))
                    byValue[assignment] = new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: assignment.Value, srid: assignment.Column.Geometry.Srid);

            if (statement is SqlInsert i)
            {
                var result = new SqlInsert(i.Target) { Source = i.Source, IdentityMode = i.IdentityMode, ReturnGeneratedKey = i.ReturnGeneratedKey };
                result.SourceColumns.AddRange(i.SourceColumns);
                foreach (SqlAssignment a in i.Values)
                    result.Values.Add(byValue.TryGetValue(a, out SqlExpr wrapped) ? new SqlAssignment(a.Column, wrapped) : a);
                return result;
            }
            var u = (SqlUpdate)statement;
            var updated = new SqlUpdate(u.Target) { Where = u.Where, Marks = u.Marks };
            foreach (SqlAssignment a in u.Set)
                updated.Set.Add(byValue.TryGetValue(a, out SqlExpr wrapped) ? new SqlAssignment(a.Column, wrapped) : a);
            return updated;
        }

        private static bool NeedsWrap(SqlAssignment assignment) =>
            assignment.Column.Geometry != null && (assignment.Value is SqlValue || assignment.Value is SqlParam);
    }
}
