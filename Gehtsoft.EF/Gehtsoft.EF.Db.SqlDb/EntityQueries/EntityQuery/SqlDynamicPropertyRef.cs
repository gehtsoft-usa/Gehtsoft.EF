using System;
using System.Collections.Generic;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// The value of a dynamic property of an owner (DESIGN.md §7.1): a logical node. The entity layer lowers it into a
    /// join of the side table or a subquery before the statement is rendered; the generator never renders it.
    /// </summary>
    /// <remarks>
    /// The owner is named by its key (<see cref="OwnerKey"/>, a reference to the primary key of the owner's source),
    /// so a rebinding of the condition rebinds the property too. Two references are the same property when they have
    /// the same owner key, name and value type: the value type picks the value column and is part of the key, as a
    /// property may be read under two types in one query.
    /// </remarks>
    internal sealed class SqlDynamicPropertyRef : SqlLoweredExpr
    {
        public SqlDynamicPropertyRef(SqlExpr ownerKey, TableDescriptor sideTable, string name, DynamicPropertyValueType valueType, TableDescriptor.ColumnInfo valueColumn)
            : this(ownerKey, sideTable, new SqlValue(name ?? throw new ArgumentNullException(nameof(name)), System.Data.DbType.String), valueType, valueColumn)
        {
        }

        private SqlDynamicPropertyRef(SqlExpr ownerKey, TableDescriptor sideTable, SqlValue nameValue, DynamicPropertyValueType valueType, TableDescriptor.ColumnInfo valueColumn)
        {
            OwnerKey = Required(ownerKey, nameof(ownerKey));
            SideTable = sideTable ?? throw new ArgumentNullException(nameof(sideTable));
            NameValue = nameValue;
            ValueType = valueType;
            ValueColumn = valueColumn ?? throw new ArgumentNullException(nameof(valueColumn));
        }

        /// <summary>The primary key of the owner: a reference to the owner's source.</summary>
        public SqlExpr OwnerKey { get; }

        /// <summary>The side table of the owner's dynamic properties.</summary>
        public TableDescriptor SideTable { get; }

        public string Name => (string)NameValue.Value;

        /// <summary>
        /// The name as the value the lowering compares the name column with: one node for the life of the reference,
        /// so a statement rendered twice in one command binds it once (Phase 5 plan, rule 1).
        /// </summary>
        public SqlValue NameValue { get; }

        public DynamicPropertyValueType ValueType { get; }

        /// <summary>The column of the side table the value of this type is stored in.</summary>
        public TableDescriptor.ColumnInfo ValueColumn { get; }

        internal override DbType? DbType => ValueColumn.DbType;

        internal override IEnumerable<SqlExpr> Children
        {
            get { yield return OwnerKey; }
        }

        internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map)
        {
            bool changed = false;
            SqlExpr ownerKey = Map(OwnerKey, map, ref changed);
            return changed ? new SqlDynamicPropertyRef(ownerKey, SideTable, NameValue, ValueType, ValueColumn) : this;
        }

        internal override ISqlLowering Lowering => DynamicPropertyLowering.Instance;

        internal override string Description => $"dynamic property '{Name}'";

        private protected override bool EqualsNode(SqlExpr other) =>
            other is SqlDynamicPropertyRef r && ReferenceEquals(r.SideTable, SideTable) && r.ValueType == ValueType &&
            string.Equals(r.Name, Name, StringComparison.Ordinal) && Equals(r.OwnerKey, OwnerKey);

        private protected override int HashNode() => SqlHash.Combine(typeof(SqlDynamicPropertyRef), OwnerKey, Name, ValueType);

        public override string ToString() => $"{OwnerKey}[{Name}:{ValueType}]";
    }
}
