using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// The Oracle generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix, alias
    /// keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal partial class OracleSqlGenerator : SqlGenerator
    {
        public OracleSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override bool ReturnsGeneratedKeys => true;

        /// <summary>
        /// Oracle takes no ORDER BY in the query of IN, EXISTS or a scalar subquery unless the query is paged (it takes
        /// one in a derived table): there the order of a query that is not paged is dropped, as it means nothing.
        /// </summary>
        protected internal override SqlQueryStatement Embedded(SqlQueryStatement query, bool inExpression) =>
            inExpression ? SqlRewrites.WithoutOrderUnlessPaged(query) : query;

        protected internal override SqlStatement Rewrite(SqlStatement statement, SqlCompileOptions options)
        {
            statement = base.Rewrite(statement, options);
            return statement is SqlInsert insert ? WithSequenceValue(insert) : statement;
        }

        // The sequence that feeds the autoincrement column, as the Oracle DDL creates it.
        private static string Sequence(TableDescriptor table, TableDescriptor.ColumnInfo column) => table.Name + "_" + column.Name;

        protected internal override void RenderSequenceValue(SqlSequenceValue node, SqlWriter w) =>
            w.Append(Sequence(node.Table, node.Column)).Append(".nextval");

        /// <summary>
        /// Oracle fills the autoincrement column from its sequence: a generated key the insert does not give is given
        /// as <c>sequence.nextval</c>, at its place among the values, or as the last column of the inserted query (a
        /// new statement that shares the original's parts; the caller's select is not changed).
        /// </summary>
        private static SqlStatement WithSequenceValue(SqlInsert insert)
        {
            TableDescriptor table = insert.Target.Table;
            TableDescriptor.ColumnInfo key = AutoIncrementColumn(table);
            if (key == null || insert.IdentityMode != SqlIdentityMode.Generated)
                return insert;
            var nextval = new SqlSequenceValue(table, key);
            var result = new SqlInsert(insert.Target) { IdentityMode = insert.IdentityMode, ReturnGeneratedKey = insert.ReturnGeneratedKey };
            if (insert.Source == null)
            {
                foreach (SqlAssignment assignment in insert.Values)
                    if (assignment.Column == key)
                        return insert;
                foreach (TableDescriptor.ColumnInfo column in table)
                {
                    if (column == key)
                        result.Values.Add(new SqlAssignment(key, nextval));
                    else
                    {
                        foreach (SqlAssignment assignment in insert.Values)
                            if (assignment.Column == column)
                                result.Values.Add(assignment);
                    }
                }
                return result;
            }
            if (insert.SourceColumns.Contains(key) || !(insert.Source is SqlSelect select))
                return insert;
            SqlSelect source = SqlRewrites.CopySelect(select);
            source.Columns.Add(new SqlResultColumn(nextval));
            result.Source = source;
            result.SourceColumns.AddRange(insert.SourceColumns);
            result.SourceColumns.Add(key);
            return result;
        }

        /// <summary>
        /// As the Oracle insert builders did: the key of an insert of values returned INTO an output parameter; an insert of
        /// a query in a block that reads the sequence's current value into it.
        /// </summary>
        protected override void RenderInsert(SqlInsert insert, SqlWriter w)
        {
            TableDescriptor table = insert.Target.Table;
            TableDescriptor.ColumnInfo key = insert.ReturnGeneratedKey ? AutoIncrementColumn(table) : null;
            if (key == null)
            {
                RenderInsertStatement(insert, w, null);
                return;
            }
            if (insert.Source == null)
            {
                RenderInsertStatement(insert, w, null);
                w.Append(" RETURNING ").Append(key.Name).Append(" INTO :").Append(key.Name);
                return;
            }
            w.Append("BEGIN \r\n");
            RenderInsertStatement(insert, w, null);
            w.Append(";\r\n").Append("SELECT ").Append(Sequence(table, key)).Append(".currval INTO :").Append(key.Name)
             .Append(" FROM dual;\r\n").Append("END; \r\n");
        }

        /// <summary>
        /// Paging as OFFSET / FETCH (Oracle 12c and later; PLAN.md, Phase 2, behaviour change, step 6), instead of the
        /// two selects over rownum the Oracle builder wrapped the query in.
        /// </summary>
        protected override void RenderPaging(SqlSelect select, SqlWriter w)
        {
            if (select.Skip > 0)
                w.Append(" OFFSET ").Append(select.Skip).Append(" ROWS");
            if (select.Limit > 0)
                w.Append(" FETCH NEXT ").Append(select.Limit).Append(" ROWS ONLY");
        }

        /// <summary>
        /// The level of the walk is the pseudo-column LEVEL, a reserved word a query around the walk cannot name: the walk
        /// names it "LEVEL", quoted, in upper case as Oracle names a column (and as the query reads a name), and a
        /// reference writes that name.
        /// </summary>
        protected override string HierarchyColumnName(SqlHierarchySource hierarchy, SqlResultColumn column)
            => ReferenceEquals(column, hierarchy.Level) ? "\"LEVEL\"" : base.HierarchyColumnName(hierarchy, column);

        /// <summary>The walk of a hierarchy as CONNECT BY, as the Oracle builder wrote it, with the level named.</summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string id = hierarchy.Table.PrimaryKey.Name;
            string parent = hierarchy.ParentColumn.Name;
            w.Append("SELECT ").Append(id).Append(" AS id");
            if (!hierarchy.IdOnly)
                w.Append(", ").Append(parent).Append(" AS parent, LEVEL AS ").Append(HierarchyColumnName(hierarchy, hierarchy.Level));
            w.Append(" FROM ").Append(hierarchy.Table.Name).Append(" START WITH ");
            if (hierarchy.Root == null)
                w.Append(parent).Append(" IS NULL");
            else
            {
                w.Append(id).Append(" = ");
                RenderOperand(hierarchy.Root, PrecedenceComparison, w);
            }
            w.Append(" CONNECT BY PRIOR ").Append(id).Append(" = ").Append(parent);
        }
    }
}
