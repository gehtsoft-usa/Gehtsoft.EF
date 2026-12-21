using System;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.MssqlDb
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class MssqlSqlGenerator
    {
        internal override string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            switch (function)
            {
                case SqlFunctionId.ToString:
                    return $"CONVERT(varchar, {args[0]})";
                case SqlFunctionId.ToInteger:
                    return $"CONVERT(int, {args[0]})";
                case SqlFunctionId.ToDouble:
                    return $"CONVERT(float, {args[0]})";
                case SqlFunctionId.ToDate:
                    return $"CONVERT(date, {args[0]})";
                case SqlFunctionId.ToTimestamp:
                    return $"CONVERT(datetime, {args[0]})";
                case SqlFunctionId.Trim:
                    return $"LTRIM(RTRIM({args[0]}))";
                case SqlFunctionId.Hour:
                    return $"DATEPART(HOUR, {args[0]})";
                case SqlFunctionId.Minute:
                    return $"DATEPART(MINUTE, {args[0]})";
                case SqlFunctionId.Second:
                    return $"DATEPART(SECOND, {args[0]})";
                case SqlFunctionId.Length:
                    return $"LEN({args[0]})";
                case SqlFunctionId.Concat:
                    {
                        StringBuilder builder = new StringBuilder("CONCAT(");
                        bool first = true;
                        foreach (string arg in args)
                        {
                            if (!first)
                                builder.Append(", ");
                            else
                                first = false;
                            builder.Append(arg);
                        }
                        builder.Append(')');
                        return builder.ToString();
                    }
                case SqlFunctionId.Now:
                    return "GETUTCDATE()";
                case SqlFunctionId.LinuxSeconds:
                    return "DATEDIFF_BIG(SECOND, '19700101', SYSUTCDATETIME())";
                default:
                    return base.GetSqlFunction(function, args);
            }
        }

        /// <summary>Renders a SQL Server geometry value/scalar operation using method-call syntax on the <c>geometry</c> UDT.</summary>
        internal override string GeometryFunction(in GeoFunctionRequest request)
        {
            switch (request.Op)
            {
                case SqlGeoFunctionId.FromWkb: return $"geometry::STGeomFromWKB({request.Parameter}, {request.Srid})";
                case SqlGeoFunctionId.AsBinary: return $"{request.A}.STAsBinary()";
                case SqlGeoFunctionId.Distance: return $"{request.A}.STDistance({request.B})";
                case SqlGeoFunctionId.Area: return $"{request.A}.STArea()";
                case SqlGeoFunctionId.Length: return $"{request.A}.STLength()";
                case SqlGeoFunctionId.Srid: return $"{request.A}.STSrid";
                case SqlGeoFunctionId.GeometryType: return $"{request.A}.STGeometryType()";
                case SqlGeoFunctionId.IsEmpty: return $"{request.A}.STIsEmpty()";
                case SqlGeoFunctionId.X: return $"{request.A}.STX";
                case SqlGeoFunctionId.Y: return $"{request.A}.STY";
                case SqlGeoFunctionId.Envelope: return $"{request.A}.STEnvelope()";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>Renders a SQL Server geometry predicate; the <c>bit</c> result is normalized with <c>= 1</c>.</summary>
        internal override string GeometryPredicate(in GeoPredicateRequest request)
        {
            switch (request.Op)
            {
                case SqlGeoPredicateId.Intersects: return $"({request.A}.STIntersects({request.B}) = 1)";
                case SqlGeoPredicateId.Disjoint: return $"({request.A}.STDisjoint({request.B}) = 1)";
                case SqlGeoPredicateId.Equals: return $"({request.A}.STEquals({request.B}) = 1)";
                case SqlGeoPredicateId.Touches: return $"({request.A}.STTouches({request.B}) = 1)";
                case SqlGeoPredicateId.Within: return $"({request.A}.STWithin({request.B}) = 1)";
                case SqlGeoPredicateId.Contains: return $"({request.A}.STContains({request.B}) = 1)";
                case SqlGeoPredicateId.Overlaps: return $"({request.A}.STOverlaps({request.B}) = 1)";
                case SqlGeoPredicateId.Crosses: return $"({request.A}.STCrosses({request.B}) = 1)";
                case SqlGeoPredicateId.DWithin: return $"({request.A}.STDistance({request.B}) <= {GeometryDdlHelper.Number(request.Distance)})";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>
        /// Renders a SQL Server geometry column: <c>geometry</c> (the SRID is enforced by the
        /// constructor, not the column type).
        /// </summary>
        internal override string GeometryColumnDDL(TableDescriptor.ColumnInfo column)
            => column.Nullable ? "geometry" : "geometry NOT NULL";

        internal override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is DateTime dt)
                return $"{{d '{dt.Year:0000}-{dt.Month:00}-{dt.Day:00}'}}";

            return base.FormatValue(value);
        }

        internal override bool SelectRequiresLimitWhenOffsetIsSet => true;
    }
}
