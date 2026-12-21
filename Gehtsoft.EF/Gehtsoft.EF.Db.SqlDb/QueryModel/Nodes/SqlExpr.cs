using System;
using System.Collections.Generic;
using System.Data;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// An expression of a query, built with the static methods of this class and passed to a query builder.
    ///
    /// An expression is built from values, texts, parameters, numbers and other expressions, and passed to a builder,
    /// for example to [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.SelectQueryBuilder.AddToResultset]AddToResultset[/clink]
    /// or to the Expression side of a condition. A reference to a column is taken from the builder or the query that
    /// owns the table: [clink=Gehtsoft.EF.Db.SqlDb.QueryBuilder.QueryWithWhereBuilder]QueryWithWhereBuilder.Column[/clink]
    /// at the low level, [clink=Gehtsoft.EF.Db.SqlDb.EntityQueries.ConditionEntityQueryBase.InQueryName]InQueryName.Expression[/clink]
    /// for an entity query.
    ///
    /// No text is carried into the SQL: a value and a text are bound as parameters, a number is written as a number,
    /// and a parameter name must be an identifier.
    /// </summary>
    /// <remarks>
    /// Expressions are immutable and compare structurally, so they can be shared between statements and
    /// compared without rendering. A reference to a column compares by the source object it names.
    /// </remarks>
#pragma warning disable S4035 // the base of the nodes cannot be sealed; equality compares the exact type of the node
    public abstract partial class SqlExpr : IEquatable<SqlExpr>
#pragma warning restore S4035
    {
        // only the nodes of the library derive from it; outside it an expression is held and passed, not looked into
        private protected SqlExpr()
        {
        }

        /// <summary>The type of the value, when it is known.</summary>
        internal virtual DbType? DbType => null;

        /// <summary>True for a condition (a predicate), false for a value.</summary>
        internal virtual bool IsCondition => false;

        /// <summary>True when the expression contains an aggregate function.</summary>
        internal virtual bool HasAggregate
        {
            get
            {
                foreach (SqlExpr child in Children)
                    if (child != null && child.HasAggregate)
                        return true;
                return false;
            }
        }

        /// <summary>The direct child expressions (not the expressions inside a nested statement).</summary>
        internal abstract IEnumerable<SqlExpr> Children { get; }

        /// <summary>
        /// Returns the expression with every direct child replaced by <paramref name="map"/> of it, or this same
        /// instance when no child changed.
        /// </summary>
        internal abstract SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map);

        internal abstract void Accept(ISqlExprVisitor visitor);

        /// <summary>Structural equality: the same kind of node with equal content.</summary>
        public bool Equals(SqlExpr other) =>
            other != null && (ReferenceEquals(this, other) || (other.GetType() == GetType() && EqualsNode(other)));

        public sealed override bool Equals(object obj) => Equals(obj as SqlExpr);

        public sealed override int GetHashCode() => HashNode();

        /// <summary>Equality of the content; <paramref name="other"/> is a node of the same type.</summary>
        private protected abstract bool EqualsNode(SqlExpr other);

        private protected abstract int HashNode();

        /// <summary>Exact equality of two numbers (structural equality of nodes, not arithmetic).</summary>
        private protected static bool SameNumber(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        // ---- helpers for the nodes --------------------------------------------------------------------

        private protected static SqlExpr Map(SqlExpr expr, Func<SqlExpr, SqlExpr> map, ref bool changed)
        {
            if (expr == null)
                return null;
            SqlExpr result = map(expr);
            if (!ReferenceEquals(result, expr))
                changed = true;
            return result;
        }

        private protected static IReadOnlyList<SqlExpr> Map(IReadOnlyList<SqlExpr> list, Func<SqlExpr, SqlExpr> map, ref bool changed)
        {
            SqlExpr[] result = null;
            for (int i = 0; i < list.Count; i++)
            {
                SqlExpr mapped = list[i] == null ? null : map(list[i]);
                if (!ReferenceEquals(mapped, list[i]) && result == null)
                {
                    result = new SqlExpr[list.Count];
                    for (int j = 0; j < i; j++)
                        result[j] = list[j];
                }
                if (result != null)
                    result[i] = mapped;
            }
            if (result == null)
                return list;
            changed = true;
            return result;
        }

        private protected static bool SameList(IReadOnlyList<SqlExpr> a, IReadOnlyList<SqlExpr> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (!Equals(a[i], b[i]))
                    return false;
            return true;
        }

        private protected static IReadOnlyList<SqlExpr> Freeze(IEnumerable<SqlExpr> items, string name)
        {
            if (items == null)
                throw new ArgumentNullException(name);
            var list = new List<SqlExpr>(items);
            foreach (SqlExpr item in list)
                if (item == null)
                    throw new ArgumentException("An item of the list is null", name);
            return list.AsReadOnly();
        }

        private protected static SqlExpr Required(SqlExpr expr, string name) => expr ?? throw new ArgumentNullException(name);
    }

    /// <summary>
    /// One method per expression kind; the generator renders through it.
    /// </summary>
    internal interface ISqlExprVisitor
    {
        void Visit(SqlColumnRef node);
        void Visit(SqlOutputRef node);
        void Visit(SqlValue node);
        void Visit(SqlParam node);
        void Visit(SqlValueList node);
        void Visit(SqlLiteral node);
        void Visit(SqlBinary node);
        void Visit(SqlUnary node);
        void Visit(SqlLogical node);
        void Visit(SqlNot node);
        void Visit(SqlIsNull node);
        void Visit(SqlIn node);
        void Visit(SqlExists node);
        void Visit(SqlSubquery node);
        void Visit(SqlAggregate node);
        void Visit(SqlCall node);
        void Visit(SqlNamedCall node);
        void Visit(SqlCase node);
        void Visit(SqlJsonValue node);
        void Visit(SqlGeoFunction node);
        void Visit(SqlGeoPredicate node);
        void Visit(SqlSequenceValue node);
        void Visit(SqlDynamicPropertyRef node);
    }

    /// <summary>
    /// Hash combination for the nodes (netstandard2.0 has no System.HashCode).
    /// </summary>
    internal static class SqlHash
    {
        public static int Combine(params object[] items)
        {
            unchecked
            {
                int hash = 17;
                foreach (object item in items)
                    hash = (hash * 31) + (item?.GetHashCode() ?? 0);
                return hash;
            }
        }

        public static int Of(IReadOnlyList<SqlExpr> items, int seed)
        {
            unchecked
            {
                int hash = seed;
                foreach (SqlExpr item in items)
                    hash = (hash * 31) + (item?.GetHashCode() ?? 0);
                return hash;
            }
        }
    }
}
