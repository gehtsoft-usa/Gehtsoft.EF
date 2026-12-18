using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The query builder for `INSERT ... VALUES` command.
    ///
    /// Use <see cref="SqlDbConnection.GetInsertQueryBuilder(TableDescriptor, bool)"/> to create an instance of this object.
    ///
    /// You can also use <see cref="UpdateQueryToTypeBinder"/> to bind entity properties to the parameters of the query.
    /// </summary>
    public class InsertQueryBuilder : AQueryBuilder
    {
        protected TableDescriptor mTable;
        protected bool mIgnoreAutoIncrement;

        [DocgenIgnore]
        protected internal InsertQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table, bool ignoreAutoIncrement = false) : base(specifics)
        {
            mTable = table;
            mIgnoreAutoIncrement = ignoreAutoIncrement;
        }

        protected HashSet<string> mInclude;
        protected Dictionary<string, string> mParameterNames;

        /// <summary>
        /// Whether the statement reads the generated autoincrement value back (default `true` - the
        /// historical behavior). Set to `false` to insert into an autoincrement table *without* the
        /// read-back: the database still generates the id, but the statement omits the driver's
        /// read-back tail (e.g. `; SELECT LAST_INSERT_ID();`, `RETURNING id INTO :id`). Used when the
        /// generated id is not needed and the read-back would break a combined multi-statement command.
        /// </summary>
        public bool ReturnAutoincrement
        {
            get => mReturnAutoincrement;
            set
            {
                BeforeChange();
                mReturnAutoincrement = value;
            }
        }

        private bool mReturnAutoincrement = true;

        /// <summary>
        /// Sets the columns to be inserted by the statement.
        ///
        /// If this method isn't called, all columns will be added.
        /// </summary>
        /// <param name="columns"></param>
        public void IncludeOnly(params string[] columns)
        {
            BeforeChange();
            if (mInclude == null)
                mInclude = new HashSet<string>();
            foreach (string s in columns)
                if (!mInclude.Contains(s))
                    mInclude.Add(s);
        }

        /// <summary>
        /// Overrides the parameter name used for specific columns.
        ///
        /// By default a column's parameter has the same name as the column. Pass
        /// `(column, parameter)` pairs to use a different parameter name for those columns - e.g.
        /// to combine several inserts in one command with unique (or intentionally shared)
        /// parameter names. Columns not listed keep the default (column-name) parameter.
        /// </summary>
        /// <param name="names">The `(column, parameter)` name pairs.</param>
        public void SetParameterNames(params (string Column, string Parameter)[] names)
        {
            BeforeChange();
            if (names == null || names.Length == 0)
                return;
            if (mParameterNames == null)
                mParameterNames = new Dictionary<string, string>();
            foreach ((string column, string parameter) in names)
                mParameterNames[column] = parameter;
        }

        protected string ParameterNameFor(string column)
            => mParameterNames != null && mParameterNames.TryGetValue(column, out string parameter) ? parameter : column;

        protected Dictionary<string, string> mColumnValueExpressions;

        /// <summary>
        /// The token replaced with a column's resolved parameter reference (prefix + name) inside a
        /// value expression set through <see cref="SetColumnValueExpressions"/>.
        /// </summary>
        public const string ParameterToken = "{param}";

        /// <summary>
        /// Overrides the value expression emitted for specific columns instead of the plain bound
        /// parameter. Each expression is emitted verbatim on the VALUES side, with the
        /// <see cref="ParameterToken"/> token replaced by the column's resolved parameter reference. This
        /// is how a value is wrapped in a SQL constructor function - for example a geometry column whose
        /// WKB parameter must be wrapped as <c>ST_GeomFromWKB({param}, 4326)</c>. The parameter itself is
        /// still bound by the caller under the column's parameter name.
        /// </summary>
        /// <param name="expressions">The `(column, expression)` pairs.</param>
        public void SetColumnValueExpressions(params (string Column, string Expression)[] expressions)
        {
            BeforeChange();
            if (expressions == null || expressions.Length == 0)
                return;
            if (mColumnValueExpressions == null)
                mColumnValueExpressions = new Dictionary<string, string>();
            foreach ((string column, string expression) in expressions)
                mColumnValueExpressions[column] = expression;
        }

        private Dictionary<string, SqlExpr> mColumnValues;

        /// <summary>
        /// Sets the value inserted into a column to an expression instead of the bound parameter of the column.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink];
        /// to use the parameter of the column in it, take SqlExpressions.Parameter with the name of the column.
        /// </summary>
        /// <param name="column">The name of the column; a name that is not a column of the table is rejected.</param>
        /// <param name="expression">The value.</param>
        public void SetColumnValue(string column, SqlExpr expression)
        {
            BeforeChange();
            if (column == null)
                throw new System.ArgumentNullException(nameof(column));
            bool found = false;
            foreach (TableDescriptor.ColumnInfo info in mTable)
                found |= string.Equals(info.Name, column, System.StringComparison.OrdinalIgnoreCase);
            if (!found)
                throw new System.ArgumentException($"The table has no column {column}", nameof(column));
            if (mColumnValues == null)
                mColumnValues = new Dictionary<string, SqlExpr>(System.StringComparer.OrdinalIgnoreCase);
            mColumnValues[column] = expression ?? throw new System.ArgumentNullException(nameof(expression));
        }

        /// <summary>
        /// Builds the INSERT of the model and compiles it (Phase 2, step 5). The autoincrement column is left to the
        /// dialect (a sequence on Oracle) or to the database, unless the keys are given explicitly; how the generated
        /// key comes back is the dialect's.
        /// </summary>
        [DocgenIgnore]
        public override void PrepareQuery()
        {
            SqlGenerator generator = mSpecifics.Generator;
            var insert = new SqlInsert(new SqlTableSource(mTable));
            TableDescriptor.ColumnInfo autoIncrement = null;
            foreach (TableDescriptor.ColumnInfo info in mTable)
            {
                if (info.Autoincrement && !mIgnoreAutoIncrement)
                {
                    autoIncrement = info;
                    continue;
                }
                if (mInclude != null && !mInclude.Contains(info.Name))
                    continue;
                insert.Values.Add(new SqlAssignment(info, ValueOf(info)));
            }
            insert.ReturnGeneratedKey = autoIncrement != null && ReturnAutoincrement && generator.ReturnsGeneratedKeys;
            insert.IdentityMode = mIgnoreAutoIncrement && HasAutoIncrementKey(mTable) ? SqlIdentityMode.Explicit : SqlIdentityMode.Generated;
            Compiled = generator.Compile(insert, CompileOptions);
            mQuery = Compiled.Text;
        }

        // The value of a column: its expression with the parameter put in, the WKB parameter wrapped for a geometry column,
        // or the parameter. The parameter is named with the prefix always added, as before.
        private SqlExpr ValueOf(TableDescriptor.ColumnInfo info)
        {
            if (mColumnValues != null && mColumnValues.TryGetValue(info.Name, out SqlExpr value))
                return value;
            string parameterReference = mSpecifics.ParameterInQueryPrefix + ParameterNameFor(info.Name);
            if (mColumnValueExpressions != null && mColumnValueExpressions.TryGetValue(info.Name, out string valueExpression))
                return ConditionBuilder.Text(valueExpression.Replace(ParameterToken, parameterReference));
            if (info.Geometry != null)
            {
                // A geometry column stores WKB but the engine's column type is the native spatial type, so the bound WKB
                // parameter is wrapped in the dialect's constructor (asked first, so that a dialect without geometry
                // throws here, as before). An explicit SetColumnValueExpressions entry still overrides it.
                mSpecifics.GeometryFunction(new GeoFunctionRequest(SqlGeoFunctionId.FromWkb, parameter: parameterReference, srid: info.Geometry.Srid));
                return new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: new SqlParam(parameterReference), srid: info.Geometry.Srid);
            }
            return new SqlParam(parameterReference);
        }

        internal static bool HasAutoIncrementKey(TableDescriptor table)
        {
            foreach (TableDescriptor.ColumnInfo column in table)
                if (column.Autoincrement && column.PrimaryKey)
                    return true;
            return false;
        }

        [DocgenIgnore]
        protected string mQuery;

        [DocgenIgnore]
        public override string Query => mQuery;
    }
}

