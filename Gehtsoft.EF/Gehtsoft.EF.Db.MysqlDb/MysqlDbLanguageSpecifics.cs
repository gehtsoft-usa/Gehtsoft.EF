using System;
using System.Data;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;

namespace Gehtsoft.EF.Db.MysqlDb
{
    /// <summary>
    /// Common base for the MySQL-family dialects. MySQL 8 (<see cref="MySql8LanguageSpecifics"/>) and MariaDB
    /// (<see cref="MariaDbLanguageSpecifics"/>) share almost everything but diverge on a few DDL / SQL details.
    /// Each leaf supplies its own behaviour by overriding the hooks below - including acting as the factory for
    /// the builders that differ between the two engines - so the divergence lives in the subclass rather than in
    /// runtime branches. The connection selects the leaf from the server version at open time.
    /// </summary>
    public abstract class MysqlDbLanguageSpecifics : SqlDbLanguageSpecifics
    {
        // The query-model generator of this dialect (CLAUDE/QUERY_MODEL).
        internal override SqlDb.QueryModel.SqlGenerator CreateGenerator() => new MysqlSqlGenerator(this);

        /// <summary>
        /// The driver identifier of this dialect.
        /// </summary>
        public override string DbName => UniversalSqlDbFactory.MYSQL;

        /// <summary>MySQL 8 and MariaDB provide geometry columns (2-D only).</summary>
        public override bool SupportsGeometry => true;

        /// <summary>
        /// Appends the geometry column's spatial-reference clause. MySQL 8 emits <c>SRID &lt;srid&gt;</c>;
        /// MariaDB has no such column attribute (it carries the SRID on the value), so it appends nothing.
        /// </summary>
        protected internal abstract void AppendColumnSrid(StringBuilder builder, GeometryColumnMetadata geo);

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
                        typeName = "double";
                    else if (size == 0 && precision != 0)
                        typeName = $"numeric(32, {precision})";
                    else
                        typeName = $"numeric({size}, {precision})";
                    break;
                case DbType.Binary:
                    typeName = "blob";
                    break;
                case DbType.Boolean:
                    typeName = "smallint";
                    break;
                case DbType.Guid:
                    typeName = "varchar(40)";
                    break;
                case DbType.Decimal:
                    if (size == 0 && precision == 0)
                        typeName = "double";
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

        protected override bool MapType(Type type, out DbType dbtype, out Func<object, object> converter)
        {
            if (type == typeof(bool))
            {
                dbtype = DbType.Int16;
                converter = BoolAsInt;
                return true;
            }
            if (type == typeof(Guid))
            {
                dbtype = DbType.String;
                converter = GuidAsString;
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
                short t = (short)TranslateValue(value, typeof(short));
                return t != 0;
            }
            else if (type == typeof(bool?))
            {
                if (value == null)
                    return (bool?)null;
                short t = (short)TranslateValue(value, typeof(short));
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
            else
                return base.TranslateValue(value, type);
        }

        public override TransactionSupport SupportsTransactions => TransactionSupport.Nested;

        // MySQL/MariaDB reject a DELETE/UPDATE whose sub-query reads the table being modified (error 1093).
        public override bool SelfReferenceInDeleteAllowed => false;

        public override DateTime? MinDate => new DateTime(1000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxDate => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MinTimestamp => new DateTime(1000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        public override DateTime? MaxTimestamp => new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Unspecified);
        public override bool CaseSensitiveStringComparison => false;
        public override bool IndexForFKCreatedAutomatically => true;
        public override bool HierarchicalQuerySupported => false;

        // neither MySQL nor MariaDB has FULL OUTER JOIN
        public override bool OuterJoinSupported => false;
    }
}
