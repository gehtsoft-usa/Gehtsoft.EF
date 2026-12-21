using System;
using System.Data;
using System.Text;
using System.Globalization;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class SqlGenerator
    {
        /// <summary>
        /// Converts the logical operation to SQL code.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        internal virtual string GetLogOp(LogOp op)
        {
            if (op == LogOp.And)
                return " AND ";
            if (op == LogOp.Or)
                return " OR ";
            if (op == LogOp.Not)
                return " NOT (";
            if (op == (LogOp.Not | LogOp.Or))
                return " OR NOT (";
            if (op == (LogOp.Not | LogOp.And))
                return " AND NOT (";
            throw new EfSqlException(EfExceptionCode.UnknownOperator);
        }

        /// <summary>
        /// Gets SQL function in SQL code.
        /// </summary>
        /// <param name="function"></param>
        /// <param name="args"></param>
        /// <returns></returns>
        internal virtual string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            switch (function)
            {
                case SqlFunctionId.Avg:
                    return $"AVG({args[0]})";

                case SqlFunctionId.Sum:
                    return $"SUM({args[0]})";

                case SqlFunctionId.Min:
                    return $"MIN({args[0]})";

                case SqlFunctionId.Max:
                    return $"MAX({args[0]})";

                case SqlFunctionId.Count:
                    if (args == null || args.Length < 1 || args[0] == null)
                        return "COUNT(*)";
                    else
                        return $"COUNT({args[0]})";

                case SqlFunctionId.Like:
                    return $"{args[0]} LIKE {args[1]}";

                case SqlFunctionId.ToString:
                    return $"TOSTRING({args[0]})";

                case SqlFunctionId.ToInteger:
                    return $"TOINT({args[0]})";

                case SqlFunctionId.ToDouble:
                    return $"TOREAL({args[0]})";

                case SqlFunctionId.ToDate:
                    return $"TODATE({args[0]})";

                case SqlFunctionId.ToTimestamp:
                    return $"TODATETIME({args[0]})";

                case SqlFunctionId.Abs:
                    return $"ABS({args[0]})";

                case SqlFunctionId.Round:
                    if (args.Length == 1)
                        return $"ROUND({args[0]}, 0)";
                    else
                        return $"ROUND({args[0]}, {args[1]})";

                case SqlFunctionId.Year:
                    return $"YEAR({args[0]})";

                case SqlFunctionId.Month:
                    return $"MONTH({args[0]})";

                case SqlFunctionId.Day:
                    return $"DAY({args[0]})";

                case SqlFunctionId.Hour:
                    return $"HOUR({args[0]})";

                case SqlFunctionId.Minute:
                    return $"MINUTE({args[0]})";

                case SqlFunctionId.Second:
                    return $"SECOND({args[0]})";

                case SqlFunctionId.Trim:
                    return $"TRIM({args[0]})";

                case SqlFunctionId.TrimLeft:
                    return $"LTRIM({args[0]})";

                case SqlFunctionId.TrimRight:
                    return $"RTRIM({args[0]})";

                case SqlFunctionId.Upper:
                    return $"UPPER({args[0]})";

                case SqlFunctionId.Lower:
                    return $"LOWER({args[0]})";

                case SqlFunctionId.Length:
                    return $"LENGTH({args[0]})";

                case SqlFunctionId.Left:
                    return $"LEFT({args[0]}, {args[1]})";

                case SqlFunctionId.Concat:
                    {
                        StringBuilder builder = new StringBuilder();
                        foreach (string arg in args)
                        {
                            if (builder.Length > 0)
                                builder.Append(" || ");
                            builder.Append(arg);
                        }

                        return builder.ToString();
                    }
            }
            return null;
        }

        /// <summary>
        /// Renders an expression that extracts a single primitive value at the given JSON path from
        /// a JSON column, cast to the specified type. Used both to build a JSON value index and to
        /// query a JSON value, so the two always agree. A DDL that the dialect wraps in a quoted block
        /// (Oracle `EXECUTE IMMEDIATE '...'`) quotes the whole statement when it is packaged.
        ///
        /// The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; only the dialects
        /// with <see cref="SqlDbLanguageSpecifics.SupportsJson"/> override it.
        /// </summary>
        /// <param name="column">The JSON column reference (already qualified/aliased as needed).</param>
        /// <param name="path">The JSON path, for example <c>"$.age"</c>.</param>
        /// <param name="type">The primitive type of the value at the path.</param>
        internal virtual string JsonExtract(string column, string path, DbType type)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Renders the complete SQL fragment for a geometry value or scalar operation (WKB construction
        /// and output, measurement, accessors) in the dialect's own grammar. The default throws
        /// <see cref="EfExceptionCode.FeatureNotSupported"/>; only the spatial-capable dialects override it.
        /// </summary>
        /// <param name="request">The operation together with its operand expressions, SRID and tolerance.</param>
        internal virtual string GeometryFunction(in GeoFunctionRequest request)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Renders the complete boolean SQL fragment for a geometry predicate (a DE-9IM topological
        /// relationship or a within-distance test), already normalized to a boolean in the dialect's
        /// grammar (SQL Server compares the resulting bit to 1; Oracle compares the RELATE mask against
        /// the string FALSE). The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; a
        /// dialect that cannot express a particular predicate (Oracle <c>Crosses</c>) throws the same
        /// code for that operation.
        /// </summary>
        /// <param name="request">The predicate together with its two operand expressions, distance and tolerance.</param>
        internal virtual string GeometryPredicate(in GeoPredicateRequest request)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Renders the inline column-declaration tail (everything after the column name) for a geometry
        /// column: the native spatial type plus any SRID / NOT NULL the dialect folds into the column.
        /// The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; only the spatial-capable
        /// dialects override it. (SpatiaLite adds its geometry column after CREATE TABLE and does not use
        /// this.)
        /// </summary>
        /// <param name="column">The geometry column; its geometry metadata carries subtype/SRID/dimensionality.</param>
        internal virtual string GeometryColumnDDL(QueryBuilder.TableDescriptor.ColumnInfo column)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Formats constant in SQL
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        internal virtual string FormatValue(object value)
        {
            if (value is null)
                return "NULL";
            if (value is short sw)
                return (sw).ToString(CultureInfo.InvariantCulture);
            if (value is int iv)
                return (iv).ToString(CultureInfo.InvariantCulture);
            if (value is long lv)
                return (lv).ToString(CultureInfo.InvariantCulture);
            if (value is float flt)
                return (flt).ToString(CultureInfo.InvariantCulture);
            if (value is double dblV)
                return (dblV).ToString(CultureInfo.InvariantCulture);
            if (value is decimal dcV)
                return (dcV).ToString(CultureInfo.InvariantCulture);
            if (value is string s)
            {
                if (s.Contains("\r") || s.Contains("\n") || s.Contains("'"))
                    throw new ArgumentException("Illegal string content", nameof(value));
                return $"'{s}'";
            }
            throw new ArgumentException("Unsupported type", nameof(value));
        }

        /// <summary>
        /// The block of the code to use before the block of the SQL statements.
        /// </summary>
        internal virtual string PreBlock => "";

        /// <summary>
        /// The block of the code to use after the block of the SQL statements.
        /// </summary>
        internal virtual string PostBlock => "";

        /// <summary>
        /// The block of code to use before each SQL statement.
        /// </summary>
        internal virtual string PreQueryInBlock => "";

        /// <summary>
        /// The block of code to use after each SQL statement.
        /// </summary>
        internal virtual string PostQueryInBlock => "";

        /// <summary>
        /// The terminator that separates SQL statements combined into a single command
        /// (see <see cref="QueryBuilder.MultiSqlQueryBuilder"/>).
        /// </summary>
        internal virtual string StatementTerminator => ";";

        /// <summary>
        /// Flag indicating whether the queries must be terminated with semicolon.
        /// </summary>
        internal virtual bool TerminateWithSemicolon
        {
            get { return true; }
        }

        /// <summary>
        /// The prefix of the parameter name inside the query.
        /// </summary>
        internal virtual string ParameterInQueryPrefix => "@";

        /// <summary>
        /// The keyword used to set table alias in `SELECT` queries.
        /// </summary>
        internal virtual string TableAliasInSelect => "AS";

        [DocgenIgnore]
        internal virtual bool SelectRequiresLimitWhenOffsetIsSet => false;

        /// <summary>
        /// Shared renderer for the OGC <c>ST_*</c> free-function grammar used by PostGIS, MySQL and
        /// SpatiaLite. The spatial-capable OGC dialects delegate <see cref="GeometryFunction"/> here.
        /// </summary>
        /// <param name="request">The operation and its operands.</param>
        internal static string RenderOgcGeometryFunction(in GeoFunctionRequest request)
        {
            switch (request.Op)
            {
                case SqlGeoFunctionId.FromWkb: return $"ST_GeomFromWKB({request.Parameter}, {request.Srid})";
                case SqlGeoFunctionId.AsBinary: return $"ST_AsBinary({request.A})";
                case SqlGeoFunctionId.Distance: return $"ST_Distance({request.A}, {request.B})";
                case SqlGeoFunctionId.Area: return $"ST_Area({request.A})";
                case SqlGeoFunctionId.Length: return $"ST_Length({request.A})";
                case SqlGeoFunctionId.Srid: return $"ST_SRID({request.A})";
                case SqlGeoFunctionId.GeometryType: return $"ST_GeometryType({request.A})";
                case SqlGeoFunctionId.IsEmpty: return $"ST_IsEmpty({request.A})";
                case SqlGeoFunctionId.X: return $"ST_X({request.A})";
                case SqlGeoFunctionId.Y: return $"ST_Y({request.A})";
                case SqlGeoFunctionId.Envelope: return $"ST_Envelope({request.A})";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>
        /// Shared renderer for the OGC <c>ST_*</c> predicate grammar (PostGIS, MySQL, SpatiaLite). OGC
        /// predicates already return a boolean. <paramref name="nativeDWithin"/> selects
        /// <c>ST_DWithin</c> (PostGIS) versus a portable <c>ST_Distance(...) &lt;= d</c> (MySQL,
        /// SpatiaLite) for the within-distance test.
        /// </summary>
        /// <param name="request">The predicate and its operands.</param>
        /// <param name="nativeDWithin">Whether the dialect has a native within-distance function.</param>
        internal static string RenderOgcGeometryPredicate(in GeoPredicateRequest request, bool nativeDWithin)
        {
            switch (request.Op)
            {
                case SqlGeoPredicateId.Intersects: return $"ST_Intersects({request.A}, {request.B})";
                case SqlGeoPredicateId.Disjoint: return $"ST_Disjoint({request.A}, {request.B})";
                case SqlGeoPredicateId.Equals: return $"ST_Equals({request.A}, {request.B})";
                case SqlGeoPredicateId.Touches: return $"ST_Touches({request.A}, {request.B})";
                case SqlGeoPredicateId.Within: return $"ST_Within({request.A}, {request.B})";
                case SqlGeoPredicateId.Contains: return $"ST_Contains({request.A}, {request.B})";
                case SqlGeoPredicateId.Overlaps: return $"ST_Overlaps({request.A}, {request.B})";
                case SqlGeoPredicateId.Crosses: return $"ST_Crosses({request.A}, {request.B})";
                case SqlGeoPredicateId.DWithin:
                    return nativeDWithin
                        ? $"ST_DWithin({request.A}, {request.B}, {Metadata.GeometryDdlHelper.Number(request.Distance)})"
                        : $"(ST_Distance({request.A}, {request.B}) <= {Metadata.GeometryDdlHelper.Number(request.Distance)})";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }
    }
}
