using System;
using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The builder for `UPDATE` query.
    ///
    /// Use <see cref="SqlDbConnection.GetUpdateQueryBuilder(TableDescriptor)"/> to get an instance of the builder.
    ///
    /// You can also use <see cref="UpdateQueryToTypeBinder"/> to bind entity properties to the parameters of the query.
    /// </summary>
    public class UpdateQueryBuilder : SingleTableQueryWithWhereBuilder
    {
        // The assignments of the statement (Phase 2, step 3); text the caller writes is transitional text.
        private readonly List<SqlAssignment> mFieldSet = new List<SqlAssignment>();

        protected internal UpdateQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table) : base(specifics, table)
        {
        }

        /// <summary>
        /// Returns the flag indicating that there is not fields defined yet.
        /// </summary>
        public bool IsFieldsetEmpty => mFieldSet.Count == 0;

        // a change of a frozen builder throws (Phase 4, step 8)
        private void AddAssignment(SqlAssignment assignment)
        {
            BeforeChange();
            mFieldSet.Add(assignment);
        }

        /// <summary>
        /// Adds a column to be updated by the query. The value is set via parameter.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="parameterName">The parameter name. If the value is not set, the parameter name will be the same as the name of the column</param>
        public void AddUpdateColumn(TableDescriptor.ColumnInfo column, string parameterName = null)
        {
            if (parameterName != null)
                if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                    if (parameterName.ContainsScalar())
                        throw new ArgumentException("The query must not contain string scalars", nameof(parameterName));
            // the prefix is always added, as before (a parameter node drops one prefix when it is rendered)
            var parameter = new SqlParam(mSpecifics.ParameterInQueryPrefix + (parameterName ?? column.Name));
            if (column.Geometry != null)
            {
                // A geometry column stores WKB but the engine's column type is the native spatial type, so
                // the bound WKB parameter is wrapped in the dialect's constructor - the SET-side twin of the
                // INSERT auto-wrap. A caller wanting a different expression uses AddUpdateColumnExpression.
                // The dialect is asked first, so that one without geometry throws here, as before.
                mSpecifics.GeometryFunction(new GeoFunctionRequest(
                    SqlGeoFunctionId.FromWkb, parameter: mSpecifics.ParameterInQueryPrefix + (parameterName ?? column.Name), srid: column.Geometry.Srid));
                AddAssignment(new SqlAssignment(column, new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: parameter, srid: column.Geometry.Srid)));
            }
            else
                AddAssignment(new SqlAssignment(column, parameter));
        }

        /// <summary>
        /// Adds a column to be updated by the query to the value of an expression.
        ///
        /// Build the expression with [clink=Gehtsoft.EF.Db.SqlDb.QueryModel.SqlExpressions]SqlExpressions[/clink].
        /// </summary>
        /// <param name="column">The column.</param>
        /// <param name="expression">The new value.</param>
        public void AddUpdateColumn(TableDescriptor.ColumnInfo column, SqlExpr expression)
        {
            if (column == null)
                throw new ArgumentNullException(nameof(column));
            AddAssignment(new SqlAssignment(column, expression ?? throw new ArgumentNullException(nameof(expression))));
        }

        /// <summary>
        /// Adds a column to be updated by the query. The value is set via raw SQL expression.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="rawExpression"></param>
        /// <param name="parameterDelimiter"></param>
        public void AddUpdateColumnExpression(TableDescriptor.ColumnInfo column, string rawExpression, string parameterDelimiter = "@")
        {
            if (!SuppressScalarProtection && SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries)
                if (rawExpression.ContainsScalar())
                    throw new ArgumentException("The query must not contain string scalars", nameof(rawExpression));
            if (parameterDelimiter != null && parameterDelimiter != mSpecifics.ParameterInQueryPrefix)
                rawExpression = rawExpression.Replace(parameterDelimiter, mSpecifics.ParameterInQueryPrefix);
            AddAssignment(new SqlAssignment(column, ConditionBuilder.Text(rawExpression)));
        }

        /// <summary>
        /// Adds a column to be updated by the query. The value is set via SQL `SELECT`.
        /// </summary>
        /// <param name="column"></param>
        /// <param name="builder"></param>
        public void AddUpdateColumnSubquery(TableDescriptor.ColumnInfo column, AQueryBuilder builder)
        {
            SqlQueryStatement statement = builder.StatementToEmbed();
            if (statement != null)
            {
                builder.PrepareEmbedded(statement, true);
                AddAssignment(new SqlAssignment(column, new SqlSubquery(statement)));
            }
            else
            {
                builder.PrepareQuery();
                // a builder that produces text only is embedded as its text (Phase 2 plan, rule 4)
                AddAssignment(new SqlAssignment(column, ConditionBuilder.Text("(" + mSpecifics.Generator.TransitionalSetSubquery(mDescriptor, builder.Query) + ")")));
            }
        }


        /// <summary>
        /// Adds all columns of the entity to be updated.
        ///
        /// All columns except the primary key will be added to be updated using parameter values.
        /// The parameter names will be equal to the name of corresponding columns.
        /// </summary>
        public void AddUpdateAllColumns()
        {
            foreach (TableDescriptor.ColumnInfo column in mDescriptor)
            {
                if (!column.PrimaryKey)
                    AddUpdateColumn(column);
            }
        }

        /// <summary>
        /// Sets the condition of the query to update the value by ID.
        ///
        /// The parameter name to set the ID will be the same as the primary key column name.
        /// </summary>
        public void UpdateById()
        {
            Where.Property(mDescriptor.PrimaryKey).Is(CmpOp.Eq).Parameter(mDescriptor.PrimaryKey.Name);
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            var update = new SqlUpdate(mEntities[0].TableSource) { Where = Where.Expression, NeedsLowering = NeedsLowering, NormalizesBooleans = NormalizesBooleans };
            update.Set.AddRange(mFieldSet);
            Compiled = mSpecifics.Generator.Compile(update, CompileOptions);
            mQuery = Compiled.Text;
        }
    }
}