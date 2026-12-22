using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>Turns a raw value read from the database into the value the caller expects.</summary>
    internal interface ISqlResultDecoder
    {
        object Decode(object value, SqlDbLanguageSpecifics specifics);
    }

    /// <summary>
    /// A column of a result (DESIGN.md §5.4). Readers hold this object, never a position: positions are given at
    /// compile.
    /// </summary>
    /// <remarks>
    /// A copy made by a pass links to the column of the first statement (<see cref="Root"/>), so the compiled
    /// ordinals map back to the objects the readers hold. A column a pass adds is marked <see cref="Added"/>, has
    /// no root and is never seen by a reader (Phase 0, spike A).
    /// </remarks>
    internal sealed class SqlResultColumn
    {
        private readonly string mName;

        public SqlResultColumn(SqlExpr expression, string name = null, DbType? dbType = null, ISqlResultDecoder decoder = null)
        {
            SqlNames.CheckColumnName(name, nameof(name));
            Expression = expression;
            mName = name;
            DbType = dbType ?? expression?.DbType ?? System.Data.DbType.Object;
            Decoder = decoder;
        }

        /// <summary>The expression; null only for the columns a source owns (a hierarchy's id, parent, level).</summary>
        public SqlExpr Expression { get; }

        /// <summary>
        /// The name the caller asked for, or the name after a source (<see cref="NamedAfter"/>); null to let the
        /// generator name the column.
        /// </summary>
        public string Name => mName ?? (NameSource?.PreferredName == null ? null : NameSource.PreferredName + "_" + NameSuffix);

        /// <summary>
        /// The source the column is named after, with <see cref="NameSuffix"/>: the columns of an entity read,
        /// <c>&lt;source&gt;_&lt;column&gt;</c> (Phase 9 step 1, decision 3). A copy keeps the source of the column it
        /// is copied from, so the name does not change with a clone or a rebind.
        /// </summary>
        public SqlSource NameSource { get; private set; }

        /// <summary>The part of the name after the source; see <see cref="NameSource"/>.</summary>
        public string NameSuffix { get; private set; }

        /// <summary>A column named after a source: <c>&lt;source&gt;_&lt;suffix&gt;</c>.</summary>
        public static SqlResultColumn NamedAfter(SqlExpr expression, SqlSource source, string suffix, DbType? dbType = null) =>
            new SqlResultColumn(expression, null, dbType)
            {
                NameSource = source ?? throw new ArgumentNullException(nameof(source)),
                NameSuffix = suffix ?? throw new ArgumentNullException(nameof(suffix)),
            };

        public DbType DbType { get; }
        public ISqlResultDecoder Decoder { get; private set; }

        /// <summary>The CLR type the value is read as; null to read it as the driver gives it.</summary>
        public Type ValueType { get; private set; }

        /// <summary>
        /// How the value is read (Phase 4, step 5): the type, and a decoder for a value whose stored form is not the
        /// value (a JSON bool or date, a dynamic property). Set by the owner of the column when it adds it.
        /// </summary>
        public SqlResultColumn ReadAs(Type valueType, ISqlResultDecoder decoder = null)
        {
            ValueType = valueType;
            if (decoder != null)
                Decoder = decoder;
            return this;
        }

        /// <summary>The column of the first statement this one was copied from; null in the first statement.</summary>
        public SqlResultColumn Origin { get; private set; }

        /// <summary>Added by a pass: no column of the first statement is behind it, and no reader sees it.</summary>
        public bool Added { get; private set; }

        /// <summary>The column of the first statement this one stands for; null for an added column.</summary>
        public SqlResultColumn Root => Added ? null : Origin ?? this;

        /// <summary>A column a pass adds.</summary>
        public static SqlResultColumn AddedColumn(SqlExpr expression, string name = null, DbType? dbType = null) =>
            new SqlResultColumn(expression, name, dbType) { Added = true };

        /// <summary>A copy of this column with another expression, linked to this column's root.</summary>
        public SqlResultColumn Copy(SqlExpr expression) =>
            new SqlResultColumn(expression, mName, DbType, Decoder) { Origin = Root, Added = Added, ValueType = ValueType, NameSource = NameSource, NameSuffix = NameSuffix };
    }

    /// <summary>ORDER BY item.</summary>
    internal sealed class SqlOrderItem
    {
        public SqlOrderItem(SqlExpr expression, SortDir direction = SortDir.Asc)
        {
            Expression = expression ?? throw new ArgumentNullException(nameof(expression));
            Direction = direction;
        }

        public SqlExpr Expression { get; }
        public SortDir Direction { get; }
    }

    /// <summary>An item of FROM: the first one is the root and has no join.</summary>
    internal sealed class SqlFromItem
    {
        public SqlFromItem(SqlSource source, TableJoinType joinType = TableJoinType.None, SqlExpr on = null)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            JoinType = joinType;
            On = on;
            if (joinType != TableJoinType.None && on == null)
                throw new ArgumentException("A join needs an ON condition", nameof(on));
        }

        public SqlSource Source { get; }
        public TableJoinType JoinType { get; }
        public SqlExpr On { get; }

        /// <summary>
        /// The table is read through a derived table of all its rows, <c>(SELECT * FROM table) alias</c>: a dialect
        /// rewrite for a subquery that may not read the table its statement changes (MySQL 8, error 1093).
        /// </summary>
        public bool Derived { get; private set; }

        public SqlFromItem WithOn(SqlExpr on) => new SqlFromItem(Source, JoinType, on) { Derived = Derived };

        public SqlFromItem AsDerived() => new SqlFromItem(Source, JoinType, On) { Derived = true };
    }

    /// <summary>column = value of INSERT and UPDATE.</summary>
    internal sealed class SqlAssignment
    {
        public SqlAssignment(TableDescriptor.ColumnInfo column, SqlExpr value)
        {
            Column = column ?? throw new ArgumentNullException(nameof(column));
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        public TableDescriptor.ColumnInfo Column { get; }
        public SqlExpr Value { get; }
    }

    /// <summary>A list of a statement that refuses changes once the statement is frozen.</summary>
    internal sealed class SqlNodeList<T> : Collection<T> where T : class
    {
        private readonly SqlStatement mOwner;

        public SqlNodeList(SqlStatement owner)
        {
            mOwner = owner;
        }

        protected override void InsertItem(int index, T item)
        {
            mOwner.CheckMutable();
            if (item == null)
                throw new ArgumentNullException(nameof(item));
            base.InsertItem(index, item);
        }

        protected override void SetItem(int index, T item)
        {
            mOwner.CheckMutable();
            if (item == null)
                throw new ArgumentNullException(nameof(item));
            base.SetItem(index, item);
        }

        protected override void RemoveItem(int index)
        {
            mOwner.CheckMutable();
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            mOwner.CheckMutable();
            base.ClearItems();
        }

        public void AddRange(IEnumerable<T> items)
        {
            foreach (T item in items)
                Add(item);
        }
    }

    /// <summary>
    /// What the generator does to a statement before it is rendered, as its builder marked it. A copy of a select, an
    /// update or a delete, and the one a builder makes, take the marks as a whole, so that a mark added here goes with
    /// them. An insert is never marked, and a lowered statement has no marks: the generator reads them before.
    /// </summary>
    internal struct SqlStatementMarks
    {
        /// <summary>See <see cref="SqlStatement.NeedsLowering"/>.</summary>
        public bool NeedsLowering { get; set; }

        /// <summary>See <see cref="SqlStatement.NormalizesBooleans"/>.</summary>
        public bool NormalizesBooleans { get; set; }
    }

    /// <summary>
    /// A statement of the model: a mutable container. Freezing it (and every statement nested in it) makes every
    /// change throw; whether compile freezes is the caller's policy (Phase 1 plan, §2).
    /// </summary>
    internal abstract class SqlStatement
    {
        private SqlStatementMarks mMarks;

        public bool IsFrozen { get; private set; }

        /// <summary>All the marks of the statement: what a copy of the statement takes.</summary>
        public SqlStatementMarks Marks
        {
            get => mMarks;
            set => mMarks = value;
        }

        /// <summary>
        /// The statement holds a logical node (<see cref="SqlLoweredExpr"/>), which the generator lowers before anything
        /// else; set by the builder that made it. A statement nested in it carries its own mark.
        /// </summary>
        public bool NeedsLowering
        {
            get => mMarks.NeedsLowering;
            set => mMarks.NeedsLowering = value;
        }

        /// <summary>
        /// The statement holds an expression of the LINQ compiler (Phase 6, decision 3): the generator normalises its
        /// booleans (a condition where a value is expected is a CASE on the dialects without a boolean value) whatever
        /// the compile options say. Set by the builder that made it; a statement nested in it carries its own mark.
        /// </summary>
        public bool NormalizesBooleans
        {
            get => mMarks.NormalizesBooleans;
            set => mMarks.NormalizesBooleans = value;
        }

        public void Freeze()
        {
            if (IsFrozen)
                return;
            IsFrozen = true;
            foreach (SqlStatement nested in NestedStatements())
                nested.Freeze();
        }

        internal void CheckMutable()
        {
            if (IsFrozen)
                throw new InvalidOperationException("The query is compiled and can no longer change; make a copy to change it");
        }

        protected T Mutate<T>(T value)
        {
            CheckMutable();
            return value;
        }

        /// <summary>The expressions written directly in this statement (not in nested statements).</summary>
        internal abstract IEnumerable<SqlExpr> OwnExpressions();

        /// <summary>The sources this statement declares.</summary>
        internal virtual IEnumerable<SqlSource> OwnSources() => Array.Empty<SqlSource>();

        /// <summary>The statements directly nested in this one: in sources, CTEs, union parts and subqueries.</summary>
        internal virtual IEnumerable<SqlStatement> NestedStatements()
        {
            foreach (SqlSource source in OwnSources())
                if (source is SqlQuerySource q)
                    yield return q.Query;
            foreach (SqlExpr expr in OwnExpressions())
                foreach (SqlSubquery subquery in Subqueries(expr))
                    yield return subquery.Query;
        }

        internal static IEnumerable<SqlSubquery> Subqueries(SqlExpr expr)
        {
            if (expr == null)
                yield break;
            if (expr is SqlSubquery s)
                yield return s;
            foreach (SqlExpr child in expr.Children)
                foreach (SqlSubquery nested in Subqueries(child))
                    yield return nested;
        }
    }

    /// <summary>A statement that returns rows: a select or a union.</summary>
    internal abstract class SqlQueryStatement : SqlStatement
    {
        public abstract IReadOnlyList<SqlResultColumn> ResultColumns { get; }
    }

    internal sealed class SqlSelect : SqlQueryStatement
    {
        private bool mDistinct;
        private SqlExpr mWhere, mHaving;
        private int mSkip, mLimit;

        public SqlSelect()
        {
            With = new SqlNodeList<SqlCte>(this);
            From = new SqlNodeList<SqlFromItem>(this);
            Columns = new SqlNodeList<SqlResultColumn>(this);
            GroupBy = new SqlNodeList<SqlExpr>(this);
            OrderBy = new SqlNodeList<SqlOrderItem>(this);
        }

        public SqlSelect(SqlSource root) : this()
        {
            From.Add(new SqlFromItem(root));
        }

        public SqlNodeList<SqlCte> With { get; }
        public SqlNodeList<SqlFromItem> From { get; }
        public SqlNodeList<SqlResultColumn> Columns { get; }
        public SqlNodeList<SqlExpr> GroupBy { get; }
        public SqlNodeList<SqlOrderItem> OrderBy { get; }

        public bool Distinct { get => mDistinct; set => mDistinct = Mutate(value); }
        public SqlExpr Where { get => mWhere; set => mWhere = Mutate(value); }
        public SqlExpr Having { get => mHaving; set => mHaving = Mutate(value); }

        /// <summary>Rows to skip; 0 for none.</summary>
        public int Skip { get => mSkip; set => mSkip = Mutate(value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value); }

        /// <summary>Rows to return; 0 for no limit.</summary>
        public int Limit { get => mLimit; set => mLimit = Mutate(value < 0 ? throw new ArgumentOutOfRangeException(nameof(value)) : value); }

        public override IReadOnlyList<SqlResultColumn> ResultColumns => Columns;

        internal override IEnumerable<SqlExpr> OwnExpressions()
        {
            foreach (SqlFromItem item in From)
            {
                if (item.On != null)
                    yield return item.On;
                if (item.Source is SqlHierarchySource h && h.Root != null)
                    yield return h.Root;
            }
            foreach (SqlResultColumn column in Columns)
                if (column.Expression != null)
                    yield return column.Expression;
            if (Where != null)
                yield return Where;
            foreach (SqlExpr expr in GroupBy)
                yield return expr;
            if (Having != null)
                yield return Having;
            foreach (SqlOrderItem item in OrderBy)
                yield return item.Expression;
        }

        internal override IEnumerable<SqlSource> OwnSources()
        {
            foreach (SqlFromItem item in From)
                yield return item.Source;
        }

        internal override IEnumerable<SqlStatement> NestedStatements()
        {
            foreach (SqlCte cte in With)
                yield return cte.Query;
            foreach (SqlStatement nested in base.NestedStatements())
                yield return nested;
        }
    }

    internal sealed class SqlUnionPart
    {
        public SqlUnionPart(SqlSelect query, bool all)
        {
            Query = query ?? throw new ArgumentNullException(nameof(query));
            All = all;
        }

        public SqlSelect Query { get; }

        /// <summary>UNION ALL rather than UNION; ignored for the first part.</summary>
        public bool All { get; }
    }

    internal sealed class SqlUnionOrder
    {
        public SqlUnionOrder(SqlResultColumn column, SortDir direction = SortDir.Asc)
        {
            Column = column ?? throw new ArgumentNullException(nameof(column));
            Direction = direction;
        }

        /// <summary>A result column of the first part.</summary>
        public SqlResultColumn Column { get; }
        public SortDir Direction { get; }
    }

    internal sealed class SqlUnion : SqlQueryStatement
    {
        public SqlUnion()
        {
            Parts = new SqlNodeList<SqlUnionPart>(this);
            OrderBy = new SqlNodeList<SqlUnionOrder>(this);
        }

        public SqlNodeList<SqlUnionPart> Parts { get; }
        public SqlNodeList<SqlUnionOrder> OrderBy { get; }

        public override IReadOnlyList<SqlResultColumn> ResultColumns =>
            Parts.Count > 0 ? Parts[0].Query.ResultColumns : Array.Empty<SqlResultColumn>();

        internal override IEnumerable<SqlExpr> OwnExpressions() => Array.Empty<SqlExpr>();

        internal override IEnumerable<SqlStatement> NestedStatements()
        {
            foreach (SqlUnionPart part in Parts)
                yield return part.Query;
        }
    }

    /// <summary>
    /// The walk of a hierarchy as a query of its own (its rows: id, parent, level), as the dialect selects them: the
    /// statement of the hierarchical builder, which can be nested in another statement.
    /// </summary>
    internal sealed class SqlHierarchyQuery : SqlQueryStatement
    {
        public SqlHierarchyQuery(SqlHierarchySource hierarchy)
        {
            Hierarchy = hierarchy ?? throw new ArgumentNullException(nameof(hierarchy));
        }

        public SqlHierarchySource Hierarchy { get; }

        public override IReadOnlyList<SqlResultColumn> ResultColumns => Hierarchy.OutputColumns;

        internal override IEnumerable<SqlExpr> OwnExpressions() =>
            Hierarchy.Root == null ? Array.Empty<SqlExpr>() : new[] { Hierarchy.Root };
    }

    internal enum SqlIdentityMode
    {
        /// <summary>The database generates the autoincrement column.</summary>
        Generated,

        /// <summary>The statement gives the autoincrement column explicitly.</summary>
        Explicit,
    }

    /// <summary>INSERT of values (<see cref="Values"/>) or of the rows of a query (<see cref="Source"/>).</summary>
    internal sealed class SqlInsert : SqlStatement
    {
        private SqlQueryStatement mSource;
        private SqlIdentityMode mIdentityMode;
        private bool mReturnGeneratedKey;

        public SqlInsert(SqlTableSource target)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            Values = new SqlNodeList<SqlAssignment>(this);
            SourceColumns = new SqlNodeList<TableDescriptor.ColumnInfo>(this);
        }

        public SqlTableSource Target { get; }
        public SqlNodeList<SqlAssignment> Values { get; }

        /// <summary>The query whose rows are inserted into <see cref="SourceColumns"/>; null for an insert of values.</summary>
        public SqlQueryStatement Source { get => mSource; set => mSource = Mutate(value); }

        public SqlNodeList<TableDescriptor.ColumnInfo> SourceColumns { get; }
        public SqlIdentityMode IdentityMode { get => mIdentityMode; set => mIdentityMode = Mutate(value); }
        public bool ReturnGeneratedKey { get => mReturnGeneratedKey; set => mReturnGeneratedKey = Mutate(value); }

        internal override IEnumerable<SqlExpr> OwnExpressions()
        {
            foreach (SqlAssignment assignment in Values)
                yield return assignment.Value;
        }

        internal override IEnumerable<SqlSource> OwnSources()
        {
            yield return Target;
        }

        internal override IEnumerable<SqlStatement> NestedStatements()
        {
            if (Source != null)
                yield return Source;
            foreach (SqlStatement nested in base.NestedStatements())
                yield return nested;
        }
    }

    internal sealed class SqlUpdate : SqlStatement
    {
        private SqlExpr mWhere;

        public SqlUpdate(SqlTableSource target)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            Set = new SqlNodeList<SqlAssignment>(this);
        }

        public SqlTableSource Target { get; }
        public SqlNodeList<SqlAssignment> Set { get; }
        public SqlExpr Where { get => mWhere; set => mWhere = Mutate(value); }

        internal override IEnumerable<SqlExpr> OwnExpressions()
        {
            foreach (SqlAssignment assignment in Set)
                yield return assignment.Value;
            if (Where != null)
                yield return Where;
        }

        internal override IEnumerable<SqlSource> OwnSources()
        {
            yield return Target;
        }
    }

    internal sealed class SqlDelete : SqlStatement
    {
        private SqlExpr mWhere;

        public SqlDelete(SqlTableSource target)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public SqlTableSource Target { get; }
        public SqlExpr Where { get => mWhere; set => mWhere = Mutate(value); }

        internal override IEnumerable<SqlExpr> OwnExpressions()
        {
            if (Where != null)
                yield return Where;
        }

        internal override IEnumerable<SqlSource> OwnSources()
        {
            yield return Target;
        }
    }

    /// <summary>Statements meant to run together; how is the dialect's packaging.</summary>
    internal sealed class SqlBatch : SqlStatement
    {
        public SqlBatch()
        {
            Statements = new SqlNodeList<SqlStatement>(this);
        }

        public SqlNodeList<SqlStatement> Statements { get; }

        internal override IEnumerable<SqlExpr> OwnExpressions() => Array.Empty<SqlExpr>();
        internal override IEnumerable<SqlStatement> NestedStatements() => Statements;
    }
}
