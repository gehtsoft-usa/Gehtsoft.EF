using System;
using System.Collections.Generic;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// What stands in FROM (DESIGN.md §5.2). A source is an object with identity: two sources are the same only
    /// when they are the same object. It has no alias; the generator gives it one.
    /// </summary>
    internal abstract class SqlSource
    {
        protected SqlSource(string preferredName)
        {
            PreferredName = preferredName;
        }

        /// <summary>
        /// The alias the generator gives the source unless another node of the command has it (Phase 9 step 3): the
        /// name its builder chose (entity0, entity1 … in the order the builder added its sources). Null: the
        /// generator names it.
        /// </summary>
        public string PreferredName { get; }

        /// <summary>
        /// The name the last command compiled gave the source, or null if none has: not part of the model (a clone or
        /// a comparison ignores it), only what the tests read through QueryWithWhereBuilder.SourceName.
        /// </summary>
        internal string WrittenName { get; set; }

        /// <summary>
        /// The columns a <see cref="SqlOutputRef"/> can name: the result columns of a derived table or a CTE,
        /// the id / parent / level of a hierarchy. Empty for a table, whose columns are named by
        /// <see cref="SqlColumnRef"/>.
        /// </summary>
        public virtual IReadOnlyList<SqlResultColumn> OutputColumns => Array.Empty<SqlResultColumn>();

        /// <summary>A new source of the same kind and content, with its own identity.</summary>
        internal abstract SqlSource CloneSource(SqlCloner cloner);
    }

    /// <summary>A table or a view.</summary>
    internal sealed class SqlTableSource : SqlSource
    {
        public SqlTableSource(TableDescriptor table, string preferredName = null) : base(preferredName)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
        }

        public TableDescriptor Table { get; }

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlTableSource(Table, PreferredName);

        public override string ToString() => Table.Name;
    }

    /// <summary>A derived table: a query in FROM. Its columns are the result columns of the query.</summary>
    internal sealed class SqlQuerySource : SqlSource
    {
        public SqlQuerySource(SqlQueryStatement query, string preferredName = null) : base(preferredName)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
        }

        public SqlQueryStatement Query { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => Query.ResultColumns;

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlQuerySource((SqlQueryStatement)cloner.CloneStatement(Query), PreferredName);
    }

    /// <summary>A common table expression of an enclosing statement.</summary>
    internal sealed class SqlCte
    {
        public SqlCte(SqlQueryStatement query, bool recursive = false)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
            Recursive = recursive;
        }

        public SqlQueryStatement Query { get; }
        public bool Recursive { get; }
    }

    /// <summary>A reference to a CTE in FROM.</summary>
    internal sealed class SqlCteSource : SqlSource
    {
        public SqlCteSource(SqlCte cte, string preferredName = null) : base(preferredName)
        {
            Cte = cte ?? throw new ArgumentNullException(nameof(cte));
        }

        public SqlCte Cte { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => Cte.Query.ResultColumns;

        // The CTE itself belongs to the statement that declares it; the cloner maps it.
        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlCteSource(cloner.Map(Cte), PreferredName);
    }

    /// <summary>
    /// The walk of a self-referencing table: rows id, parent and level, from the roots (or from the root given
    /// by <see cref="Root"/>) down. The dialect turns it into a recursive CTE or CONNECT BY.
    /// </summary>
    internal sealed class SqlHierarchySource : SqlSource
    {
        public SqlHierarchySource(TableDescriptor table, TableDescriptor.ColumnInfo parentColumn, SqlExpr root, bool idOnly, string preferredName = null)
            : base(preferredName)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
            ParentColumn = parentColumn ?? throw new ArgumentNullException(nameof(parentColumn));
            if (table.PrimaryKey == null)
                throw new ArgumentException("The table has no primary key", nameof(table));
            Root = root;
            IdOnly = idOnly;
            Id = new SqlResultColumn(null, "id", table.PrimaryKey.DbType);
            Parent = idOnly ? null : new SqlResultColumn(null, "parent", parentColumn.DbType);
            Level = idOnly ? null : new SqlResultColumn(null, "level", DbType.Int32);
        }

        public TableDescriptor Table { get; }
        public TableDescriptor.ColumnInfo ParentColumn { get; }

        /// <summary>The id of the root to start from; null to start from every row without a parent.</summary>
        public SqlExpr Root { get; }

        public bool IdOnly { get; }

        /// <summary>The slots of the names the generator gives the CTE of the walk and its step (<see cref="SqlWriter.InternalName"/>).</summary>
        internal const int TreeSlot = 0, StepSlot = 1;

        public SqlResultColumn Id { get; }
        public SqlResultColumn Parent { get; }
        public SqlResultColumn Level { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => IdOnly ? new[] { Id } : new[] { Id, Parent, Level };

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlHierarchySource(Table, ParentColumn, cloner.CloneExpr(Root), IdOnly, PreferredName);
    }
}
