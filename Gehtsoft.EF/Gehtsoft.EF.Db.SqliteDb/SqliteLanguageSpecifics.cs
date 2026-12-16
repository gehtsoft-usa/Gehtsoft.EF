using System;
using System.Data;
using System.Globalization;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.SqliteDb
{
    public class SqliteDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        /// <summary>
        /// The driver identifier of this dialect.
        /// </summary>
        public override string DbName => UniversalSqlDbFactory.SQLITE;

        /// <summary>
        /// SQLite supports JSON columns (JSON1).
        /// </summary>
        public override bool SupportsJson => true;

        /// <summary>
        /// SQLite provides geometry columns through the SpatiaLite extension (the geometry column is
        /// added after CREATE TABLE via <c>AddGeometryColumn</c>). Requires
        /// <see cref="SqliteGlobalOptions.EnableSpatial"/> + the native <c>mod_spatialite</c> at runtime.
        /// </summary>
        public override bool SupportsGeometry => true;

        /// <summary>Renders a SpatiaLite geometry value/scalar operation in the OGC <c>ST_*</c> grammar.</summary>
        public override string GeometryFunction(in GeoFunctionRequest request)
            => RenderOgcGeometryFunction(request);

        /// <summary>Renders a SpatiaLite geometry predicate; within-distance uses <c>ST_Distance(...) &lt;= d</c>.</summary>
        public override string GeometryPredicate(in GeoPredicateRequest request)
            => RenderOgcGeometryPredicate(request, nativeDWithin: false);

        /// <summary>
        /// Renders a SQLite JSON extraction. SQLite is dynamically typed and its `CREATE INDEX` is
        /// not wrapped in a quoted block, so neither the target type nor <paramref name="forDdl"/>
        /// affects the expression.
        /// </summary>
        public override string JsonExtract(string column, string path, DbType type, bool forDdl)
        {
            ValidateJsonPath(path);
            return $"json_extract({column}, '{path}')";
        }

        // SQLite json_extract returns a JSON boolean as the integer 1/0.
        public override object JsonEncodeValue(DbType type, object value)
        {
            if (value != null && type == DbType.Boolean && value is bool b)
                return b ? 1 : 0;
            return base.JsonEncodeValue(type, value);
        }

        public override object JsonDecodeValue(DbType type, object value)
        {
            if (value != null && !(value is DBNull) && type == DbType.Boolean)
                return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture) != 0;
            return base.JsonDecodeValue(type, value);
        }

        public override string TypeName(DbType type, int size, int precision, bool autoincrement)
        {
            switch (type)
            {
                case DbType.String:
                    return "TEXT";
                case DbType.Int16:
                case DbType.Int32:
                case DbType.Int64:
                    return "INTEGER";
                case DbType.Date:
                case DbType.DateTime:
                    return SqliteGlobalOptions.StoreDateAsString ? "TEXT" : "REAL";
                case DbType.Single:
                case DbType.Double:
                    return "REAL";
                case DbType.Binary:
                    return "BLOB";
                case DbType.Boolean:
                    return "INTEGER";
                case DbType.Guid:
                    return "TEXT";
                case DbType.Decimal:
                    return "REAL";
                default:
                    throw new InvalidOperationException("The type is not supported");
            }
        }

        public override bool TypeToDb(Type type, out DbType dbtype)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (type == typeof(bool))
            {
                dbtype = DbType.Int32;
                return true;
            }
            if (type == typeof(Guid))
            {
                dbtype = DbType.String;
                return true;
            }
            if (type == typeof(DateTime))
            {
                dbtype = SqliteGlobalOptions.StoreDateAsString ? DbType.String : DbType.Double;
                return true;
            }
            if (type == typeof(decimal))
            {
                dbtype = DbType.Double;
                return true;
            }

            return base.TypeToDb(type, out dbtype);
        }

        public override void ToDbValue(ref object value, Type type, out DbType dbtype)
        {
            if (type == typeof(bool))
            {
                dbtype = DbType.Int32;
                value = (bool)value ? 1 : 0;
            }
            else if (type == typeof(bool?))
            {
                dbtype = DbType.Int32;
                if (value == null)
                    value = DBNull.Value;
                else
                    value = (bool)(bool?)value ? 1 : 0;
            }
            else if (type == typeof(Guid))
            {
                dbtype = DbType.String;
                value = ((Guid)value).ToString("D");
            }
            else if (type == typeof(Guid?))
            {
                dbtype = DbType.String;
                if (value == null)
                    value = DBNull.Value;
                else
                    value = ((Guid)(Guid?)value).ToString("D");
            }
            else if (type == typeof(DateTime))
            {
                if (SqliteGlobalOptions.StoreDateAsString)
                {
                    dbtype = DbType.String;
                    DateTime dt = (DateTime)value;
                    if (dt.Kind != DateTimeKind.Utc)
                        dt = dt.ToUniversalTime();
                    if (dt.Ticks == 0)
                        value = DBNull.Value;
                    else
                        value = dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                }
                else
                {
                    dbtype = DbType.Double;
                    DateTime dt = (DateTime)value;
                    if (dt.Ticks == 0)
                        value = DBNull.Value;
                    else
                        value = DateTimeTool.ToOADate(dt);
                }
            }
            else if (type == typeof(DateTime?))
            {
                if (SqliteGlobalOptions.StoreDateAsString)
                {
                    dbtype = DbType.String;
                    if (value == null)
                        value = DBNull.Value;
                    else
                    {
                        DateTime dt = (DateTime)(DateTime?)value;
                        if (dt.Kind != DateTimeKind.Utc)
                            dt = dt.ToUniversalTime();
                        if (dt.Ticks == 0)
                            value = DBNull.Value;
                        else
                            value = dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                    }
                }
                else
                {
                    dbtype = DbType.Double;
                    if (value == null)
                        value = DBNull.Value;
                    else
                    {
                        DateTime dt = (DateTime)(DateTime?)value;
                        if (dt.Ticks == 0)
                            value = DBNull.Value;
                        else
                            value = DateTimeTool.ToOADate(dt);
                    }
                }
            }
            else if (type == typeof(decimal))
            {
                dbtype = DbType.Double;
                value = (double)(decimal)value;
            }
            else if (type == typeof(decimal?))
            {
                dbtype = DbType.Double;
                if (value == null)
                    value = DBNull.Value;
                else
                    value = (double)(decimal)value;
            }
            else
                base.ToDbValue(ref value, type, out dbtype);
        }

        public override object TranslateValue(object value, Type type)
        {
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
            else if (type == typeof(DateTime))
            {
                if (value == null)
                    return new DateTime(0, DateTimeKind.Unspecified);

                if (SqliteGlobalOptions.StoreDateAsString)
                {
                    if (!DateTime.TryParseExact((string)value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
                        return new DateTime(0, DateTimeKind.Unspecified);
                    return dt;
                }
                else
                    return DateTimeTool.FromOADate((double)TranslateValue(value, typeof(double)));
            }
            else if (type == typeof(DateTime?))
            {
                if (value == null)
                    return (DateTime?)null;

                return TranslateValue(value, typeof(DateTime));
            }
            else
                // decimals are stored as REAL (see ToDbValue); the base TypeConverter turns the double
                // back into a decimal in a runtime-independent way
                return base.TranslateValue(value, type);
        }

        public override TransactionSupport SupportsTransactions => TransactionSupport.Nested;

        public override bool OuterJoinSupported => false;

        public override bool RightJoinSupported => false;

        public override bool DropColumnSupported => false;

        public override bool ModifyColumnSupported => false;

        public override string GetSqlFunction(SqlFunctionId function, string[] args)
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

        public override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is DateTime)
            {
                ToDbValue(ref value, typeof(DateTime), out DbType _);
                return FormatValue(value);
            }
            return base.FormatValue(value);
        }

        public override bool SupportFunctionsInIndexes => true;

        public override bool SelectRequiresLimitWhenOffsetIsSet => true;
    }
}
