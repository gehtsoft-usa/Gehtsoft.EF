using System.Collections.Generic;
using System.Data;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.EntityQueries
{
    /// <summary>
    /// Query-agnostic helpers shared by the entity queries that persist a dynamic property bag: bag access and guards,
    /// and the statements that write property rows. Which rows to write, in which plan, is decided by
    /// <see cref="DynamicPropertiesPlanner"/>.
    ///
    /// Every value of a statement is a value node (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md, rule 1): a node written in
    /// several statements of one command (the owner of the rows, the name of a property) is one parameter of the
    /// command, named by the generator.
    /// </summary>
    internal static class DynamicPropertiesSaver
    {
        /// <summary>
        /// Returns the entity's dynamic property bag, or `null` when there is nothing to persist
        /// (the entity does not own dynamic properties, or it has no bag). `null` means "nothing
        /// to do", not a failure.
        /// </summary>
        public static DynamicPropertyBag GetBag(EntityDescriptor descriptor, object entity)
        {
            if (!descriptor.HasDynamicProperties)
                return null;
            return (entity as IDynamicPropertiesOwner)?.DynamicProperties;
        }

        /// <summary>
        /// Throws if the bag is not a new bag (a bag may only be persisted by an insert when it is new).
        /// </summary>
        public static void RequireNewBag(DynamicPropertyBag bag)
        {
            if (!bag.IsNew)
                throw new EfSqlException(EfExceptionCode.DynamicPropertiesBagIsNotNew);
        }

        /// <summary>
        /// Throws if the bag is a new bag (a new bag can only be inserted; an update needs a
        /// persisted/loaded baseline to compute the net changes against).
        /// </summary>
        public static void RequireExistingBag(DynamicPropertyBag bag)
        {
            if (bag.IsNew)
                throw new EfSqlException(EfExceptionCode.DynamicPropertiesBagIsNew);
        }

        /// <summary>The value node of an owner's key.</summary>
        public static SqlValue Key(TableDescriptor propsTable, object key)
            => new SqlValue(key, propsTable[DynamicPropertiesTableBuilder.OwnerColumnId].DbType);

        /// <summary>The value node of a property name.</summary>
        public static SqlValue Name(string name) => new SqlValue(name, DbType.String);

        /// <summary>INSERT of one property row (no id read back).</summary>
        /// <param name="connection">The connection.</param>
        /// <param name="propsTable">The side table.</param>
        /// <param name="owner">The owner.</param>
        /// <param name="name">The name.</param>
        /// <param name="values">The type and value columns of the value, see <see cref="ValueColumns"/>.</param>
        public static InsertQueryBuilder InsertRow(SqlDbConnection connection, TableDescriptor propsTable, SqlValue owner, SqlValue name,
                                                   IReadOnlyList<(TableDescriptor.ColumnInfo Column, SqlValue Node)> values)
        {
            InsertQueryBuilder insert = connection.GetInsertQueryBuilder(propsTable);
            // The generated property-row id is never used, and the per-row read-back tail
            // ("; SELECT LAST_INSERT_ID();" / "RETURNING id INTO :id") breaks the combined command
            // on MySQL/Oracle - so suppress it.
            insert.ReturnAutoincrement = false;
            insert.SetColumnValue(DynamicPropertiesTableBuilder.OwnerColumn, owner);
            insert.SetColumnValue(DynamicPropertiesTableBuilder.NameColumn, name);
            foreach ((TableDescriptor.ColumnInfo column, SqlValue node) in values)
                insert.SetColumnValue(column.Name, node);
            return insert;
        }

        /// <summary>UPDATE of one property row: its type and value columns, by the owner and the name.</summary>
        public static UpdateQueryBuilder UpdateRow(SqlDbConnection connection, TableDescriptor propsTable, SqlValue owner, SqlValue name, object value)
        {
            UpdateQueryBuilder update = connection.GetUpdateQueryBuilder(propsTable);
            foreach ((TableDescriptor.ColumnInfo column, SqlValue node) in ValueColumns(propsTable, value))
                update.AddUpdateColumn(column, node);
            update.Where.Property(propsTable[DynamicPropertiesTableBuilder.OwnerColumnId]).Is(CmpOp.Eq).Expression(owner);
            update.Where.Property(propsTable[DynamicPropertiesTableBuilder.NameColumnId]).Is(CmpOp.Eq).Expression(name);
            return update;
        }

        /// <summary>DELETE of the rows of one owner: all of them, or the row of one name.</summary>
        /// <param name="connection">The connection.</param>
        /// <param name="propsTable">The side table.</param>
        /// <param name="owner">The owner.</param>
        /// <param name="name">The name; null: every property of the owner.</param>
        public static DeleteQueryBuilder DeleteRows(SqlDbConnection connection, TableDescriptor propsTable, SqlValue owner, SqlValue name = null)
        {
            DeleteQueryBuilder delete = connection.GetDeleteQueryBuilder(propsTable);
            delete.Where.Property(propsTable[DynamicPropertiesTableBuilder.OwnerColumnId]).Is(CmpOp.Eq).Expression(owner);
            if (name != null)
                delete.Where.Property(propsTable[DynamicPropertiesTableBuilder.NameColumnId]).Is(CmpOp.Eq).Expression(name);
            return delete;
        }

        /// <summary>DELETE of the rows of several owners: all of them, or the rows of one name.</summary>
        public static DeleteQueryBuilder DeleteRows(SqlDbConnection connection, TableDescriptor propsTable, IReadOnlyList<SqlValue> owners, SqlValue name = null)
        {
            DeleteQueryBuilder delete = ByKeys(connection, propsTable, propsTable[DynamicPropertiesTableBuilder.OwnerColumnId], owners);
            if (name != null)
                delete.Where.Property(propsTable[DynamicPropertiesTableBuilder.NameColumnId]).Is(CmpOp.Eq).Expression(name);
            return delete;
        }

        /// <summary>DELETE FROM the table WHERE the column IN (the keys).</summary>
        public static DeleteQueryBuilder ByKeys(SqlDbConnection connection, TableDescriptor table, TableDescriptor.ColumnInfo column, IReadOnlyList<SqlValue> keys)
        {
            DeleteQueryBuilder delete = connection.GetDeleteQueryBuilder(table);
            delete.Where.Property(column).Is(CmpOp.In).Expression(new SqlValueList(keys));
            return delete;
        }

        /// <summary>The value nodes of a list of keys of one type.</summary>
        public static List<SqlValue> Keys(IEnumerable<object> keys, DbType type) => keys.Select(key => new SqlValue(key, type)).ToList();

        /// <summary>
        /// The type and the three value columns of a row, as value nodes: the column the value is encoded into gets the
        /// encoded value, the other two NULL of their type.
        /// </summary>
        public static IReadOnlyList<(TableDescriptor.ColumnInfo Column, SqlValue Node)> ValueColumns(TableDescriptor propsTable, object value)
        {
            (DynamicPropertyValueType type, string valueColumn, object encoded) = DynamicPropertiesValueMapper.Encode(value);
            return new[]
            {
                (propsTable[DynamicPropertiesTableBuilder.PropTypeColumnId], new SqlValue((int)type, DbType.Int32)),
                Column(propsTable[DynamicPropertiesTableBuilder.StringValueColumnId], DbType.String, valueColumn, encoded),
                Column(propsTable[DynamicPropertiesTableBuilder.IntValueColumnId], DbType.Int64, valueColumn, encoded),
                Column(propsTable[DynamicPropertiesTableBuilder.RealValueColumnId], DbType.Double, valueColumn, encoded),
            };
        }

        private static (TableDescriptor.ColumnInfo Column, SqlValue Node) Column(TableDescriptor.ColumnInfo column, DbType type, string valueColumn, object encoded)
            => (column, new SqlValue(column.Name == valueColumn ? encoded : null, type));
    }
}
