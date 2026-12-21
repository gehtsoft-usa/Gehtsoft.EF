using System;
using System.Data;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.PostgresDb
{
    public class PostgresDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        // The query-model generator of this dialect (CLAUDE/QUERY_MODEL).
        internal override SqlDb.QueryModel.SqlGenerator CreateGenerator() => new PostgresSqlGenerator(this);

        /// <summary>
        /// The driver identifier of this dialect.
        /// </summary>
        public override string DbName => UniversalSqlDbFactory.POSTGRES;

        /// <summary>
        /// PostgreSQL supports JSON columns (jsonb).
        /// </summary>
        public override bool SupportsJson => true;

        /// <summary>PostGIS provides geometry columns.</summary>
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
                        typeName = $"varchar({size})";
                    break;
                case DbType.Int16:
                    typeName = "smallint";
                    break;
                case DbType.Int32:
                    if (autoincrement)
                        typeName = "serial";
                    else
                        typeName = "integer";
                    break;
                case DbType.Int64:
                    if (autoincrement)
                        typeName = "bigserial";
                    else
                        typeName = "bigint";
                    break;
                case DbType.Date:
                    typeName = "date";
                    break;
                case DbType.DateTime:
                    typeName = "timestamp";
                    break;
                case DbType.Single:
                case DbType.Double:
                    if (size == 0 && precision == 0)
                        typeName = "double precision";
                    else if (size == 0 && precision != 0)
                        typeName = $"numeric(32, {precision})";
                    else
                        typeName = $"numeric({size}, {precision})";
                    break;
                case DbType.Binary:
                    typeName = "bytea";
                    break;
                case DbType.Boolean:
                    typeName = "boolean";
                    break;
                case DbType.Guid:
                    typeName = "uuid";
                    break;
                case DbType.Decimal:
                    if (size == 0 && precision == 0)
                        typeName = "double precision";
                    else if (size == 0 && precision != 0)
                        typeName = $"numeric(32, {precision})";
                    else
                        typeName = $"numeric({size}, {precision})";
                    break;
                default:
                    throw new InvalidOperationException("The type is not supported");
            }
            return typeName;
        }

        public override TransactionSupport SupportsTransactions => TransactionSupport.Nested;

        public override bool AllNonAggregatesInGroupBy => true;

        public override DateTime? MinDate => new DateTime(-4713, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxDate => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MinTimestamp => new DateTime(-4713, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxTimestamp => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);

        public override bool SupportFunctionsInIndexes => true;

        public override object TranslateValue(object value, Type type)
        {
            if (value is System.DateOnly dol)
                value = dol.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            return base.TranslateValue(value, type);
        }
    }
}
