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

        internal override DbType? DbType => Column.DbType;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlColumnRef r && ReferenceEquals(r.Source, Source) && Equals(r.Column, Column);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlColumnRef), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Source), Column);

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

        internal override DbType? DbType => Column.DbType;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlOutputRef r && ReferenceEquals(r.Source, Source) && ReferenceEquals(r.Column, Column);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlOutputRef),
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
            // an expression given where a value is taken is a mistake of the caller, not a value to bind
            if (value is SqlExpr)
                throw new ArgumentException("An expression is not a value; pass it as an expression", nameof(value));
            Value = value is DBNull ? null : value;
            ValueType = dbType;
            JsonEncoding = jsonEncoding;
        }

        public new object Value { get; }
        public DbType ValueType { get; }
        public DbType? JsonEncoding { get; }

        internal override DbType? DbType => ValueType;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlValue v && v.ValueType == ValueType && v.JsonEncoding == JsonEncoding && Equals(v.Value, Value);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlValue), ValueType, Value, JsonEncoding);
    }

    /// <summary>A named parameter the caller binds itself (BindParam).</summary>
    internal sealed class SqlParam : SqlExpr
    {
        public SqlParam(string name, DbType? dbType = null)
        {
            Name = SqlNames.ParameterName(name, nameof(name));
            ParamType = dbType;
        }

        /// <summary>The name without the prefix of a dialect.</summary>
        public string Name { get; }
        public DbType? ParamType { get; }

        internal override DbType? DbType => ParamType;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);

        private protected override bool EqualsNode(SqlExpr other) => other is SqlParam p && p.Name == Name && p.ParamType == ParamType;

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlParam), Name, ParamType);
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

        internal override DbType? DbType => Items[0].DbType;
        internal override IEnumerable<SqlExpr> Children => Items;

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            var items = Map(Items, map, ref changed);
            return changed ? new SqlValueList(items) : this;
        }

        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlValueList l && SameList(l.Items, Items);
        private protected override int HashNode() => SqlHash.Of(Items, typeof(SqlValueList).GetHashCode());
    }

    /// <summary>
    /// An inline constant: NULL, a boolean, an integer or a real number. Strings of a caller are not allowed: a
    /// string is always a bound <see cref="SqlValue"/>; the only string literals are the ones the library writes
    /// itself (<see cref="LibraryString"/>, the <c>'%'</c> of a LINQ StartsWith). A boolean literal is a condition
    /// (always true or always false).
    /// </summary>
    internal sealed class SqlLiteral : SqlExpr
    {
        public static new readonly SqlLiteral Null = new SqlLiteral(null);
        public static readonly SqlLiteral True = new SqlLiteral(true);
        public static readonly SqlLiteral False = new SqlLiteral(false);

        private SqlLiteral(string text, bool _)
        {
            Value = text;
        }

        /// <summary>A string constant of the library, written quoted (never a value of a caller).</summary>
        public static SqlLiteral LibraryString(string text) => new SqlLiteral(text ?? throw new ArgumentNullException(nameof(text)), true);

        public SqlLiteral(object value)
        {
            if (value is DBNull)
                value = null;
            if (!(value == null || value is bool || value is byte || value is sbyte || value is short || value is ushort ||
                  value is int || value is uint || value is long || value is ulong ||
                  value is float || value is double || value is decimal))
                throw new ArgumentException($"A literal can be null, a boolean or a number, not {value.GetType().Name}; bind other values", nameof(value));
            if ((value is double d && (double.IsNaN(d) || double.IsInfinity(d))) || (value is float f && (float.IsNaN(f) || float.IsInfinity(f))))
                throw new ArgumentException("SQL has no literal for a number that is not finite", nameof(value));
            Value = value;
        }

        public new object Value { get; }

        internal override bool IsCondition => Value is bool;

        internal override DbType? DbType
        {
            get
            {
                switch (Value)
                {
                    case null: return null;
                    case bool _: return System.Data.DbType.Boolean;
                    case string _: return System.Data.DbType.String;
                    case float _:
                    case double _: return System.Data.DbType.Double;
                    case decimal _: return System.Data.DbType.Decimal;
                    case long _:
                    case ulong _: return System.Data.DbType.Int64;
                    default: return System.Data.DbType.Int32;
                }
            }
        }

        /// <summary>The number as SQL text (invariant culture), a string quoted; "NULL" for null. Not for booleans.</summary>
        public string NumberText
        {
            get
            {
                if (Value == null)
                    return "NULL";
                if (Value is string text)
                    return "'" + text.Replace("'", "''") + "'";
                return Convert.ToString(Value, CultureInfo.InvariantCulture);
            }
        }

        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlLiteral l && Equals(l.Value, Value);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlLiteral), Value);
    }

    /// <summary>
    /// The next value of the sequence that feeds the autoincrement column of a table, for the dialects that fill the
    /// column from a sequence (Oracle: <c>&lt;table&gt;_&lt;column&gt;.nextval</c>). It is a value, never put in
    /// parentheses; a dialect without sequences does not render it.
    /// </summary>
    internal sealed class SqlSequenceValue : SqlExpr
    {
        public SqlSequenceValue(TableDescriptor table, TableDescriptor.ColumnInfo column)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
            Column = column ?? throw new ArgumentNullException(nameof(column));
        }

        public TableDescriptor Table { get; }
        public TableDescriptor.ColumnInfo Column { get; }

        internal override DbType? DbType => System.Data.DbType.Int32;
        internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
        internal override void Accept(ISqlExprVisitor visitor) => visitor.Visit(this);
        private protected override bool EqualsNode(SqlExpr other) => other is SqlSequenceValue s && ReferenceEquals(s.Table, Table) && Equals(s.Column, Column);
        private protected override int HashNode() => SqlHash.Combine(typeof(SqlSequenceValue), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Table), Column);

        public override string ToString() => $"NEXT({Table.Name}.{Column.Name})";
    }
}
