using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    internal enum SqlBinaryOp
    {
        // conditions
        Eq,
        Neq,
        Ls,
        Le,
        Gt,
        Ge,
        Like,

        // values
        Add,
        Subtract,
        Multiply,
        Divide,
        Concat,
    }

    /// <summary>A comparison or an arithmetic / string operation of two operands.</summary>
    internal sealed class SqlBinary : SqlExpr
    {
        public SqlBinary(SqlBinaryOp op, SqlExpr left, SqlExpr right)
        {
            Op = op;
            Left = Required(left, nameof(left));
            Right = Required(right, nameof(right));
        }

        public SqlBinaryOp Op { get; }
        public SqlExpr Left { get; }
        public SqlExpr Right { get; }

        public static bool IsComparison(SqlBinaryOp op) => op <= SqlBinaryOp.Like;

        /// <summary>The comparison of two operands a builder names by its <see cref="CmpOp"/>.</summary>
        public static SqlBinary Compare(SqlExpr left, CmpOp op, SqlExpr right)
        {
            switch (op)
            {
                case CmpOp.Eq: return new SqlBinary(SqlBinaryOp.Eq, left, right);
                case CmpOp.Neq: return new SqlBinary(SqlBinaryOp.Neq, left, right);
                case CmpOp.Ls: return new SqlBinary(SqlBinaryOp.Ls, left, right);
                case CmpOp.Le: return new SqlBinary(SqlBinaryOp.Le, left, right);
                case CmpOp.Gt: return new SqlBinary(SqlBinaryOp.Gt, left, right);
                case CmpOp.Ge: return new SqlBinary(SqlBinaryOp.Ge, left, right);
                case CmpOp.Like: return new SqlBinary(SqlBinaryOp.Like, left, right);
                default: throw new ArgumentException($"{op} is not a comparison of two operands", nameof(op));
            }
        }

        internal override bool IsCondition => IsComparison(Op);

        internal override DbType? DbType
        {
            get
            {
                if (IsCondition)
                    return System.Data.DbType.Boolean;
                if (Op == SqlBinaryOp.Concat)
                    return System.Data.DbType.String;
                return Left.DbType ?? Right.DbType;
            }
        }

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                yield return Left;
                yield return Right;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr left = Map(Left, map, ref changed), right = Map(Right, map, ref changed);
            return changed ? new SqlBinary(Op, left, right) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlBinary b && b.Op == Op && Equals(b.Left, Left) && Equals(b.Right, Right);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlBinary), Op, Left, Right);
    }

    internal enum SqlLogicalOp
    {
        And,
        Or,
    }

    /// <summary>AND / OR over two or more conditions.</summary>
    internal sealed class SqlLogical : SqlExpr
    {
        public SqlLogical(SqlLogicalOp op, IEnumerable<SqlExpr> operands) : this(op, operands, false)
        {
        }

        /// <param name="op">AND or OR.</param>
        /// <param name="operands">Two or more conditions.</param>
        /// <param name="parenthesized">
        /// Always rendered in parentheses: a group the caller wrote explicitly (Phase 2 plan, rule 2). It does not
        /// change the meaning, so it is not part of equality.
        /// </param>
        public SqlLogical(SqlLogicalOp op, IEnumerable<SqlExpr> operands, bool parenthesized)
        {
            Op = op;
            Parenthesized = parenthesized;
            Operands = Freeze(operands, nameof(operands));
            if (Operands.Count < 2)
                throw new ArgumentException("AND / OR needs at least two operands", nameof(operands));
        }

        public SqlLogical(SqlLogicalOp op, params SqlExpr[] operands) : this(op, (IEnumerable<SqlExpr>)operands)
        {
        }

        public SqlLogicalOp Op { get; }
        public bool Parenthesized { get; }
        public IReadOnlyList<SqlExpr> Operands { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;
        internal override IEnumerable<SqlExpr> Children => Operands;

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var operands = Map(Operands, map, ref changed);
            return changed ? new SqlLogical(Op, operands, Parenthesized) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlLogical l && l.Op == Op && SameList(l.Operands, Operands);
        private protected override int HashNode() => SqlHash.Of(Operands, SqlHash.Combine(typeof(SqlLogical), Op));

        /// <summary>
        /// Joins conditions with AND / OR; null operands are skipped, one operand is returned as is, none gives null.
        /// </summary>
        public static SqlExpr Combine(SqlLogicalOp op, params SqlExpr[] operands)
        {
            var list = operands.Where(o => o != null).ToList();
            if (list.Count == 0)
                return null;
            return list.Count == 1 ? list[0] : new SqlLogical(op, list);
        }
    }

    internal enum SqlUnaryOp
    {
        Negate,
        Plus,
    }

    /// <summary>A sign before a value: <c>-x</c> or <c>+x</c>.</summary>
    internal sealed class SqlUnary : SqlExpr
    {
        public SqlUnary(SqlUnaryOp op, SqlExpr operand)
        {
            Op = op;
            Operand = Required(operand, nameof(operand));
        }

        public SqlUnaryOp Op { get; }
        public SqlExpr Operand { get; }

        internal override DbType? DbType => Operand.DbType;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return Operand; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr operand = Map(Operand, map, ref changed);
            return changed ? new SqlUnary(Op, operand) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlUnary u && u.Op == Op && Equals(u.Operand, Operand);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlUnary), Op, Operand);
    }

    /// <summary>NOT over a condition.</summary>
    internal sealed class SqlNot : SqlExpr
    {
        public SqlNot(SqlExpr operand)
        {
            Operand = Required(operand, nameof(operand));
        }

        public SqlExpr Operand { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return Operand; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr operand = Map(Operand, map, ref changed);
            return changed ? new SqlNot(operand) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlNot n && Equals(n.Operand, Operand);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlNot), Operand);
    }

    /// <summary>IS [NOT] NULL.</summary>
    internal sealed class SqlIsNull : SqlExpr
    {
        public SqlIsNull(SqlExpr operand, bool negated = false)
        {
            Operand = Required(operand, nameof(operand));
            Negated = negated;
        }

        public SqlExpr Operand { get; }
        public bool Negated { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return Operand; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr operand = Map(Operand, map, ref changed);
            return changed ? new SqlIsNull(operand, Negated) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlIsNull n && n.Negated == Negated && Equals(n.Operand, Operand);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlIsNull), Negated, Operand);
    }

    /// <summary>[NOT] IN over a value list or a subquery.</summary>
    internal sealed class SqlIn : SqlExpr
    {
        public SqlIn(SqlExpr operand, SqlValueList list, bool negated = false) : this(operand, (SqlExpr)list, negated)
        {
        }

        public SqlIn(SqlExpr operand, SqlSubquery subquery, bool negated = false) : this(operand, (SqlExpr)subquery, negated)
        {
        }

        private SqlIn(SqlExpr operand, SqlExpr right, bool negated)
        {
            Operand = Required(operand, nameof(operand));
            Right = Required(right, nameof(right));
            Negated = negated;
        }

        public SqlExpr Operand { get; }

        /// <summary>A <see cref="SqlValueList"/> or a <see cref="SqlSubquery"/>.</summary>
        public SqlExpr Right { get; }

        public bool Negated { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                yield return Operand;
                yield return Right;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr operand = Map(Operand, map, ref changed), right = Map(Right, map, ref changed);
            if (!changed)
                return this;
            if (!(right is SqlValueList || right is SqlSubquery))
                throw new InvalidOperationException("The right side of IN must stay a list or a subquery");
            return new SqlIn(operand, right, Negated);
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlIn i && i.Negated == Negated && Equals(i.Operand, Operand) && Equals(i.Right, Right);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlIn), Negated, Operand, Right);
    }

    /// <summary>
    /// A query used as a value (a scalar subquery) or as the operand of IN / EXISTS. The query is a live
    /// statement compiled together with the outer one; two subqueries are equal only when they hold the same
    /// statement object.
    /// </summary>
    internal sealed class SqlSubquery : SqlExpr
    {
        public SqlSubquery(SqlQueryStatement query)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
        }

        public SqlQueryStatement Query { get; }

        internal override DbType? DbType => Query.ResultColumns.Count > 0 ? Query.ResultColumns[0].DbType : (DbType?)null;

        // an aggregate inside the subquery is the subquery's own business
        internal override bool HasAggregate => false;

        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlSubquery s && ReferenceEquals(s.Query, Query);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlSubquery), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Query));
    }

    /// <summary>[NOT] EXISTS (subquery).</summary>
    internal sealed class SqlExists : SqlExpr
    {
        public SqlExists(SqlSubquery subquery, bool negated = false)
        {
            Subquery = subquery ?? throw new ArgumentNullException(nameof(subquery));
            Negated = negated;
        }

        public new SqlSubquery Subquery { get; }
        public bool Negated { get; }

        internal override bool IsCondition => true;
        internal override DbType? DbType => System.Data.DbType.Boolean;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return Subquery; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr subquery = Map(Subquery, map, ref changed);
            if (!changed)
                return this;
            return new SqlExists(subquery as SqlSubquery ?? throw new InvalidOperationException("EXISTS must stay over a subquery"), Negated);
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlExists e && e.Negated == Negated && Equals(e.Subquery, Subquery);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlExists), Negated, Subquery);
    }

    /// <summary>CASE WHEN condition THEN value ... ELSE value END.</summary>
    internal sealed class SqlCase : SqlExpr
    {
        public SqlCase(IEnumerable<(SqlExpr When, SqlExpr Then)> whens, SqlExpr otherwise)
        {
            if (whens == null)
                throw new ArgumentNullException(nameof(whens));
            var list = new List<(SqlExpr When, SqlExpr Then)>(whens);
            if (list.Count == 0)
                throw new ArgumentException("CASE needs at least one WHEN", nameof(whens));
            foreach (var (when, then) in list)
                if (when == null || then == null)
                    throw new ArgumentException("A WHEN or THEN is null", nameof(whens));
            Whens = list.AsReadOnly();
            Else = otherwise;
        }

        public IReadOnlyList<(SqlExpr When, SqlExpr Then)> Whens { get; }

        /// <summary>The ELSE value; null for none (NULL).</summary>
        public SqlExpr Else { get; }

        internal override DbType? DbType
        {
            get
            {
                foreach (var (_, then) in Whens)
                    if (then.DbType != null)
                        return then.DbType;
                return Else?.DbType;
            }
        }

        internal override IEnumerable<SqlExpr> Children
        {
            get
            {
                foreach (var (when, then) in Whens)
                {
                    yield return when;
                    yield return then;
                }
                if (Else != null)
                    yield return Else;
            }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var whens = new List<(SqlExpr, SqlExpr)>(Whens.Count);
            foreach (var (when, then) in Whens)
                whens.Add((Map(when, map, ref changed), Map(then, map, ref changed)));
            SqlExpr otherwise = Map(Else, map, ref changed);
            return changed ? new SqlCase(whens, otherwise) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other)
        {
            if (!(other is SqlCase c) || c.Whens.Count != Whens.Count || !Equals(c.Else, Else))
                return false;
            for (int i = 0; i < Whens.Count; i++)
                if (!Equals(c.Whens[i].When, Whens[i].When) || !Equals(c.Whens[i].Then, Whens[i].Then))
                    return false;
            return true;
        }

        private protected override int HashNode()
        {
            int hash = SqlHash.Combine(typeof(SqlCase), Else);
            foreach (var (when, then) in Whens)
                hash = SqlHash.Combine(hash, when, then);
            return hash;
        }
    }
}
