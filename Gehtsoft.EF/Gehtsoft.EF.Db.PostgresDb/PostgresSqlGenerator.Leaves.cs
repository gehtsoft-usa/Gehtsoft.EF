using System;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

namespace Gehtsoft.EF.Db.PostgresDb
{
    // The leaf renderers of the dialect (DESIGN.md §9.5): moved here from the language specifics (Phase 9 step 4).
    internal partial class PostgresSqlGenerator
    {
        internal override string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            return function switch
            {
                SqlFunctionId.ToString => $"CAST({args[0]} AS VARCHAR)",
                SqlFunctionId.ToInteger => $"CAST({args[0]} AS INT)",
                SqlFunctionId.ToDouble => $"CAST({args[0]} AS NUMERIC)",
                SqlFunctionId.ToDate => $"CAST({args[0]} AS DATE)",
                SqlFunctionId.ToTimestamp => $"CAST({args[0]} AS TIMESTAMP)",
                SqlFunctionId.Year => $"EXTRACT(YEAR FROM {args[0]})",
                SqlFunctionId.Month => $"EXTRACT(MONTH FROM {args[0]})",
                SqlFunctionId.Day => $"EXTRACT(DAY FROM {args[0]})",
                SqlFunctionId.Hour => $"EXTRACT(HOUR FROM {args[0]})",
                SqlFunctionId.Minute => $"EXTRACT(MINUTE FROM {args[0]})",
                SqlFunctionId.Second => $"EXTRACT(SECOND FROM {args[0]})",
                SqlFunctionId.Now => "(now() AT TIME ZONE 'UTC')",
                SqlFunctionId.LinuxSeconds => "CAST(EXTRACT(EPOCH FROM now()) AS BIGINT)",
                _ => base.GetSqlFunction(function, args),
            };
        }

        /// <summary>
        /// Renders a PostgreSQL JSON extraction. The JSON is stored as `text`, so it is cast to
        /// `jsonb` inline, the value is pulled with the `#&gt;&gt;` (text) path operator and then cast
        /// to the target type.
        /// </summary>
        internal override string JsonExtract(string column, string path, System.Data.DbType type)
        {
            string extract = $"(({column})::jsonb #>> '{PostgresJsonPath(path)}')";
            string cast = PostgresJsonCast(type);
            return cast == null ? extract : $"({extract}::{cast})";
        }

        /// <summary>Renders a PostGIS geometry value/scalar operation in the OGC <c>ST_*</c> grammar.</summary>
        internal override string GeometryFunction(in GeoFunctionRequest request)
            => RenderOgcGeometryFunction(request);

        /// <summary>Renders a PostGIS geometry predicate; within-distance uses the native <c>ST_DWithin</c>.</summary>
        internal override string GeometryPredicate(in GeoPredicateRequest request)
            => RenderOgcGeometryPredicate(request, nativeDWithin: true);

        /// <summary>Renders a PostGIS geometry column: <c>geometry(&lt;subtype&gt;&lt;Z/M&gt;,&lt;srid&gt;)</c>.</summary>
        internal override string GeometryColumnDDL(TableDescriptor.ColumnInfo column)
        {
            GeometryColumnMetadata geo = column.Geometry;
            string type = $"geometry({GeometryDdlHelper.SubtypeName(geo.Subtype)}{GeometryDdlHelper.DimensionSuffix(geo.HasZ, geo.HasM)},{geo.Srid})";
            return column.Nullable ? type : type + " NOT NULL";
        }

        internal override string FormatValue(object value)
        {
            if (value is bool b)
                return b ? "TRUE" : "FALSE";
            if (value is DateTime dt)
                return $"CAST('{dt.Year:0000}-{dt.Month:00}-{dt.Day:00}' AS DATE)";
            return base.FormatValue(value);
        }

        // "$.address.zip" -> "{address,zip}"; "$.children[0]" -> "{children,0}"
        private static string PostgresJsonPath(string path)
        {
            string p = path;
            if (p.StartsWith('$'))
                p = p.Substring(1);
            // an array element "[N]" becomes a path step ",N"
            p = p.Replace("]", "").Replace("[", ".");
            p = p.Replace(".", ",").Trim(',');
            return "{" + p + "}";
        }

        private static string PostgresJsonCast(System.Data.DbType type)
        {
            switch (type)
            {
                case System.Data.DbType.Int16:
                case System.Data.DbType.Int32:
                    return "integer";
                case System.Data.DbType.Int64:
                    return "bigint";
                case System.Data.DbType.Double:
                    return "double precision";
                case System.Data.DbType.Single:
                    return "real";
                case System.Data.DbType.Decimal:
                case System.Data.DbType.Currency:
                    return "numeric";
                case System.Data.DbType.Boolean:
                    return "boolean";
                case System.Data.DbType.DateTime:
                case System.Data.DbType.DateTime2:
                case System.Data.DbType.Date:
                    // text->timestamp is not IMMUTABLE (cannot be indexed); index the ISO-8601 text,
                    // which sorts chronologically. Same as SQLite/Oracle (string comparison).
                    return null;
                default:
                    return null; // string / other -> keep as text
            }
        }
    }
}
