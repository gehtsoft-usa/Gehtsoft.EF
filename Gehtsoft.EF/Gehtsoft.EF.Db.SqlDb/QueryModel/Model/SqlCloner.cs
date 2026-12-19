using System;
using System.Collections.Generic;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// Deep copies of statements and expressions (DESIGN.md §5.1, "clone with a source map").
    /// </summary>
    /// <remarks>
    /// Sources that belong to the copied statement are replaced by new sources; references to sources outside it
    /// (an outer query of a correlated subquery) are kept, unless the map says otherwise. A copied result column
    /// is linked to the column of the first statement (<see cref="SqlResultColumn.Root"/>). Rebinding a predicate
    /// to another statement is a clone whose map says "this source is now that one".
    /// A recursive CTE that names itself is not supported by the cloner.
    /// </remarks>
    internal sealed class SqlCloner
    {
        private readonly Dictionary<SqlSource, SqlSource> mSources = new Dictionary<SqlSource, SqlSource>();
        private readonly Dictionary<SqlResultColumn, SqlResultColumn> mColumns = new Dictionary<SqlResultColumn, SqlResultColumn>();
        private readonly Dictionary<SqlCte, SqlCte> mCtes = new Dictionary<SqlCte, SqlCte>();

        public SqlCloner()
        {
        }

        private SqlCloner(SqlSource from, SqlSource to)
        {
            if (from is SqlTableSource != to is SqlTableSource || from.OutputColumns.Count != to.OutputColumns.Count)
                throw new ArgumentException("A source can be rebound only to a source of the same shape", nameof(to));
            MapSource(from, to);
        }

        /// <summary>A copy of the statement and everything in it.</summary>
        public static T Clone<T>(T statement) where T : SqlStatement => (T)new SqlCloner().CloneStatement(statement);

        /// <summary>The expression with every reference to <paramref name="from"/> made a reference to <paramref name="to"/>.</summary>
        public static SqlExpr Rebind(SqlExpr expression, SqlSource from, SqlSource to) =>
            new SqlCloner(from ?? throw new ArgumentNullException(nameof(from)), to ?? throw new ArgumentNullException(nameof(to))).CloneExpr(expression);

        private void MapSource(SqlSource from, SqlSource to)
        {
            mSources[from] = to;
            for (int i = 0; i < from.OutputColumns.Count; i++)
                mColumns[from.OutputColumns[i]] = to.OutputColumns[i];
        }

        internal SqlCte Map(SqlCte cte) => mCtes.TryGetValue(cte, out SqlCte mapped) ? mapped : cte;

        private SqlResultColumn MapColumn(SqlResultColumn column) => mColumns.TryGetValue(column, out SqlResultColumn mapped) ? mapped : column;

        private SqlSource CloneOwnedSource(SqlSource source)
        {
            SqlSource clone = source.CloneSource(this);
            MapSource(source, clone);
            return clone;
        }

        private SqlResultColumn CloneColumn(SqlResultColumn column)
        {
            SqlResultColumn clone = column.Copy(CloneExpr(column.Expression));
            mColumns[column] = clone;
            return clone;
        }

        // Not named Clone: inside the class an unqualified Clone(x) would bind to the static generic Clone<T>,
        // which starts a new cloner with an empty map.
        public SqlStatement CloneStatement(SqlStatement statement)
        {
            SqlStatement clone = CloneStatementCore(statement);
            if (clone != null)
            {
                clone.NeedsLowering = statement.NeedsLowering;
                clone.NormalizesBooleans = statement.NormalizesBooleans;
            }
            return clone;
        }

        private SqlStatement CloneStatementCore(SqlStatement statement)
        {
            switch (statement)
            {
                case null:
                    return null;
                case SqlSelect select:
                    return CloneSelect(select);
                case SqlUnion union:
                    return CloneUnion(union);
                case SqlHierarchyQuery hierarchy:
                    return new SqlHierarchyQuery((SqlHierarchySource)CloneOwnedSource(hierarchy.Hierarchy));
                case SqlInsert insert:
                    return CloneInsert(insert);
                case SqlUpdate update:
                    return CloneUpdate(update);
                case SqlDelete delete:
                    return CloneDelete(delete);
                case SqlBatch batch:
                    var result = new SqlBatch();
                    foreach (SqlStatement s in batch.Statements)
                        result.Statements.Add(CloneStatement(s));
                    return result;
                default:
                    throw new ArgumentException($"Unknown statement {statement.GetType().Name}", nameof(statement));
            }
        }

        private SqlSelect CloneSelect(SqlSelect select)
        {
            // a union clones its parts here, not through CloneStatement: the mark goes with each part
            var result = new SqlSelect { NeedsLowering = select.NeedsLowering, NormalizesBooleans = select.NormalizesBooleans };
            foreach (SqlCte cte in select.With)
            {
                var clone = new SqlCte((SqlQueryStatement)CloneStatement(cte.Query), cte.Recursive);
                mCtes[cte] = clone;
                result.With.Add(clone);
            }

            // every source first: an ON condition may name any source of the statement
            var sources = new List<SqlSource>(select.From.Count);
            foreach (SqlFromItem item in select.From)
                sources.Add(CloneOwnedSource(item.Source));
            for (int i = 0; i < select.From.Count; i++)
            {
                var item = new SqlFromItem(sources[i], select.From[i].JoinType, CloneExpr(select.From[i].On));
                result.From.Add(select.From[i].Derived ? item.AsDerived() : item);
            }

            foreach (SqlResultColumn column in select.Columns)
                result.Columns.Add(CloneColumn(column));
            result.Distinct = select.Distinct;
            result.Where = CloneExpr(select.Where);
            foreach (SqlExpr expr in select.GroupBy)
                result.GroupBy.Add(CloneExpr(expr));
            result.Having = CloneExpr(select.Having);
            foreach (SqlOrderItem item in select.OrderBy)
                result.OrderBy.Add(new SqlOrderItem(CloneExpr(item.Expression), item.Direction));
            result.Skip = select.Skip;
            result.Limit = select.Limit;
            result.TransitionalPrefix = select.TransitionalPrefix;
            return result;
        }

        private SqlUnion CloneUnion(SqlUnion union)
        {
            var result = new SqlUnion();
            foreach (SqlUnionPart part in union.Parts)
                result.Parts.Add(new SqlUnionPart(CloneSelect(part.Query), part.All));
            foreach (SqlUnionOrder order in union.OrderBy)
                result.OrderBy.Add(new SqlUnionOrder(MapColumn(order.Column), order.Direction));
            return result;
        }

        private SqlInsert CloneInsert(SqlInsert insert)
        {
            var result = new SqlInsert((SqlTableSource)CloneOwnedSource(insert.Target));
            foreach (SqlAssignment assignment in insert.Values)
                result.Values.Add(new SqlAssignment(assignment.Column, CloneExpr(assignment.Value)));
            result.Source = (SqlQueryStatement)CloneStatement(insert.Source);
            result.SourceColumns.AddRange(insert.SourceColumns);
            result.IdentityMode = insert.IdentityMode;
            result.ReturnGeneratedKey = insert.ReturnGeneratedKey;
            return result;
        }

        private SqlUpdate CloneUpdate(SqlUpdate update)
        {
            var result = new SqlUpdate((SqlTableSource)CloneOwnedSource(update.Target));
            foreach (SqlAssignment assignment in update.Set)
                result.Set.Add(new SqlAssignment(assignment.Column, CloneExpr(assignment.Value)));
            result.Where = CloneExpr(update.Where);
            return result;
        }

        private SqlDelete CloneDelete(SqlDelete delete)
        {
            var result = new SqlDelete((SqlTableSource)CloneOwnedSource(delete.Target));
            result.Where = CloneExpr(delete.Where);
            return result;
        }

        public SqlExpr CloneExpr(SqlExpr expression)
        {
            switch (expression)
            {
                case null:
                    return null;
                case SqlColumnRef column:
                    return mSources.TryGetValue(column.Source, out SqlSource source)
                        ? new SqlColumnRef((SqlTableSource)source, column.Column)
                        : column;
                case SqlOutputRef output:
                    return mSources.TryGetValue(output.Source, out SqlSource outputSource)
                        ? new SqlOutputRef(outputSource, MapColumn(output.Column))
                        : output;
                case SqlSubquery subquery:
                    return new SqlSubquery((SqlQueryStatement)CloneStatement(subquery.Query));
                default:
                    return expression.MapChildren(CloneExpr);
            }
        }
    }
}
