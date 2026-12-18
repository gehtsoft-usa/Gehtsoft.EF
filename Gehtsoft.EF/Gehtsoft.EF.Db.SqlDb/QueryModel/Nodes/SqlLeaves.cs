using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>A column of a table source.</summary>
    internal sealed class SqlColumnRef : SqlExpr
    {
        public SqlColumnRef(SqlTableSource source, TableDescriptor.ColumnInfo column)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Column = column ?? throw new ArgumentNullException(nameof(column));
        }

        public SqlTableSource Source { get; }
        public TableDescriptor.ColumnInfo Column { get; }

        public override DbType? DbType => Column.DbType;
        public override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        protected override bool EqualsNode(SqlExpr other) =>
            other is SqlColumnRef r && ReferenceEquals(r.Source, Source) && Equals(r.Column, Column);

        protected override int HashNode() => SqlHash.Combine(typeof(SqlColumnRef), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Source), Column);

        public override string ToString() => $"{Source}.{Column.Name}";
    }

    /// <summary>A column of a derived table, a CTE or a hierarchy (one of <see cref="SqlSource.OutputColumns"/>).</summary>
    internal sealed class SqlOutputRef : SqlExpr
    {
        public SqlOutputRef(SqlSource source, SqlResultColumn column)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Column = column ?? throw new ArgumentNullException(nameof(column));
            if (source is SqlTableSource)
                throw new ArgumentException("A table column is a SqlColumnRef", nameof(source));
        }

        public SqlSource Source { get; }
        public SqlResultColumn Column { get; }

        public override DbType? DbType => Column.DbType;
        public override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        protected override bool EqualsNode(SqlExpr other) =>
            other is SqlOutputRef r && ReferenceEquals(r.Source, Source) && ReferenceEquals(r.Column, Column);

        protected override int HashNode() => SqlHash.Combine(typeof(SqlOutputRef),
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Source),
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Column));
    }

    /// <summary>A bound value. Becomes a parameter at compile; the generator names it.</summary>
    internal sealed class SqlValue : SqlExpr
    {
        /// <param name="value">The value; <c>DBNull</c> is kept as <c>null</c>.</param>
        /// <param name="dbType">The type it is bound with.</param>
        /// <param name="jsonEncoding">
        /// The type of a JSON extraction the value is compared with, or null: the dialect encodes a non-null value to
        /// the form of that extraction when the parameter is emitted (DESIGN.md §7.2).
        /// </param>
        public SqlValue(object value, DbType dbType, DbType? jsonEncoding = null)
        {
            Value = value is DBNull ? null : value;
            ValueType = dbType;
            JsonEncoding = jsonEncoding;
        }

        public object Value { get; }
        public DbType ValueType { get; }
        public DbType? JsonEncoding { get; }

        private string mTransitionalName;

        /// <summary>
        /// TRANSITIONAL (removed with the text the callers still copy, Phase 5): the placeholder this value is written
        /// as in transitional naming, given at its first rendering and kept, so that every text of the same condition
        /// (its <c>ToString()</c>, the compiled command, the text a caller copies into another query) names it alike.
        /// Not part of equality.
        /// </summary>
        internal string TransitionalName(Func<string> create)
        {
            if (mTransitionalName == null)
                System.Threading.Interlocked.CompareExchange(ref mTransitionalName, create(), null);
            return mTransitionalName;
        }

        public override DbType? DbType => ValueType;
        public override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        protected override bool EqualsNode(SqlExpr other) =>
            other is SqlValue v && v.ValueType == ValueType && v.JsonEncoding == JsonEncoding && Equals(v.Value, Value);

        protected override int HashNode() => SqlHash.Combine(typeof(SqlValue), ValueType, Value, JsonEncoding);
    }

    /// <summary>A named parameter the caller binds itself (BindParam).</summary>
    internal sealed class SqlParam : SqlExpr
    {
        public SqlParam(string name, DbType? dbType = null)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A parameter needs a name", nameof(name));
            Name = name;
            ParamType = dbType;
        }

        public string Name { get; }
        public DbType? ParamType { get; }

        public override DbType? DbType => ParamType;
        public override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        protected override bool EqualsNode(SqlExpr other) => other is SqlParam p && p.Name == Name && p.ParamType == ParamType;

        protected override int HashNode() => SqlHash.Combine(typeof(SqlParam), Name, ParamType);
    }

    /// <summary>The list on the right of IN.</summary>
    internal sealed class SqlValueList : SqlExpr
    {
        public SqlValueList(IEnumerable<SqlExpr> items)
        {
            Items = Freeze(items, nameof(items));
            if (Items.Count == 0)
                throw new ArgumentException("An IN list cannot be empty", nameof(items));
        }

        public IReadOnlyList<SqlExpr> Items { get; }

        public override DbType? DbType => Items[0].DbType;
        public override IEnumerable<SqlExpr> Children => Items;

        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var items = Map(Items, map, ref changed);
            return changed ? new SqlValueList(items) : this;
        }

        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        protected override bool EqualsNode(SqlExpr other) => other is SqlValueList l && SameList(l.Items, Items);
        protected override int HashNode() => SqlHash.Of(Items, typeof(SqlValueList).GetHashCode());
    }

    /// <summary>
    /// An inline constant: NULL, a boolean, an integer or a real number. Strings are not allowed: a string is
    /// always a bound <see cref="SqlValue"/>. A boolean literal is a condition (always true or always false).
    /// </summary>
    internal sealed class SqlLiteral : SqlExpr
    {
        public static readonly SqlLiteral Null = new SqlLiteral(null);
        public static readonly SqlLiteral True = new SqlLiteral(true);
        public static readonly SqlLiteral False = new SqlLiteral(false);

        public SqlLiteral(object value)
        {
            if (value is DBNull)
                value = null;
            if (!(value == null || value is bool || value is byte || value is sbyte || value is short || value is ushort ||
                  value is int || value is uint || value is long || value is ulong ||
                  value is float || value is double || value is decimal))
                throw new ArgumentException($"A literal can be null, a boolean or a number, not {value.GetType().Name}; bind other values", nameof(value));
            Value = value;
        }

        public object Value { get; }

        public override bool IsCondition => Value is bool;

        public override DbType? DbType
        {
            get
            {
                switch (Value)
                {
                    case null: return null;
                    case bool _: return System.Data.DbType.Boolean;
                    case float _:
                    case double _: return System.Data.DbType.Double;
                    case decimal _: return System.Data.DbType.Decimal;
                    case long _:
                    case ulong _: return System.Data.DbType.Int64;
                    default: return System.Data.DbType.Int32;
                }
            }
        }

        /// <summary>The number as SQL text (invariant culture); "NULL" for null. Not for booleans.</summary>
        public string NumberText => Value == null ? "NULL" : Convert.ToString(Value, CultureInfo.InvariantCulture);

        public override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        public override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        public override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        protected override bool EqualsNode(SqlExpr other) => other is SqlLiteral l && Equals(l.Value, Value);
        protected override int HashNode() => SqlHash.Combine(typeof(SqlLiteral), Value);
    }
}
