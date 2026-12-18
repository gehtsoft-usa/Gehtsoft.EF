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
    /// <remarks>
    /// Until the transition ends (PLAN.md §1.4) every source also has a transitional name, a name placeholder
    /// equal to what the builders hand out as its alias today, so that text written by a caller that has not
    /// moved to the model yet still names it correctly.
    /// </remarks>
    internal abstract class SqlSource
    {
        protected SqlSource(string transitionalName)
        {
            TransitionalName = transitionalName ?? QueryNames.Placeholder("entity");
        }

        /// <summary>The alias used in transitional mode: a name placeholder.</summary>
        public string TransitionalName { get; }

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
        public SqlTableSource(TableDescriptor table, string transitionalName = null) : base(transitionalName)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
        }

        public TableDescriptor Table { get; }

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlTableSource(Table);

        public override string ToString() => Table.Name;
    }

    /// <summary>A derived table: a query in FROM. Its columns are the result columns of the query.</summary>
    internal sealed class SqlQuerySource : SqlSource
    {
        public SqlQuerySource(SqlQueryStatement query, string transitionalName = null) : base(transitionalName)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
        }

        public SqlQueryStatement Query { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => Query.ResultColumns;

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlQuerySource((SqlQueryStatement)cloner.CloneStatement(Query));
    }

    /// <summary>A common table expression of an enclosing statement.</summary>
    internal sealed class SqlCte
    {
        public SqlCte(SqlQueryStatement query, bool recursive = false, string transitionalName = null)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
            Recursive = recursive;
            TransitionalName = transitionalName ?? QueryNames.Placeholder("cte");
        }

        public SqlQueryStatement Query { get; }
        public bool Recursive { get; }
        public string TransitionalName { get; }
    }

    /// <summary>A reference to a CTE in FROM.</summary>
    internal sealed class SqlCteSource : SqlSource
    {
        public SqlCteSource(SqlCte cte, string transitionalName = null) : base(transitionalName)
        {
            Cte = cte ?? throw new ArgumentNullException(nameof(cte));
        }

        public SqlCte Cte { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => Cte.Query.ResultColumns;

        // The CTE itself belongs to the statement that declares it; the cloner maps it.
        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlCteSource(cloner.Map(Cte));
    }

    /// <summary>
    /// The walk of a self-referencing table: rows id, parent and level, from the roots (or from the root given
    /// by <see cref="Root"/>) down. The dialect turns it into a recursive CTE or CONNECT BY.
    /// </summary>
    internal sealed class SqlHierarchySource : SqlSource
    {
        public SqlHierarchySource(TableDescriptor table, TableDescriptor.ColumnInfo parentColumn, SqlExpr root, bool idOnly, string transitionalName = null,
                                  string transitionalTree = null, string transitionalStep = null)
            : base(transitionalName ?? QueryNames.Placeholder("hier"))
        {
            TransitionalTree = transitionalTree ?? QueryNames.Placeholder("hier");
            TransitionalStep = transitionalStep ?? QueryNames.Placeholder("hier");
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

        /// <summary>
        /// The names, in transitional mode, of the CTE of the walk and of its step: given once, so that the walk is the
        /// same text wherever it is written (on its own, or nested in a query whose command carries its CTE in front).
        /// </summary>
        public string TransitionalTree { get; }

        public string TransitionalStep { get; }

        public SqlResultColumn Id { get; }
        public SqlResultColumn Parent { get; }
        public SqlResultColumn Level { get; }

        public override IReadOnlyList<SqlResultColumn> OutputColumns => IdOnly ? new[] { Id } : new[] { Id, Parent, Level };

        internal override SqlSource CloneSource(SqlCloner cloner) => new SqlHierarchySource(Table, ParentColumn, cloner.CloneExpr(Root), IdOnly);
    }
}
