using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.OracleDb
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class OracleSqlGenerator
    {
        internal override string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            return function switch
            {
                SqlFunctionId.ToString => $"CAST({args[0]} AS VARCHAR2(1024))",
                SqlFunctionId.ToInteger => $"CAST({args[0]} AS NUMBER)",
                SqlFunctionId.ToDouble => $"CAST({args[0]} AS BINARY_DOUBLE)",
                SqlFunctionId.ToDate => $"CAST({args[0]} AS DATE)",
                SqlFunctionId.ToTimestamp => $"CAST({args[0]} AS TIMESTAMP)",
                SqlFunctionId.Year => $"EXTRACT(YEAR FROM {args[0]})",
                SqlFunctionId.Month => $"EXTRACT(MONTH FROM {args[0]})",
                SqlFunctionId.Day => $"EXTRACT(DAY FROM {args[0]})",
                SqlFunctionId.Hour => $"EXTRACT(HOUR FROM {args[0]})",
                SqlFunctionId.Minute => $"EXTRACT(MINUTE FROM {args[0]})",
                SqlFunctionId.Second => $"EXTRACT(SECOND FROM {args[0]})",
                SqlFunctionId.Left => $"SUBSTR({args[0]}, 1, {args[1]})",
                SqlFunctionId.Now => "SYS_EXTRACT_UTC(SYSTIMESTAMP)",
                SqlFunctionId.LinuxSeconds => "ROUND((CAST(SYS_EXTRACT_UTC(SYSTIMESTAMP) AS DATE) - DATE '1970-01-01') * 86400)",
                _ => base.GetSqlFunction(function, args),
            };
        }

        /// <summary>
        /// Renders an Oracle JSON extraction using `JSON_VALUE(col, '$.path' RETURNING &lt;type&gt;)`.
        /// An index DDL wrapped in an `EXECUTE IMMEDIATE '...'` block doubles the quotes when it is packaged.
        /// </summary>
        internal override string JsonExtract(string column, string path, DbType type)
            => $"JSON_VALUE({column}, '{path}' RETURNING {OracleJsonReturning(type)})";

        /// <summary>Renders an Oracle (Locator) geometry value/scalar operation using the <c>SDO_*</c> packages.</summary>
        internal override string GeometryFunction(in GeoFunctionRequest request)
        {
            switch (request.Op)
            {
                // The SDO_UTIL WKB converters are Java stored procedures that NPE on a NULL argument
                // (ORA-29532), so guard both directions - a NULL geometry must round-trip as NULL, not throw.
                case SqlGeoFunctionId.FromWkb: return $"CASE WHEN {request.Parameter} IS NULL THEN NULL ELSE SDO_UTIL.FROM_WKBGEOMETRY({request.Parameter}) END";
                case SqlGeoFunctionId.AsBinary: return $"CASE WHEN {request.A} IS NULL THEN NULL ELSE SDO_UTIL.TO_WKBGEOMETRY({request.A}) END";
                case SqlGeoFunctionId.Distance: return $"SDO_GEOM.SDO_DISTANCE({request.A}, {request.B}, {OracleTolerance(request.Tolerance)})";
                case SqlGeoFunctionId.Area: return $"SDO_GEOM.SDO_AREA({request.A}, {OracleTolerance(request.Tolerance)})";
                case SqlGeoFunctionId.Length: return $"SDO_GEOM.SDO_LENGTH({request.A}, {OracleTolerance(request.Tolerance)})";
                case SqlGeoFunctionId.Srid: return $"{request.A}.SDO_SRID";
                case SqlGeoFunctionId.GeometryType: return $"{request.A}.GET_GTYPE()";
                case SqlGeoFunctionId.X: return $"{request.A}.SDO_POINT.X";
                case SqlGeoFunctionId.Y: return $"{request.A}.SDO_POINT.Y";
                case SqlGeoFunctionId.Envelope: return $"SDO_GEOM.SDO_MBR({request.A})";
                // Oracle Locator has no direct IsEmpty test (an empty geometry is not NULL); unsupported.
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>Renders an Oracle geometry predicate via <c>SDO_GEOM.RELATE</c> masks. <c>Crosses</c> is unsupported on Locator.</summary>
        internal override string GeometryPredicate(in GeoPredicateRequest request)
        {
            string tol = OracleTolerance(request.Tolerance);
            switch (request.Op)
            {
                case SqlGeoPredicateId.Intersects: return $"(SDO_GEOM.RELATE({request.A}, 'ANYINTERACT', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.Disjoint: return $"(SDO_GEOM.RELATE({request.A}, 'ANYINTERACT', {request.B}, {tol}) = 'FALSE')";
                case SqlGeoPredicateId.Equals: return $"(SDO_GEOM.RELATE({request.A}, 'EQUAL', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.Touches: return $"(SDO_GEOM.RELATE({request.A}, 'TOUCH', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.Within: return $"(SDO_GEOM.RELATE({request.A}, 'INSIDE+COVEREDBY', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.Contains: return $"(SDO_GEOM.RELATE({request.A}, 'CONTAINS+COVERS', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.Overlaps: return $"(SDO_GEOM.RELATE({request.A}, 'OVERLAPBDYINTERSECT', {request.B}, {tol}) <> 'FALSE')";
                case SqlGeoPredicateId.DWithin: return $"(SDO_GEOM.SDO_DISTANCE({request.A}, {request.B}, {tol}) <= {GeometryDdlHelper.Number(request.Distance)})";
                case SqlGeoPredicateId.Crosses: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>
        /// Renders an Oracle geometry column: <c>SDO_GEOMETRY</c> (SRID and dimensionality live in the
        /// value / <c>USER_SDO_GEOM_METADATA</c>, not the column type).
        /// </summary>
        internal override string GeometryColumnDDL(TableDescriptor.ColumnInfo column)
            => column.Nullable ? "SDO_GEOMETRY" : "SDO_GEOMETRY NOT NULL";

        internal override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is string s)
            {
                if (s.Contains("\r") || s.Contains("\n") || s.Contains("'"))
                    throw new ArgumentException("Illegal string content", nameof(value));
                return $"''{s}''";
            }
            if (value is DateTime dt)
                return $"DATE '{dt.Year:0000}-{dt.Month:00}-{dt.Day:00}'";
            return base.FormatValue(value);
        }

        internal override string PreBlock => "BEGIN \r\n";

        internal override string PostBlock => "END; \r\n";

        internal override string PreQueryInBlock => "EXECUTE IMMEDIATE '";

        internal override string PostQueryInBlock => "';\r\n";

        internal override bool TerminateWithSemicolon => false;

        internal override string ParameterInQueryPrefix => ":";

        internal override string TableAliasInSelect => "";

        internal override bool SelectRequiresLimitWhenOffsetIsSet => true;

        // Oracle Locator SDO_GEOM measurement/relate functions all take a tolerance argument (no OGC
        // analog); use the caller's value, or this default when none was supplied.
        private const double DefaultTolerance = 0.005;

        private static string OracleTolerance(double tolerance)
            => GeometryDdlHelper.Number(tolerance > 0 ? tolerance : DefaultTolerance);

        private static string OracleJsonReturning(DbType type)
        {
            switch (type)
            {
                case DbType.Int16:
                case DbType.Int32:
                case DbType.Int64:
                case DbType.Decimal:
                case DbType.Currency:
                case DbType.Double:
                case DbType.Single:
                    return "NUMBER";      // JSON_VALUE RETURNING does not accept BINARY_DOUBLE/FLOAT
                case DbType.Boolean:
                    return "VARCHAR2(5)";      // 'true' / 'false'
                case DbType.DateTime:
                case DbType.DateTime2:
                case DbType.Date:
                    return "VARCHAR2(64)";     // ISO-8601 text
                default:
                    return "VARCHAR2(4000)";   // string / other
            }
        }
    }
}
