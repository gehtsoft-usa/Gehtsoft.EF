using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// The Oracle generator of the query model (CLAUDE/QUERY_MODEL). The dialect's leaves (parameter prefix, alias
    /// keyword, functions) come from its language specifics; its rewrites and packaging move here during Phase 2.
    /// </summary>
    internal class OracleSqlGenerator : SqlGenerator
    {
        public OracleSqlGenerator(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        protected internal override bool ReturnsGeneratedKeys => true;

        protected internal override SqlStatement Rewrite(SqlStatement statement, SqlCompileOptions options)
        {
            statement = base.Rewrite(statement, options);
            return statement is SqlInsert insert ? WithSequenceValue(insert) : statement;
        }

        // The sequence that feeds the autoincrement column, as the Oracle DDL creates it.
        private static string Sequence(TableDescriptor table, TableDescriptor.ColumnInfo column) => table.Name + "_" + column.Name;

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
            // TRANSITIONAL: the sequence value is dialect text; a node of its own when the transitional node goes (Phase 9)
            var nextval = new SqlTransitionalText(Sequence(table, key) + ".nextval", System.Data.DbType.Int32, false, false, true);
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

        /// <summary>Paging as the Oracle builder wrote it: the query wrapped in two selects over rownum.</summary>
        protected override void RenderSelect(SqlSelect select, SqlWriter w)
        {
            if (select.Limit == 0 && select.Skip == 0)
            {
                base.RenderSelect(select, w);
                return;
            }
            SqlSelect inner = SqlRewrites.CopySelect(select);
            inner.Limit = 0;
            inner.Skip = 0;
            string rows = w.InternalName("entity");
            string page = w.InternalName("entity");
            long last = (long)select.Skip + (select.Limit == 0 ? int.MaxValue / 2 : select.Limit);
            w.Append("SELECT * FROM (SELECT ").Append(rows).Append(".*, rownum rnum FROM (");
            base.RenderSelect(inner, w);
            w.Append(") ").Append(rows).Append(" WHERE rownum <= ").Append(last.ToString(System.Globalization.CultureInfo.InvariantCulture))
             .Append(") ").Append(page).Append(" WHERE rnum > ").Append(select.Skip);
        }

        /// <summary>The walk of a hierarchy as CONNECT BY, as the Oracle builder wrote it.</summary>
        protected override void RenderHierarchy(SqlHierarchySource hierarchy, SqlWriter w)
        {
            string id = hierarchy.Table.PrimaryKey.Name;
            string parent = hierarchy.ParentColumn.Name;
            w.Append("SELECT ").Append(id).Append(" AS id");
            if (!hierarchy.IdOnly)
                w.Append(", ").Append(parent).Append(" AS parent, LEVEL");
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
