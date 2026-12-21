using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.MssqlDb
{
    public class MssqlDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        // The query-model generator of this dialect (CLAUDE/QUERY_MODEL).
        internal override SqlDb.QueryModel.SqlGenerator CreateGenerator() => new MssqlSqlGenerator(this);

        /// <summary>
        /// The driver identifier of this dialect.
        /// </summary>
        public override string DbName => UniversalSqlDbFactory.MSSQL;

        /// <summary>SQL Server provides the built-in <c>geometry</c> type.</summary>
        public override bool SupportsGeometry => true;

        public override string TypeName(DbType type, int size, int precision, bool autoincrement)
        {
            string typeName;
            switch (type)
            {
                case DbType.String:
                    if (size == 0)
                        typeName = "text";
                    else
                        typeName = $"nvarchar({size})";
                    break;
                case DbType.Int16:
                    typeName = "smallint";
                    break;
                case DbType.Int32:
                    typeName = "int";
                    break;
                case DbType.Int64:
                    typeName = "bigint";
                    break;
                case DbType.Date:
                    typeName = "date";
                    break;
                case DbType.DateTime:
                    typeName = "datetime";
                    break;
                case DbType.Single:
                case DbType.Double:
                    if (size == 0 && precision == 0)
                        typeName = "float(53)";
                    else if (size == 0)
                        typeName = $"numeric({38}, {precision})";
                    else
                        typeName = $"numeric({size}, {precision})";
                    break;
                case DbType.Binary:
                    typeName = "image";
                    break;
                case DbType.Boolean:
                    typeName = "int";
                    break;
                case DbType.Guid:
                    typeName = "uniqueidentifier";
                    break;
                case DbType.Decimal:
                    if (size == 0 && precision == 0)
                        typeName = "float(53)";
                    else if (size == 0)
                        typeName = $"numeric({38}, {precision})";
                    else
                        typeName = $"numeric({size}, {precision})";
                    break;
                default:
                    throw new InvalidOperationException("The type is not supported");
            }

            if (autoincrement)
                typeName += " identity(1, 1)";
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
            return base.MapType(type, out dbtype, out converter);
        }

        public override object TranslateValue(object value, Type type)
        {
            if (value is System.DateOnly dol)
                value = dol.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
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
            else
                return base.TranslateValue(value, type);
        }

        public override bool AllNonAggregatesInGroupBy => true;

        public override DateTime? MinDate => new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxDate => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MinTimestamp => new DateTime(1753, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxTimestamp => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);

        public override bool CaseSensitiveStringComparison => false;

    }
}
