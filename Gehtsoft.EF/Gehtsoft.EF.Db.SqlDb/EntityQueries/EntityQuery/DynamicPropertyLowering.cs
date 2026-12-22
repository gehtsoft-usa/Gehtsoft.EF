using System;
using System.Collections.Generic;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// Lowers the dynamic-property references of a statement (DESIGN.md §7.1, Phase 5): it returns a statement without
    /// them and never changes its input. The references name it to the generator, which calls it first for a statement its builder marked
    /// (<see cref="SqlStatement.NeedsLowering"/>); a nested statement is lowered when it is rendered, by its own mark.
    /// </summary>
    /// <remarks>
    /// Per property (owner key, name, value type), on the whole statement. In a select the side table is joined once
    /// (LEFT JOIN on the owner and the name) when the property is read anywhere but in a comparison of the WHERE with a
    /// value that is not under a NOT: in the resultset, GROUP BY, HAVING, ORDER BY, inside a larger expression or under
    /// a NOT; every reference then reads the joined column, the comparisons of the WHERE included. Otherwise each
    /// comparison of the WHERE becomes <c>owner IN (SELECT owner FROM side WHERE name = @name AND column op @value)</c>.
    /// An UPDATE or a DELETE has no FROM to join into: there a property is allowed only in a comparison of the
    /// condition, always as the subquery, the negations pushed down into it. Either way an owner without the property
    /// does not satisfy a negated comparison (an absent property is null).
    ///
    /// The lowered statement shares every node of its input that does not change: the sources, the value nodes and the
    /// result columns that do not read a property; a column that does is a copy linked to the input's column.
    /// </remarks>
    internal sealed class DynamicPropertyLowering : ISqlLowering
    {
        /// <summary>The pass the references name (<see cref="SqlDynamicPropertyRef.Lowering"/>); it has no state.</summary>
        public static readonly DynamicPropertyLowering Instance = new DynamicPropertyLowering();

        private DynamicPropertyLowering()
        {
        }

        SqlStatement ISqlLowering.Lower(SqlStatement statement) => Lower(statement);

        SqlExpr ISqlLowering.LowerCondition(SqlExpr condition) => LowerCondition(condition);

        public static SqlStatement Lower(SqlStatement statement)
        {
            switch (statement)
            {
                case SqlSelect select:
                    return LowerSelect(select);
                case SqlUpdate update:
                    return LowerUpdate(update);
                case SqlDelete delete:
                    return LowerDelete(delete);
                default:
                    // a union or an insert holds properties only in its nested selects, which carry their own mark
                    return statement;
            }
        }

        /// <summary>
        /// A condition read on its own, outside its statement (its text, for diagnostics): every comparison with a
        /// value as its subquery with the negations pushed down, as an UPDATE or a DELETE has it, and any other
        /// reference as the scalar subquery of the value, as there is no statement to join into.
        /// </summary>
        public static SqlExpr LowerCondition(SqlExpr condition) =>
            condition == null ? null : LowerWithoutJoin(condition, false, null);

        // ---- select ------------------------------------------------------------------------------------

        private static SqlSelect LowerSelect(SqlSelect select)
        {
            // the properties that are joined, in the order they are first met
            var joined = new Dictionary<SqlDynamicPropertyRef, SqlColumnRef>();
            var order = new List<SqlDynamicPropertyRef>();

            void JoinAll(SqlExpr root)
            {
                foreach (SqlExpr node in SqlWalk.Expressions(root))
                    if (node is SqlDynamicPropertyRef reference && !joined.ContainsKey(reference))
                    {
                        joined.Add(reference, null);
                        order.Add(reference);
                    }
            }

            // a comparison under a NOT is joined too: an owner without the property makes it unknown, as a column
            // that is null does, so NOT does not select the owner (DESIGN.md §7.1, Phase 5 step 3)
            void JoinOutsideComparisons(SqlExpr expression, bool negated)
            {
                if (expression == null)
                    return;
                if (IsComparisonWithValue(expression, out _, out _))
                {
                    if (negated)
                        JoinAll(expression);
                    return;
                }
                if (expression is SqlDynamicPropertyRef)
                {
                    JoinAll(expression);
                    return;
                }
                negated |= expression is SqlNot;
                foreach (SqlExpr child in expression.Children)
                    JoinOutsideComparisons(child, negated);
            }

            foreach (SqlResultColumn column in select.Columns)
                JoinAll(column.Expression);
            foreach (SqlFromItem item in select.From)
                if (item.On != null && HasReference(item.On))
                    throw new InvalidOperationException("A dynamic property cannot be used in the ON condition of a join");
            JoinOutsideComparisons(select.Where, false);
            foreach (SqlExpr expression in select.GroupBy)
                JoinAll(expression);
            JoinAll(select.Having);
            foreach (SqlOrderItem item in select.OrderBy)
                JoinAll(item.Expression);

            var result = new SqlSelect
            {
                Distinct = select.Distinct,
                Skip = select.Skip,
                Limit = select.Limit,
            };
            result.With.AddRange(select.With);
            result.From.AddRange(select.From);
            foreach (SqlDynamicPropertyRef reference in order)
            {
                // LEFT JOIN side ON side.owner = owner.pk AND side.name = @name
                var source = new SqlTableSource(reference.SideTable);
                SqlExpr on = new SqlLogical(SqlLogicalOp.And,
                    new SqlBinary(SqlBinaryOp.Eq, OwnerOf(source, reference.SideTable), reference.OwnerKey),
                    NameIs(source, reference.SideTable, reference.NameValue));
                result.From.Add(new SqlFromItem(source, TableJoinType.Left, on));
                joined[reference] = new SqlColumnRef(source, reference.ValueColumn);
            }

            SqlExpr Read(SqlExpr expression) =>
                expression is SqlDynamicPropertyRef reference ? joined[reference] : expression.MapChildren(Read);

            SqlExpr Condition(SqlExpr expression)
            {
                if (IsComparisonWithValue(expression, out SqlBinary comparison, out SqlDynamicPropertyRef reference))
                {
                    if (joined.TryGetValue(reference, out SqlColumnRef column))
                        return new SqlBinary(comparison.Op, column, comparison.Right);
                    return AsSubquery(comparison, reference);
                }
                return expression is SqlDynamicPropertyRef ? Read(expression) : expression.MapChildren(Condition);
            }

            foreach (SqlResultColumn column in select.Columns)
            {
                SqlExpr expression = column.Expression == null ? null : Read(column.Expression);
                result.Columns.Add(ReferenceEquals(expression, column.Expression) ? column : column.Copy(expression));
            }
            result.Where = select.Where == null ? null : Condition(select.Where);
            foreach (SqlExpr expression in select.GroupBy)
                result.GroupBy.Add(Read(expression));
            result.Having = select.Having == null ? null : Read(select.Having);
            foreach (SqlOrderItem item in select.OrderBy)
                result.OrderBy.Add(new SqlOrderItem(Read(item.Expression), item.Direction));
            return result;
        }

        // ---- update and delete -------------------------------------------------------------------------

        private static SqlUpdate LowerUpdate(SqlUpdate update)
        {
            var result = new SqlUpdate(update.Target);
            foreach (SqlAssignment assignment in update.Set)
            {
                if (HasReference(assignment.Value))
                    throw new InvalidOperationException("A dynamic property cannot be the new value of a column of an UPDATE");
                result.Set.Add(assignment);
            }
            result.Where = update.Where == null ? null : LowerWithoutJoin(update.Where, false, "an UPDATE");
            return result;
        }

        private static SqlDelete LowerDelete(SqlDelete delete) =>
            new SqlDelete(delete.Target) { Where = delete.Where == null ? null : LowerWithoutJoin(delete.Where, false, "a DELETE") };

        /// <summary>
        /// A condition with no FROM to join into: the condition of an UPDATE or a DELETE (<paramref name="statement"/>
        /// names it), or a condition read alone (null). The negations above a property comparison are pushed down to
        /// the comparisons (De Morgan, which holds in SQL's three-valued logic), and a negated comparison becomes
        /// <c>owner IN (SELECT owner … AND NOT (column op value))</c>: with no NOT above the subqueries, the FALSE the
        /// subquery gives for an owner without the property excludes the rows the UNKNOWN of a join would exclude.
        /// A negation over a part without a property stays as it is.
        /// </summary>
        private static SqlExpr LowerWithoutJoin(SqlExpr expression, bool negated, string statement)
        {
            if (IsComparisonWithValue(expression, out SqlBinary comparison, out SqlDynamicPropertyRef reference))
                return AsSubquery(comparison, reference, negated);
            if (!HasReference(expression))
                return negated ? new SqlNot(expression) : expression;
            switch (expression)
            {
                case SqlDynamicPropertyRef value:
                    if (statement != null)
                        throw new InvalidOperationException($"A dynamic property can be used in {statement} only in a comparison with a value");
                    return ValueSubquery(value);
                case SqlNot not:
                    return LowerWithoutJoin(not.Operand, !negated, statement);
                case SqlLogical logical when negated:
                    return new SqlLogical(logical.Op == SqlLogicalOp.And ? SqlLogicalOp.Or : SqlLogicalOp.And,
                                          logical.Operands.Select(o => LowerWithoutJoin(o, true, statement)).ToList(),
                                          logical.Parenthesized);
                default:
                    SqlExpr lowered = expression.MapChildren(e => LowerWithoutJoin(e, false, statement));
                    return negated ? new SqlNot(lowered) : lowered;
            }
        }

        // ---- the parts ---------------------------------------------------------------------------------

        // property op value, the value being anything but another property
        private static bool IsComparisonWithValue(SqlExpr expression, out SqlBinary comparison, out SqlDynamicPropertyRef reference)
        {
            comparison = expression as SqlBinary;
            reference = comparison?.Left as SqlDynamicPropertyRef;
            return reference != null && SqlBinary.IsComparison(comparison.Op) && !HasReference(comparison.Right);
        }

        private static bool HasReference(SqlExpr expression)
        {
            foreach (SqlExpr node in SqlWalk.Expressions(expression))
                if (node is SqlDynamicPropertyRef)
                    return true;
            return false;
        }

        // owner IN (SELECT side.owner FROM side WHERE side.name = @name AND side.column op @value); the comparison under
        // a NOT when it is negated
        private static SqlIn AsSubquery(SqlBinary comparison, SqlDynamicPropertyRef reference, bool negated = false)
        {
            var source = new SqlTableSource(reference.SideTable);
            SqlExpr compared = new SqlBinary(comparison.Op, new SqlColumnRef(source, reference.ValueColumn), comparison.Right);
            var select = new SqlSelect(source);
            select.Columns.Add(new SqlResultColumn(OwnerOf(source, reference.SideTable)));
            select.Where = new SqlLogical(SqlLogicalOp.And,
                NameIs(source, reference.SideTable, reference.NameValue),
                negated ? new SqlNot(compared) : compared);
            return new SqlIn(reference.OwnerKey, new SqlSubquery(select));
        }

        /// <summary>
        /// The owners that have a property of the name, a value of any type (the absence check, DESIGN.md §7.1):
        /// <c>owner IN (SELECT side.owner FROM side WHERE side.name = @name)</c>; <c>NOT IN</c> for the owners
        /// that do not. Two-valued: the key of an owner and the owner column of the side table are never null.
        /// </summary>
        public static SqlIn OwnersWithName(SqlExpr ownerKey, TableDescriptor side, SqlValue name, bool negated)
        {
            var source = new SqlTableSource(side);
            var select = new SqlSelect(source);
            select.Columns.Add(new SqlResultColumn(OwnerOf(source, side)));
            select.Where = NameIs(source, side, name);
            return new SqlIn(ownerKey, new SqlSubquery(select), negated);
        }

        // (SELECT side.column FROM side WHERE side.owner = owner AND side.name = @name)
        private static SqlSubquery ValueSubquery(SqlDynamicPropertyRef reference)
        {
            var source = new SqlTableSource(reference.SideTable);
            var select = new SqlSelect(source);
            select.Columns.Add(new SqlResultColumn(new SqlColumnRef(source, reference.ValueColumn)));
            select.Where = new SqlLogical(SqlLogicalOp.And,
                new SqlBinary(SqlBinaryOp.Eq, OwnerOf(source, reference.SideTable), reference.OwnerKey),
                NameIs(source, reference.SideTable, reference.NameValue));
            return new SqlSubquery(select);
        }

        private static SqlColumnRef OwnerOf(SqlTableSource source, TableDescriptor side) =>
            new SqlColumnRef(source, side[DynamicPropertiesTableBuilder.OwnerColumnId]);

        private static SqlBinary NameIs(SqlTableSource source, TableDescriptor side, SqlValue name) =>
            new SqlBinary(SqlBinaryOp.Eq, new SqlColumnRef(source, side[DynamicPropertiesTableBuilder.NameColumnId]), name);
    }
}
