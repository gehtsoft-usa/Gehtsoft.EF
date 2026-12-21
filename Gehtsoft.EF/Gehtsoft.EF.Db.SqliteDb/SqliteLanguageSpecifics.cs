using System;
using System.Data;
using System.Globalization;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.SqliteDb
{
    public class SqliteDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        // The query-model generator of this dialect (CLAUDE/QUERY_MODEL).
        internal override SqlDb.QueryModel.SqlGenerator CreateGenerator() => new SqliteSqlGenerator(this);

        // A comparison is a value (0 / 1) and a value a condition in SQLite (Phase 0, spike B).
        internal override bool BooleanIsValue => true;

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

        private static readonly Func<object, object> gDateAsString = v =>
        {
            DateTime dt = (DateTime)v;
            if (dt.Kind != DateTimeKind.Utc)
                dt = dt.ToUniversalTime();
            if (dt.Ticks == 0)
                return DBNull.Value;
            return dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        };

        private static readonly Func<object, object> gDateAsDouble = v =>
        {
            DateTime dt = (DateTime)v;
            if (dt.Ticks == 0)
                return DBNull.Value;
            return DateTimeTool.ToOADate(dt);
        };

        private static readonly Func<object, object> gDecimalAsDouble = v => (double)(decimal)v;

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
            if (type == typeof(DateTime))
            {
                // read on every call: the option may change at run time
                bool asString = SqliteGlobalOptions.StoreDateAsString;
                dbtype = asString ? DbType.String : DbType.Double;
                converter = asString ? gDateAsString : gDateAsDouble;
                return true;
            }
            if (type == typeof(decimal))
            {
                dbtype = DbType.Double;
                converter = gDecimalAsDouble;
                return true;
            }
            return base.MapType(type, out dbtype, out converter);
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

        public override bool DropColumnSupported => false;

        public override bool ModifyColumnSupported => false;

        public override bool SupportFunctionsInIndexes => true;

    }
}
