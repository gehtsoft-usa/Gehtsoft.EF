using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.SqliteDb
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class SqliteSqlGenerator
    {
        internal override string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            switch (function)
            {
                case SqlFunctionId.ToInteger:
                    return $"CAST({args[0]} AS INTEGER)";
                case SqlFunctionId.ToDouble:
                    return $"CAST({args[0]} AS REAL)";
                case SqlFunctionId.ToString:
                    return $"TOSTRING({args[0]})";
                case SqlFunctionId.ToDate:
                    if (SqliteGlobalOptions.StoreDateAsString)
                        return $"STRFTIME('%Y-%m-%d %H:%M:%S', {args[0]})";
                    else
                        return $"(JULIANDAY({args[0]}) - 2415018.5)";
                case SqlFunctionId.ToTimestamp:
                    return $"CAST((JULIANDAY({args[0]}) - 2440587.5) * 86400 AS INTEGER)";
                case SqlFunctionId.Left:
                    return $"SLEFT({args[0]}, {args[1]})";
                case SqlFunctionId.Now:
                    // Match the active DateTime storage model: ISO string, or the OADate double
                    // (days since 1899-12-30). 2415018.5 is the Julian day of the OADate epoch, so
                    // JULIANDAY('now') - 2415018.5 is exactly the OADate of the current UTC instant
                    // (the same conversion ToDate uses in double mode).
                    return SqliteGlobalOptions.StoreDateAsString
                        ? "STRFTIME('%Y-%m-%d %H:%M:%S', 'now')"
                        : "(JULIANDAY('now') - 2415018.5)";
                case SqlFunctionId.LinuxSeconds:
                    return "CAST(STRFTIME('%s', 'now') AS INTEGER)";
                default:
                    return base.GetSqlFunction(function, args);
            }
        }

        /// <summary>
        /// Renders a SQLite JSON extraction. SQLite is dynamically typed, so the target type does not
        /// affect the expression.
        /// </summary>
        internal override string JsonExtract(string column, string path, DbType type)
        {
            SqlDbLanguageSpecifics.ValidateJsonPath(path);
            return $"json_extract({column}, '{path}')";
        }

        /// <summary>Renders a SpatiaLite geometry value/scalar operation in the OGC <c>ST_*</c> grammar.</summary>
        internal override string GeometryFunction(in GeoFunctionRequest request)
            => RenderOgcGeometryFunction(request);

        /// <summary>Renders a SpatiaLite geometry predicate; within-distance uses <c>ST_Distance(...) &lt;= d</c>.</summary>
        internal override string GeometryPredicate(in GeoPredicateRequest request)
            => RenderOgcGeometryPredicate(request, nativeDWithin: false);

        internal override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is DateTime)
            {
                Specifics.ToDbValue(ref value, typeof(DateTime), out DbType _);
                return FormatValue(value);
            }
            return base.FormatValue(value);
        }

        internal override bool SelectRequiresLimitWhenOffsetIsSet => true;
    }
}
