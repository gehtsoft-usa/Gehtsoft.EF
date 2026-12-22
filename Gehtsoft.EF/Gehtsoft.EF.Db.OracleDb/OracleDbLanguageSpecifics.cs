using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb;
using Oracle.ManagedDataAccess.Types;

namespace Gehtsoft.EF.Db.OracleDb
{
    public class OracleDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        // The query-model generator of this dialect (CLAUDE/QUERY_MODEL).
        internal override SqlDb.QueryModel.SqlGenerator CreateGenerator() => new OracleSqlGenerator(this);

        /// <summary>
        /// The driver identifier of this dialect.
        /// </summary>
        public override string DbName => UniversalSqlDbFactory.ORACLE;

        /// <summary>
        /// Oracle (12.2+) supports JSON columns.
        /// </summary>
        public override bool SupportsJson => true;

        /// <summary>Oracle (Locator) provides the built-in <c>SDO_GEOMETRY</c> type.</summary>
        public override bool SupportsGeometry => true;

        /// <summary>
        /// Oracle (Locator) supports all geometry predicates except Crosses.
        /// </summary>
        /// <param name="predicate">The geometry predicate.</param>
        public override bool SupportsGeometryPredicate(SqlGeoPredicateId predicate)
            => base.SupportsGeometryPredicate(predicate) && predicate != SqlGeoPredicateId.Crosses;

        /// <summary>
        /// Oracle (Locator) supports all geometry functions except IsEmpty.
        /// </summary>
        /// <param name="function">The geometry function.</param>
        public override bool SupportsGeometryFunction(SqlGeoFunctionId function)
            => base.SupportsGeometryFunction(function) && function != SqlGeoFunctionId.IsEmpty;

        // Oracle JSON_VALUE returns a JSON boolean as the text 'true'/'false' (RETURNING VARCHAR2).
        public override object JsonEncodeValue(DbType type, object value)
        {
            if (value != null && type == DbType.Boolean && value is bool b)
                return b ? "true" : "false";
            return base.JsonEncodeValue(type, value);
        }

        public override object JsonDecodeValue(DbType type, object value)
        {
            if (value != null && !(value is DBNull) && type == DbType.Boolean)
                return string.Equals(value.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            return base.JsonDecodeValue(type, value);
        }

        public override string TypeName(DbType type, int size, int precision, bool autoincrement)
        {
            string typeName;
            switch (type)
            {
                case DbType.String:
                    if (size == 0)
                        typeName = "clob";
                    else
                        typeName = $"nvarchar2({size})";
                    break;
                case DbType.Int16:
                    typeName = "number(8)";
                    break;
                case DbType.Int32:
                    typeName = "number(11)";
                    break;
                case DbType.Int64:
                    typeName = "number(38)";
                    break;
                case DbType.Date:
                    typeName = "date";
                    break;
                case DbType.DateTime:
                    typeName = "timestamp(3)";
                    break;
                case DbType.Single:
                case DbType.Double:
                    if (size == 0 && precision == 0)
                        typeName = "number";
                    else if (size == 0 && precision != 0)
                        typeName = $"number(38, {precision})";
                    else
                        typeName = $"number({size}, {precision})";
                    break;
                case DbType.Binary:
                    typeName = "blob";
                    break;
                case DbType.Boolean:
                    typeName = "number(1)";
                    break;
                case DbType.Guid:
                    typeName = "nvarchar2(40)";
                    break;
                case DbType.Decimal:
                    if (size == 0 && precision == 0)
                        typeName = "number(38, 8)";
                    else if (size == 0 && precision != 0)
                        typeName = $"number(38, {precision})";
                    else
                        typeName = $"number({size}, {precision})";
                    break;
                default:
                    throw new InvalidOperationException("The type is not supported");
            }

            return typeName;
        }

        protected override bool MapType(Type type, out DbType dbtype, out Func<object, object> converter)
        {
            if (type == typeof(bool))
            {
                dbtype = DbType.Int32;
                converter = BoolAsInt;
                return true;
            }
            if (type == typeof(Guid))
            {
                dbtype = DbType.String;
                converter = GuidAsString;
                return true;
            }
            return base.MapType(type, out dbtype, out converter);
        }

        public override object TranslateValue(object value, Type type)
        {
            if (value is OracleDecimal odecimal)
            {
                if (type == typeof(int))
                    value = (int)odecimal.Value;
                else
                    value = odecimal.Value;
            }

            if (type == typeof(bool))
            {
                if (value == null)
                    return default(bool);
                int t = (int)TranslateValue(value, typeof(int));
                return t != 0;
            }
            else if (type == typeof(bool?))
            {
                if (value == null)
                    return (bool?)null;
                int t = (int)TranslateValue(value, typeof(int));
                return (bool?)(t != 0);
            }
            else if (type == typeof(Guid))
            {
                string s = (string)TranslateValue(value, typeof(string));
                if (s == null)
                    return Guid.Empty;
                if (!Guid.TryParse(s, out Guid guid))
                    return Guid.Empty;
                else
                    return guid;
            }
            else if (type == typeof(Guid?))
            {
                string s = (string)TranslateValue(value, typeof(string));
                if (s == null)
                    return (Guid?)null;
                if (!Guid.TryParse(s, out Guid guid))
                    return (Guid?)Guid.Empty;
                else
                    return (Guid?)guid;
            }
            else
                return base.TranslateValue(value, type);
        }

        public override TransactionSupport SupportsTransactions => TransactionSupport.Nested;

        public override string ParameterPrefix => "";

        public override AutoincrementReturnStyle AutoincrementReturnedAs => AutoincrementReturnStyle.Parameter;

        public override bool AllNonAggregatesInGroupBy => true;

        public override DateTime? MinDate => new DateTime(-4712, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxDate => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MinTimestamp => new DateTime(-4712, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxTimestamp => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override double MaxNumericValue => 1e126;
        public override PagingSupport SupportsPaging => PagingSupport.Emulated;
        public override bool SupportFunctionsInIndexes => true;
    }
}
