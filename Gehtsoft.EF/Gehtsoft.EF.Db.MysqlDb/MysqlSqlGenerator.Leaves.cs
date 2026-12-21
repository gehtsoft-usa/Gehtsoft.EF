using System;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.MysqlDb
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class MysqlSqlGenerator
    {
        internal override string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            switch (function)
            {
                case SqlFunctionId.ToString:
                    return $"CAST({args[0]} AS CHAR)";
                case SqlFunctionId.ToInteger:
                    return $"CAST({args[0]} AS SIGNED)";
                case SqlFunctionId.ToDouble:
                    return $"CAST({args[0]} AS DOUBLE)";
                case SqlFunctionId.ToDate:
                    return $"CAST({args[0]} AS DATE)";
                case SqlFunctionId.ToTimestamp:
                    return $"CAST({args[0]} AS DATETIME)";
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
                        builder.Append(")");
                        return builder.ToString();
                    }
                case SqlFunctionId.Now:
                    return "UTC_TIMESTAMP()";
                case SqlFunctionId.LinuxSeconds:
                    return "UNIX_TIMESTAMP()";

                default:
                    return base.GetSqlFunction(function, args);
            }
        }

        /// <summary>Renders a MySQL geometry value/scalar operation in the OGC <c>ST_*</c> grammar.</summary>
        internal override string GeometryFunction(in GeoFunctionRequest request)
            => RenderOgcGeometryFunction(request);

        /// <summary>Renders a MySQL geometry predicate; within-distance uses <c>ST_Distance(...) &lt;= d</c>.</summary>
        internal override string GeometryPredicate(in GeoPredicateRequest request)
            => RenderOgcGeometryPredicate(request, nativeDWithin: false);

        /// <summary>
        /// Renders a MySQL / MariaDB geometry column: <c>&lt;SUBTYPE&gt; [NOT NULL] [SRID &lt;srid&gt;]</c>. The
        /// column is forced NOT NULL when a spatial index is declared (both engines require it). The
        /// spatial-reference clause is supplied by <see cref="MysqlDbLanguageSpecifics.AppendColumnSrid"/> (dialect-specific). Both
        /// engines are 2-D only, so declaring Z/M throws.
        /// </summary>
        internal override string GeometryColumnDDL(TableDescriptor.ColumnInfo column)
        {
            GeometryColumnMetadata geo = column.Geometry;
            if (geo.HasZ || geo.HasM)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

            var builder = new StringBuilder(GeometryDdlHelper.SubtypeName(geo.Subtype).ToUpperInvariant());
            if (!column.Nullable || geo.Indexes.Count > 0)
                builder.Append(" NOT NULL");
            ((MysqlDbLanguageSpecifics)Specifics).AppendColumnSrid(builder, geo);
            return builder.ToString();
        }

        internal override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is DateTime dt)
                return $"'{dt.Year:0000}-{dt.Month:00}-{dt.Day:00}'";

            return base.FormatValue(value);
        }

        internal override bool SelectRequiresLimitWhenOffsetIsSet => true;
    }
}
