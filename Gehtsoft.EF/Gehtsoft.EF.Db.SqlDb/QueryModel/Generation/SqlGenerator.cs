using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>
    /// The standard generator: turns a statement of the model into SQL (DESIGN.md §9). A dialect derives from it
    /// and overrides what differs: a rewrite of the tree (<see cref="Rewrite"/>) or the rendering of one kind of
    /// node (one virtual method per kind).
    /// </summary>
    /// <remarks>
    /// Stateless: one instance per dialect; the state of a compilation is in <see cref="SqlWriter"/>.
    /// In Phase 1 the leaves that differ per database (functions, JSON, geometry) are delegated to the string
    /// methods of <see cref="SqlDbLanguageSpecifics"/>.
    /// </remarks>
    internal partial class SqlGenerator
    {
        private const string WhereKeyword = " WHERE ";

        public SqlGenerator(SqlDbLanguageSpecifics specifics)
        {
            Specifics = specifics ?? throw new ArgumentNullException(nameof(specifics));
        }

        public SqlDbLanguageSpecifics Specifics { get; }

        /// <summary>The text the dialect writes before the name of a parameter (Phase 8: read by the tests that expect it).</summary>
        public string ParameterPrefix => Specifics.ParameterInQueryPrefix;

        /// <summary>The keyword the dialect writes between a table and its alias; empty or null when it writes none.</summary>
        public string TableAliasKeyword => Specifics.TableAliasInSelect;

        // the text the GROUP BY completion compares, made once per generator
        private Func<SqlExpr, string> mGroupByText;

        // ---- compile -----------------------------------------------------------------------------------

        public CompiledCommand Compile(SqlStatement statement, SqlCompileOptions options = null)
        {
            if (statement == null)
                throw new ArgumentNullException(nameof(statement));
            options = options ?? SqlCompileOptions.Default;
            if (options.Freeze)
                statement.Freeze();

            SqlStatement rewritten = Rewrite(statement, options);
            // the names callers bind matter only to the names the generator makes up (own mode)
            var writer = new SqlWriter(Specifics, options,
                                       options.Naming == SqlNamingMode.Own ? CallerParameterNames(rewritten) : Array.Empty<string>());
            RenderRewritten(rewritten, writer);

            IReadOnlyList<CompiledResultColumn> columns = Array.Empty<CompiledResultColumn>();
            if (!options.TextOnly && rewritten is SqlQueryStatement query)
            {
                var described = new List<CompiledResultColumn>(query.ResultColumns.Count);
                columns = described;
                for (int i = 0; i < query.ResultColumns.Count; i++)
                {
                    SqlResultColumn column = query.ResultColumns[i];
                    described.Add(new CompiledResultColumn(i, ResultName(query, i), column.DbType, column.Decoder, column.Root));
                }
            }

            return new CompiledCommand(writer.ToString(), KindOf(rewritten), writer.Parameters, columns,
                                       SqlGeneratedKeyStyle.None, null, writer.Diagnostics, writer.Prefix);
        }

        /// <summary>
        /// The text a statement has inside the query that embeds it, compiled on its own for a check of its text.
        ///
        /// A source of an enclosing query (a correlated reference) is named, not an error, as in
        /// [c]ExpressionText[/c]; the text is not a command to run.
        /// </summary>
        internal string EmbeddedText(SqlStatement statement, SqlCompileOptions options = null)
        {
            if (statement == null)
                throw new ArgumentNullException(nameof(statement));
            options = options ?? SqlCompileOptions.Default;
            SqlStatement rewritten = Rewrite(statement, options);
            var writer = new SqlWriter(Specifics, options, Array.Empty<string>(), true);
            RenderRewritten(rewritten, writer);
            return writer.Prefix == null ? writer.ToString() : writer.Prefix + writer.ToString();
        }

        /// <summary>
        /// The walk of a hierarchy as a query of its own: its rows (id, parent, level) as the dialect selects them, not
        /// wrapped in a derived table, as the hierarchical builder wrote it (Phase 2, step 4).
        /// </summary>
        public CompiledCommand CompileHierarchy(SqlHierarchySource hierarchy, SqlCompileOptions options = null)
        {
            if (hierarchy == null)
                throw new ArgumentNullException(nameof(hierarchy));
            options = options ?? SqlCompileOptions.Default;
            var writer = new SqlWriter(Specifics, options, Array.Empty<string>());
            writer.PushScope();
            RenderHierarchy(hierarchy, writer);
            var columns = new List<CompiledResultColumn>();
            foreach (SqlResultColumn column in hierarchy.OutputColumns)
                columns.Add(new CompiledResultColumn(columns.Count, column.Name, column.DbType, null, column));
            return new CompiledCommand(writer.ToString(), SqlCommandKind.Select, writer.Parameters, columns,
                                       SqlGeneratedKeyStyle.None, null, writer.Diagnostics, writer.Prefix);
        }

        /// <summary>
        /// The text of one expression on its own, outside any statement, for the parts of the string API that
        /// return text (Phase 2 plan, step 0). A source is named by its transitional name (or by its own-mode name
        /// in the order met); a source in no scope is not a diagnostic here.
        /// </summary>
        public string ExpressionText(SqlExpr expression, SqlCompileOptions options = null)
        {
            if (expression == null)
                throw new ArgumentNullException(nameof(expression));
            var writer = new SqlWriter(Specifics, options ?? SqlCompileOptions.Default, Array.Empty<string>(), true);
            writer.PushScope();
            RenderValue(expression, writer);
            return writer.ToString();
        }

        /// <summary>
        /// The tree passes applied to a statement right before it is rendered (nested statements included, each
        /// when it is rendered). Each pass returns the same instance when it has nothing to do and never changes
        /// its input. A dialect adds its own passes by overriding and calling the base.
        /// </summary>
        protected internal virtual SqlStatement Rewrite(SqlStatement statement, SqlCompileOptions options)
        {
            options = options ?? SqlCompileOptions.Default;
            // the mark of the statement as it is given: the lowering makes a new statement
            bool normalizeBooleans = options.NormalizeBooleans || statement.NormalizesBooleans;
            // first the logical nodes of the entity layer (Phase 5): a statement that holds one is marked when it is built
            if (statement.NeedsLowering)
                statement = EntityQueries.DynamicPropertyLowering.Lower(statement);
            // by text too: a column and the same column written as transitional text are one GROUP BY item; always
            // in transitional names, which differ per source (a standalone text in own names starts at t0 every time)
            statement = SqlRewrites.CompleteGroupBy(statement, Specifics, mGroupByText ?? (mGroupByText = e => ExpressionText(e, SqlCompileOptions.Default)));
            if (normalizeBooleans)
                statement = SqlRewrites.NormalizeBooleans(statement, Specifics.BooleanIsValue);
            statement = SqlRewrites.WrapGeometryValues(statement);
            return statement;
        }

        private static SqlCommandKind KindOf(SqlStatement statement)
        {
            switch (statement)
            {
                case SqlQueryStatement _: return SqlCommandKind.Select;
                case SqlInsert _: return SqlCommandKind.Insert;
                case SqlUpdate _: return SqlCommandKind.Update;
                case SqlDelete _: return SqlCommandKind.Delete;
                default: return SqlCommandKind.Batch;
            }
        }

        // The names of the parameters callers bind themselves, so that generated names never take them.
        private static IEnumerable<string> CallerParameterNames(SqlStatement statement)
        {
            var names = new List<string>();
            foreach (SqlExpr e in SqlWalk.AllExpressions(statement))
                if (e is SqlParam p)
                    names.Add(p.Name);
            return names;
        }

        // ---- statements --------------------------------------------------------------------------------

        /// <summary>Rewrites and renders a statement (a nested one, or a whole statement into a writer).</summary>
        public void RenderStatement(SqlStatement statement, SqlWriter w) => RenderRewritten(Rewrite(statement, w.Options), w);

        private void RenderRewritten(SqlStatement statement, SqlWriter w)
        {
            switch (statement)
            {
                case SqlSelect select:
                    RenderSelect(select, w);
                    break;
                case SqlUnion union:
                    RenderUnion(union, w);
                    break;
                case SqlHierarchyQuery hierarchy:
                    w.PushScope();
                    try
                    {
                        RenderHierarchy(hierarchy.Hierarchy, w);
                    }
                    finally
                    {
                        w.PopScope();
                    }
                    break;
                case SqlInsert insert:
                    RenderInsert(insert, w);
                    break;
                case SqlUpdate update:
                    RenderUpdate(update, w);
                    break;
                case SqlDelete delete:
                    RenderDelete(delete, w);
                    break;
                case SqlBatch batch:
                    RenderBatch(batch, w);
                    break;
                default:
                    throw new ArgumentException($"Unknown statement {statement.GetType().Name}", nameof(statement));
            }
        }

        protected virtual void RenderSelect(SqlSelect select, SqlWriter w)
        {
            if (select.From.Count == 0)
                throw new InvalidOperationException("A select needs at least one source");
            w.PushScope();
            try
            {
                if (select.TransitionalPrefix != null)
                    w.SetPrefix(select.TransitionalPrefix);
                if (select.With.Count > 0)
                    RenderWith(select, w);
                foreach (SqlFromItem item in select.From)
                    w.Declare(item.Source);

                w.Append("SELECT ");
                if (select.Distinct)
                    w.Append("DISTINCT ");
                RenderColumns(select, w);
                w.Append(" FROM ");
                RenderFrom(select, w);

                if (select.Where != null)
                {
                    w.Append(WhereKeyword);
                    RenderCondition(select.Where, w);
                }
                if (select.GroupBy.Count > 0)
                {
                    w.Append(" GROUP BY ");
                    RenderList(select.GroupBy, w);
                }
                if (select.Having != null)
                {
                    w.Append(" HAVING ");
                    RenderCondition(select.Having, w);
                }
                if (select.OrderBy.Count > 0)
                {
                    w.Append(" ORDER BY ");
                    for (int i = 0; i < select.OrderBy.Count; i++)
                    {
                        if (i > 0)
                            w.Append(", ");
                        RenderValue(select.OrderBy[i].Expression, w);
                        if (select.OrderBy[i].Direction == SortDir.Desc)
                            w.Append(" DESC");
                    }
                }
                RenderPaging(select, w);
            }
            finally
            {
                w.PopScope();
            }
        }

        protected virtual void RenderWith(SqlSelect select, SqlWriter w)
        {
            bool recursive = false;
            foreach (SqlCte cte in select.With)
                recursive |= cte.Recursive;
            w.Append(recursive ? "WITH RECURSIVE " : "WITH ");
            for (int i = 0; i < select.With.Count; i++)
            {
                if (i > 0)
                    w.Append(", ");
                SqlCte cte = select.With[i];
                w.Append(w.Declare(cte)).Append(" AS (");
                RenderStatement(cte.Query, w);
                w.Append(')');
            }
            w.Append(' ');
        }

        protected virtual void RenderColumns(SqlSelect select, SqlWriter w)
        {
            if (select.Columns.Count == 0)
            {
                w.Append('*');
                return;
            }
            for (int i = 0; i < select.Columns.Count; i++)
            {
                if (i > 0)
                    w.Append(", ");
                SqlResultColumn column = select.Columns[i];
                RenderValue(column.Expression, w);
                if (column.Name != null || NaturalName(column.Expression) == null)
                    w.Append(" AS ").Append(ResultName(select, i));
            }
        }

        protected virtual void RenderFrom(SqlSelect select, SqlWriter w)
        {
            for (int i = 0; i < select.From.Count; i++)
            {
                SqlFromItem item = select.From[i];
                if (i > 0)
                    w.Append(JoinKeyword(item.JoinType));
                if (item.Derived && item.Source is SqlTableSource derived)
                {
                    w.Append("(SELECT * FROM ").Append(derived.Table.Name).Append(')');
                    AppendAlias(w.AliasOf(derived), w);
                }
                else
                    RenderSource(item.Source, w);
                if (i > 0 && item.JoinType != TableJoinType.None)
                {
                    w.Append(" ON ");
                    RenderCondition(item.On, w);
                }
            }
        }

        protected virtual string JoinKeyword(TableJoinType joinType)
        {
            switch (joinType)
            {
                case TableJoinType.None:
                    return ", ";
                case TableJoinType.Inner:
                    return " INNER JOIN ";
                case TableJoinType.Left:
                    return " LEFT JOIN ";
                // RIGHT and FULL OUTER silently becoming INNER would lose rows
                case TableJoinType.Right:
                    if (!Specifics.RightJoinSupported)
                        throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
                    return " RIGHT JOIN ";
                case TableJoinType.Outer:
                    if (!Specifics.OuterJoinSupported)
                        throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
                    return " FULL OUTER JOIN ";
                default:
                    throw new ArgumentOutOfRangeException(nameof(joinType));
            }
        }

        protected virtual void RenderSource(SqlSource source, SqlWriter w)
        {
            string alias = w.AliasOf(source);
            switch (source)
            {
                case SqlTableSource table:
                    w.Append(table.Table.Name);
                    break;
                case SqlQuerySource query:
                    w.Append('(');
                    RenderStatement(query.Query, w);
                    w.Append(')');
                    break;
                case SqlCteSource cte:
                    w.Append(w.NameOf(cte.Cte));
                    break;
                case SqlHierarchySource hierarchy:
                    w.Append('(');
                    RenderHierarchy(hierarchy, w);
                    w.Append(')');
                    break;
                default:
                    throw new ArgumentException($"Unknown source {source.GetType().Name}", nameof(source));
            }
            AppendAlias(alias, w);
        }

        protected void AppendAlias(string alias, SqlWriter w)
        {
            string keyword = Specifics.TableAliasInSelect;
            w.Append(' ');
            if (!string.IsNullOrEmpty(keyword))
                w.Append(keyword).Append(' ');
            w.Append(alias);
        }

        /// <summary>
        /// The standard form of a hierarchy: a recursive CTE inside a derived table. Valid where a derived table may
        /// have its own WITH (SQLite, PostgreSQL); other dialects override it (Phase 2).
        /// </summary>
        protected virtual void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string tree = w.InternalName("hier", hierarchy.TransitionalTree);
            string step = w.InternalName("hier", hierarchy.TransitionalStep);
            string table = hierarchy.Table.Name;
            string id = hierarchy.Table.PrimaryKey.Name;
            string parent = hierarchy.ParentColumn.Name;
            string keyword = string.IsNullOrEmpty(Specifics.TableAliasInSelect) ? " " : " " + Specifics.TableAliasInSelect + " ";

            w.Append("WITH RECURSIVE ").Append(tree).Append(hierarchy.IdOnly ? " (id) AS (" : " (id, parent, level) AS (");
            w.Append("SELECT ").Append(id).Append(hierarchy.IdOnly ? "" : ", " + parent + ", 1");
            w.Append(" FROM ").Append(table).Append(WhereKeyword);
            if (hierarchy.Root == null)
                w.Append(parent).Append(" IS NULL");
            else
            {
                w.Append(id).Append(" = ");
                RenderOperand(hierarchy.Root, PrecedenceComparison, w);
            }
            w.Append(" UNION ALL SELECT ").Append(step).Append('.').Append(id);
            if (!hierarchy.IdOnly)
                w.Append(", ").Append(step).Append('.').Append(parent).Append(", ").Append(tree).Append(".level + 1");
            w.Append(" FROM ").Append(table).Append(keyword).Append(step);
            w.Append(" INNER JOIN ").Append(tree).Append(" ON ").Append(step).Append('.').Append(parent).Append(" = ").Append(tree).Append(".id)");
            w.Append(hierarchy.IdOnly ? " SELECT DISTINCT id FROM " : " SELECT id, parent, level FROM ").Append(tree);
        }

        /// <summary>
        /// LIMIT / OFFSET in the standard form, with today's rule that an OFFSET without a LIMIT gets a large LIMIT
        /// where the dialect requires one.
        /// </summary>
        protected virtual void RenderPaging(SqlSelect select, SqlWriter w)
        {
            if (select.Limit > 0 && select.Skip > 0)
                w.Append(" LIMIT ").Append(select.Limit).Append(" OFFSET ").Append(select.Skip);
            else if (select.Limit > 0)
                w.Append(" LIMIT ").Append(select.Limit);
            else if (select.Skip > 0)
            {
                if (Specifics.SelectRequiresLimitWhenOffsetIsSet)
                    w.Append(" LIMIT 1000000 OFFSET ").Append(select.Skip);
                else
                    w.Append(" OFFSET ").Append(select.Skip);
            }
        }

        protected virtual void RenderUnion(SqlUnion union, SqlWriter w)
        {
            if (union.Parts.Count < 2)
                throw new InvalidOperationException("A union needs at least two queries");
            for (int i = 0; i < union.Parts.Count; i++)
            {
                if (i > 0)
                    w.Append(union.Parts[i].All ? " UNION ALL " : " UNION ");
                RenderStatement(union.Parts[i].Query, w);
            }
            if (union.OrderBy.Count > 0)
            {
                w.Append(" ORDER BY ");
                for (int i = 0; i < union.OrderBy.Count; i++)
                {
                    if (i > 0)
                        w.Append(", ");
                    int index = IndexOf(union.ResultColumns, union.OrderBy[i].Column);
                    if (index < 0)
                        throw new InvalidOperationException("A union is ordered by the result columns of its first query");
                    w.Append(ResultName(union, index));
                    if (union.OrderBy[i].Direction == SortDir.Desc)
                        w.Append(" DESC");
                }
            }
        }

        protected virtual void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            if (insert.ReturnGeneratedKey)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            RenderInsertStatement(insert, w, null);
        }

        /// <summary>
        /// Whether the dialect reads back a generated key (<see cref="SqlInsert.ReturnGeneratedKey"/>); the standard
        /// dialect does not, as the base insert builder did not.
        /// </summary>
        protected internal virtual bool ReturnsGeneratedKeys => false;

        /// <summary>
        /// TRANSITIONAL (Phase 2, step 5): the text of a subquery assigned by UPDATE ... SET, which is text in this phase
        /// (Phase 2 plan, rule 4). A dialect that must change it (MySQL 8) does so here; it becomes a rewrite of the
        /// statement when subqueries are live (Phase 4).
        /// </summary>
        protected internal virtual string TransitionalSetSubquery(TableDescriptor target, string subquery) => subquery;

        /// <summary>The autoincrement column of a table, or null.</summary>
        protected static TableDescriptor.ColumnInfo AutoIncrementColumn(TableDescriptor table)
        {
            foreach (TableDescriptor.ColumnInfo column in table)
                if (column.Autoincrement)
                    return column;
            return null;
        }

        /// <summary>
        /// The INSERT itself, for the dialects to package: <paramref name="output"/> is a clause between the column list
        /// and VALUES or the query (the OUTPUT of SQL Server), or null.
        /// </summary>
        protected void RenderInsertStatement(SqlInsert insert, SqlWriter w, string output)
        {
            bool layout = w.Options.BuilderLayout;
            w.PushScope();
            try
            {
                w.Declare(insert.Target, insert.Target.Table.Name);
                w.Append("INSERT INTO ").Append(insert.Target.Table.Name);
                if (insert.Source != null)
                {
                    w.Append(layout ? " ( " : " (");
                    for (int i = 0; i < insert.SourceColumns.Count; i++)
                    {
                        if (i > 0)
                            w.Append(", ");
                        w.Append(insert.SourceColumns[i].Name);
                    }
                    w.Append(") ");
                    if (output != null)
                        w.Append(output).Append(' ');
                    RenderStatement(insert.Source, w);
                }
                else if (insert.Values.Count == 0)
                {
                    if (output != null)
                        w.Append(' ').Append(output);
                    w.Append(' ').Append(EmptyInsertClause);
                }
                else
                {
                    w.Append(layout ? " ( " : " (");
                    for (int i = 0; i < insert.Values.Count; i++)
                    {
                        if (i > 0)
                            w.Append(", ");
                        w.Append(insert.Values[i].Column.Name);
                    }
                    w.Append(") ");
                    if (output != null)
                        w.Append(output).Append(' ');
                    w.Append("VALUES (");
                    for (int i = 0; i < insert.Values.Count; i++)
                    {
                        if (i > 0)
                            w.Append(", ");
                        RenderValue(insert.Values[i].Value, w);
                    }
                    w.Append(layout ? " ) " : ")");
                }
            }
            finally
            {
                w.PopScope();
            }
        }

        protected virtual string EmptyInsertClause => "DEFAULT VALUES";

        protected virtual void RenderUpdate(SqlUpdate update, SqlWriter w)
        {
            w.PushScope();
            try
            {
                // the target is qualified by its name: SQLite does not allow an alias on it
                w.Declare(update.Target, update.Target.Table.Name);
                w.Append("UPDATE ").Append(update.Target.Table.Name).Append(" SET ");
                for (int i = 0; i < update.Set.Count; i++)
                {
                    if (i > 0)
                        w.Append(", ");
                    w.Append(update.Set[i].Column.Name).Append(w.Options.BuilderLayout ? "=" : " = ");
                    RenderValue(update.Set[i].Value, w);
                }
                if (update.Where != null)
                {
                    w.Append(WhereKeyword);
                    RenderCondition(update.Where, w);
                }
            }
            finally
            {
                w.PopScope();
            }
        }

        protected virtual void RenderDelete(SqlDelete delete, SqlWriter w)
        {
            w.PushScope();
            try
            {
                w.Declare(delete.Target, delete.Target.Table.Name);
                w.Append("DELETE FROM ").Append(delete.Target.Table.Name);
                if (delete.Where != null)
                {
                    w.Append(WhereKeyword);
                    RenderCondition(delete.Where, w);
                }
            }
            finally
            {
                w.PopScope();
            }
        }

        /// <summary>Several statements in one command, the way MultiSqlQueryBuilder joins them today.</summary>
        protected virtual void RenderBatch(SqlBatch batch, SqlWriter w)
        {
            w.Append(Specifics.PreBlock);
            foreach (SqlStatement statement in batch.Statements)
            {
                RenderStatement(statement, w);
                w.Append(DirectStepEnd);
            }
            w.Append(Specifics.PostBlock);
        }

        // ---- result column names -----------------------------------------------------------------------

        /// <summary>
        /// The name a column has in the result: the explicit name; otherwise the column's own name for a plain
        /// column reference; otherwise column1, column2, … counted over the unnamed expressions of the query.
        /// </summary>
        public string ResultName(SqlQueryStatement query, int index)
        {
            if (query is SqlUnion union)
                return ResultName(union.Parts[0].Query, index);
            // a hierarchy names its columns (id, parent, level)
            if (!(query is SqlSelect select))
                return query.ResultColumns[index].Name;
            SqlResultColumn column = select.Columns[index];
            if (column.Name != null)
                return column.Name;
            string natural = NaturalName(column.Expression);
            if (natural != null)
                return natural;
            int generated = 0;
            for (int i = 0; i <= index; i++)
                if (select.Columns[i].Name == null && NaturalName(select.Columns[i].Expression) == null)
                    generated++;
            return "column" + generated.ToString(CultureInfo.InvariantCulture);
        }

        private string NaturalName(SqlExpr expression)
        {
            switch (expression)
            {
                case SqlColumnRef column:
                    return column.Column.Name;
                case SqlOutputRef output:
                    return OutputName(output.Source, output.Column);
                default:
                    return null;
            }
        }

        /// <summary>The name of a column of a derived table, a CTE or a hierarchy, as its query names it.</summary>
        protected string OutputName(SqlSource source, SqlResultColumn column)
        {
            SqlQueryStatement query;
            if (source is SqlQuerySource q)
                query = q.Query;
            else if (source is SqlCteSource c)
                query = c.Cte.Query;
            else if (source is SqlHierarchySource h)
                return HierarchyColumnName(h, column);
            else
                return column.Name;
            if (query is SqlHierarchyQuery hierarchyQuery)
                return HierarchyColumnName(hierarchyQuery.Hierarchy, column);
            int index = IndexOf(query.ResultColumns, column);
            if (index < 0)
                throw new InvalidOperationException("The column is not a result column of the source it is read from");
            return ResultName(query, index);
        }

        /// <summary>
        /// The name of a column of a hierarchy (id, parent, level) as the dialect writes it, in the walk and in a reference
        /// to it from the query around it.
        /// </summary>
        protected virtual string HierarchyColumnName(SqlHierarchySource hierarchy, SqlResultColumn column) => column.Name;

        private static int IndexOf(IReadOnlyList<SqlResultColumn> columns, SqlResultColumn column)
        {
            for (int i = 0; i < columns.Count; i++)
                if (ReferenceEquals(columns[i], column))
                    return i;
            return -1;
        }

        // ---- expressions -------------------------------------------------------------------------------

        protected const int PrecedenceOr = 10;
        protected const int PrecedenceAnd = 20;
        protected const int PrecedenceNot = 30;
        protected const int PrecedenceComparison = 40;
        protected const int PrecedenceAdditive = 50;
        protected const int PrecedenceMultiplicative = 60;
        protected const int PrecedenceAtom = 100;

        // Transitional text that is a plain name, number or parameter needs no parentheses around it.
        private static readonly Regex gAtomText = new Regex(@"\A[A-Za-z0-9_{}@:.$]+\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        /// <summary>Whether transitional text is a plain name, number or parameter, which needs no parentheses.</summary>
        internal static bool IsAtomText(string text) => gAtomText.IsMatch(text);

        protected virtual int Precedence(SqlExpr e)
        {
            switch (e)
            {
                case SqlLogical l:
                    if (l.Parenthesized)
                        return PrecedenceAtom;  // it puts itself in parentheses
                    return l.Op == SqlLogicalOp.Or ? PrecedenceOr : PrecedenceAnd;
                case SqlNot _:
                    return PrecedenceNot;
                case SqlBinary b:
                    if (SqlBinary.IsComparison(b.Op))
                        return PrecedenceComparison;
                    return b.Op == SqlBinaryOp.Multiply || b.Op == SqlBinaryOp.Divide ? PrecedenceMultiplicative : PrecedenceAdditive;
                case SqlIsNull _:
                case SqlIn _:
                case SqlExists _:
                case SqlGeoPredicate _:
                    return PrecedenceComparison;
                case SqlCall c when c.Function == SqlFunctionId.Like || c.Function == SqlFunctionId.Concat:
                    return PrecedenceComparison;
                case SqlTransitionalText t:
                    return t.Verbatim || gAtomText.IsMatch(t.Text) ? PrecedenceAtom : 0;
                default:
                    return PrecedenceAtom;
            }
        }

        /// <summary>Renders an expression where a condition is expected (a clause or an operand of AND / OR / NOT).</summary>
        public void RenderCondition(SqlExpr e, SqlWriter w) => RenderExpr(e, w);

        /// <summary>Renders an expression where a value is expected.</summary>
        public void RenderValue(SqlExpr e, SqlWriter w) => RenderExpr(e, w);

        public void RenderExpr(SqlExpr e, SqlWriter w) => e.Accept(w.Visitor ?? (w.Visitor = new Dispatcher(this, w)));

        /// <summary>Renders an operand, in parentheses when it binds looser than its parent.</summary>
        protected void RenderOperand(SqlExpr e, int parentPrecedence, SqlWriter w, bool parenthesesOnEqual = true)
        {
            int precedence = Precedence(e);
            bool parentheses = precedence < parentPrecedence || (parenthesesOnEqual && precedence == parentPrecedence);
            if (parentheses)
                w.Append('(');
            RenderExpr(e, w);
            if (parentheses)
                w.Append(')');
        }

        protected void RenderList(IEnumerable<SqlExpr> items, SqlWriter w)
        {
            bool first = true;
            foreach (SqlExpr item in items)
            {
                if (!first)
                    w.Append(", ");
                first = false;
                RenderValue(item, w);
            }
        }

        private string[] RenderArguments(IReadOnlyList<SqlExpr> arguments, SqlWriter w, bool atomsOnly)
        {
            var result = new string[arguments.Count];
            for (int i = 0; i < arguments.Count; i++)
            {
                SqlExpr argument = arguments[i];
                result[i] = w.Capture(() =>
                {
                    if (atomsOnly)
                        RenderOperand(argument, PrecedenceAtom, w, false);
                    else
                        RenderValue(argument, w);
                });
            }
            return result;
        }

        private string Text(SqlExpr e, SqlWriter w) => e == null ? null : w.Capture(() => RenderValue(e, w));

        protected internal virtual void RenderColumnRef(SqlColumnRef node, SqlWriter w)
        {
            if (!w.UnqualifiedColumns)
                w.Append(w.AliasOf(node.Source)).Append('.');
            w.Append(node.Column.Name);
        }

        protected internal virtual void RenderOutputRef(SqlOutputRef node, SqlWriter w) =>
            w.Append(w.AliasOf(node.Source)).Append('.').Append(OutputName(node.Source, node.Column));

        protected internal virtual void RenderValueNode(SqlValue node, SqlWriter w) => w.Append(w.ValueParameter(node));

        protected internal virtual void RenderParam(SqlParam node, SqlWriter w) => w.Append(w.NamedParameter(node));

        protected internal virtual void RenderValueList(SqlValueList node, SqlWriter w) => RenderList(node.Items, w);

        protected internal virtual void RenderLiteral(SqlLiteral node, SqlWriter w)
        {
            if (node.Value is bool b)
                w.Append(b ? "(1 = 1)" : "(1 = 0)");
            else
                w.Append(node.NumberText);
        }

        protected internal virtual void RenderBinary(SqlBinary node, SqlWriter w)
        {
            if (node.Op == SqlBinaryOp.Concat)
            {
                string text = Specifics.GetSqlFunction(SqlFunctionId.Concat, RenderArguments(new[] { node.Left, node.Right }, w, true));
                w.Append(text ?? throw new EfSqlException(EfExceptionCode.FeatureNotSupported));
                return;
            }
            int precedence = Precedence(node);
            bool comparison = SqlBinary.IsComparison(node.Op);
            RenderOperand(node.Left, precedence, w, comparison);
            w.Append(' ').Append(OperatorText(node.Op)).Append(' ');
            RenderOperand(node.Right, precedence, w, true);
        }

        // the sign binds tighter than any operator: its operand is in parentheses unless it is an atom, and a sign is
        // never written next to another (-- starts a comment)
        protected internal virtual void RenderUnary(SqlUnary node, SqlWriter w)
        {
            w.Append(node.Op == SqlUnaryOp.Negate ? '-' : '+');
            if (node.Operand is SqlUnary)
            {
                w.Append('(');
                RenderExpr(node.Operand, w);
                w.Append(')');
            }
            else
                RenderOperand(node.Operand, PrecedenceAtom, w, false);
        }

        protected virtual string OperatorText(SqlBinaryOp op)
        {
            switch (op)
            {
                case SqlBinaryOp.Eq: return "=";
                case SqlBinaryOp.Neq: return "<>";
                case SqlBinaryOp.Ls: return "<";
                case SqlBinaryOp.Le: return "<=";
                case SqlBinaryOp.Gt: return ">";
                case SqlBinaryOp.Ge: return ">=";
                case SqlBinaryOp.Like: return "LIKE";
                case SqlBinaryOp.Add: return "+";
                case SqlBinaryOp.Subtract: return "-";
                case SqlBinaryOp.Multiply: return "*";
                case SqlBinaryOp.Divide: return "/";
                default: throw new ArgumentOutOfRangeException(nameof(op));
            }
        }

        protected internal virtual void RenderLogical(SqlLogical node, SqlWriter w)
        {
            int precedence = node.Op == SqlLogicalOp.Or ? PrecedenceOr : PrecedenceAnd;
            if (node.Parenthesized)
                w.Append('(');
            for (int i = 0; i < node.Operands.Count; i++)
            {
                if (i > 0)
                    w.Append(node.Op == SqlLogicalOp.And ? " AND " : " OR ");
                RenderOperand(node.Operands[i], precedence, w, false);
            }
            if (node.Parenthesized)
                w.Append(')');
        }

        protected internal virtual void RenderNot(SqlNot node, SqlWriter w)
        {
            w.Append("NOT (");
            RenderCondition(node.Operand, w);
            w.Append(')');
        }

        protected internal virtual void RenderIsNull(SqlIsNull node, SqlWriter w)
        {
            RenderOperand(node.Operand, PrecedenceComparison, w);
            w.Append(node.Negated ? " IS NOT NULL" : " IS NULL");
        }

        protected internal virtual void RenderIn(SqlIn node, SqlWriter w)
        {
            RenderOperand(node.Operand, PrecedenceComparison, w);
            if (node.Right is SqlTransitionalText text)
            {
                // as SqlDbLanguageSpecifics.GetOp did: text that starts with a parenthesis has its own
                w.Append(node.Negated ? " NOT IN " : " IN ");
                if (text.Text.StartsWith("(", StringComparison.Ordinal))
                    w.Append(text.Text);
                else
                    w.Append('(').Append(text.Text).Append(')');
                return;
            }
            w.Append(node.Negated ? " NOT IN (" : " IN (");
            if (node.Right is SqlSubquery subquery)
                RenderStatement(subquery.Query, w);
            else
                RenderValueList((SqlValueList)node.Right, w);
            w.Append(')');
        }

        protected internal virtual void RenderExists(SqlExists node, SqlWriter w)
        {
            w.Append(node.Negated ? "NOT EXISTS (" : "EXISTS (");
            RenderStatement(node.Subquery.Query, w);
            w.Append(')');
        }

        protected internal virtual void RenderSubquery(SqlSubquery node, SqlWriter w)
        {
            w.Append('(');
            RenderStatement(node.Query, w);
            w.Append(')');
        }

        protected internal virtual void RenderAggregate(SqlAggregate node, SqlWriter w)
        {
            w.Append(AggregateName(node.Function)).Append('(');
            if (node.Argument == null)
                w.Append('*');
            else
            {
                if (node.Distinct)
                    w.Append("DISTINCT ");
                RenderValue(node.Argument, w);
            }
            w.Append(')');
        }

        protected virtual string AggregateName(AggFn function)
        {
            switch (function)
            {
                case AggFn.Count: return "COUNT";
                case AggFn.Sum: return "SUM";
                case AggFn.Avg: return "AVG";
                case AggFn.Min: return "MIN";
                case AggFn.Max: return "MAX";
                default: throw new ArgumentOutOfRangeException(nameof(function));
            }
        }

        protected internal virtual void RenderCall(SqlCall node, SqlWriter w)
        {
            string text = Specifics.GetSqlFunction(node.Function, RenderArguments(node.Arguments, w, node.Function == SqlFunctionId.Like));
            w.Append(text ?? throw new EfSqlException(EfExceptionCode.FeatureNotSupported));
        }

        protected internal virtual void RenderNamedCall(SqlNamedCall node, SqlWriter w)
        {
            w.Append(node.Name).Append('(');
            RenderList(node.Arguments, w);
            w.Append(')');
        }

        protected internal virtual void RenderCase(SqlCase node, SqlWriter w)
        {
            w.Append("CASE");
            foreach (var (when, then) in node.Whens)
            {
                w.Append(" WHEN ");
                RenderCondition(when, w);
                w.Append(" THEN ");
                RenderValue(then, w);
            }
            if (node.Else != null)
            {
                w.Append(" ELSE ");
                RenderValue(node.Else, w);
            }
            w.Append(" END");
        }

        protected internal virtual void RenderJsonValue(SqlJsonValue node, SqlWriter w) =>
            w.Append(Specifics.JsonExtract(Text(node.Column, w), node.Path, node.ValueType, false));

        protected internal virtual void RenderGeoFunction(SqlGeoFunction node, SqlWriter w) =>
            w.Append(Specifics.GeometryFunction(new GeoFunctionRequest(node.Function, Text(node.A, w), Text(node.B, w), Text(node.Parameter, w), node.Srid, node.Tolerance)));

        protected internal virtual void RenderGeoPredicate(SqlGeoPredicate node, SqlWriter w) =>
            w.Append(Specifics.GeometryPredicate(new GeoPredicateRequest(node.Predicate, Text(node.A, w), Text(node.B, w), node.Distance, node.Tolerance)));

        protected internal virtual void RenderTransitionalText(SqlTransitionalText node, SqlWriter w) => w.Append(node.Text);

        /// <summary>The next value of a sequence: only a dialect that fills a column from a sequence has one.</summary>
        protected internal virtual void RenderSequenceValue(SqlSequenceValue node, SqlWriter w) =>
            throw new NotSupportedException($"The dialect has no sequence to give the next value of {node.Table.Name}.{node.Column.Name}");

        private sealed class Dispatcher : ISqlExprVisitor
        {
            private readonly SqlGenerator mGenerator;
            private readonly SqlWriter mWriter;

            public Dispatcher(SqlGenerator generator, SqlWriter writer)
            {
                mGenerator = generator;
                mWriter = writer;
            }

            public void Visit(SqlColumnRef node) => mGenerator.RenderColumnRef(node, mWriter);
            public void Visit(SqlOutputRef node) => mGenerator.RenderOutputRef(node, mWriter);
            public void Visit(SqlValue node) => mGenerator.RenderValueNode(node, mWriter);
            public void Visit(SqlParam node) => mGenerator.RenderParam(node, mWriter);
            public void Visit(SqlValueList node) => mGenerator.RenderValueList(node, mWriter);
            public void Visit(SqlLiteral node) => mGenerator.RenderLiteral(node, mWriter);
            public void Visit(SqlBinary node) => mGenerator.RenderBinary(node, mWriter);
            public void Visit(SqlUnary node) => mGenerator.RenderUnary(node, mWriter);
            public void Visit(SqlLogical node) => mGenerator.RenderLogical(node, mWriter);
            public void Visit(SqlNot node) => mGenerator.RenderNot(node, mWriter);
            public void Visit(SqlIsNull node) => mGenerator.RenderIsNull(node, mWriter);
            public void Visit(SqlIn node) => mGenerator.RenderIn(node, mWriter);
            public void Visit(SqlExists node) => mGenerator.RenderExists(node, mWriter);
            public void Visit(SqlSubquery node) => mGenerator.RenderSubquery(node, mWriter);
            public void Visit(SqlAggregate node) => mGenerator.RenderAggregate(node, mWriter);
            public void Visit(SqlCall node) => mGenerator.RenderCall(node, mWriter);
            public void Visit(SqlNamedCall node) => mGenerator.RenderNamedCall(node, mWriter);
            public void Visit(SqlCase node) => mGenerator.RenderCase(node, mWriter);
            public void Visit(SqlJsonValue node) => mGenerator.RenderJsonValue(node, mWriter);
            public void Visit(SqlGeoFunction node) => mGenerator.RenderGeoFunction(node, mWriter);
            public void Visit(SqlGeoPredicate node) => mGenerator.RenderGeoPredicate(node, mWriter);
            public void Visit(SqlTransitionalText node) => mGenerator.RenderTransitionalText(node, mWriter);
            public void Visit(SqlSequenceValue node) => mGenerator.RenderSequenceValue(node, mWriter);

            // a logical node: the entity layer lowers it before the statement is rendered (DESIGN.md §7)
            public void Visit(SqlDynamicPropertyRef node) =>
                throw new InvalidOperationException($"The dynamic property '{node.Name}' reached the generator: the statement that holds it was not lowered");
        }
    }
}
