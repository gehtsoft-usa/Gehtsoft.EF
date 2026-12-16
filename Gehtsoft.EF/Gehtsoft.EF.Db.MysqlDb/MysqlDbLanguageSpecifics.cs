using System;
using System.Data;
using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;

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
        protected abstract void AppendColumnSrid(StringBuilder builder, GeometryColumnMetadata geo);

        /// <summary>Creates the dialect's <c>DROP INDEX</c> builder.</summary>
        internal abstract DropIndexBuilder CreateDropIndexBuilder(string table, string name);

        /// <summary>Creates the dialect's <c>UPDATE</c> builder.</summary>
        internal abstract UpdateQueryBuilder CreateUpdateQueryBuilder(TableDescriptor descriptor);

        /// <summary>
        /// Renders a MySQL / MariaDB geometry column: <c>&lt;SUBTYPE&gt; [NOT NULL] [SRID &lt;srid&gt;]</c>. The
        /// column is forced NOT NULL when a spatial index is declared (both engines require it). The
        /// spatial-reference clause is supplied by <see cref="AppendColumnSrid"/> (dialect-specific). Both
        /// engines are 2-D only, so declaring Z/M throws.
        /// </summary>
        public override string GeometryColumnDDL(TableDescriptor.ColumnInfo column)
        {
            GeometryColumnMetadata geo = column.Geometry;
            if (geo.HasZ || geo.HasM)
                throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

            var builder = new StringBuilder(GeometryDdlHelper.SubtypeName(geo.Subtype).ToUpperInvariant());
            if (!column.Nullable || geo.Indexes.Count > 0)
                builder.Append(" NOT NULL");
            AppendColumnSrid(builder, geo);
            return builder.ToString();
        }

        /// <summary>Renders a MySQL geometry value/scalar operation in the OGC <c>ST_*</c> grammar.</summary>
        public override string GeometryFunction(in GeoFunctionRequest request)
            => RenderOgcGeometryFunction(request);

        /// <summary>Renders a MySQL geometry predicate; within-distance uses <c>ST_Distance(...) &lt;= d</c>.</summary>
        public override string GeometryPredicate(in GeoPredicateRequest request)
            => RenderOgcGeometryPredicate(request, nativeDWithin: false);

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

        public override bool TypeToDb(Type type, out DbType dbtype)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (type == typeof(bool))
            {
                dbtype = DbType.Int16;
                return true;
            }
            if (type == typeof(Guid))
            {
                dbtype = DbType.String;
                return true;
            }

            return base.TypeToDb(type, out dbtype);
        }

        public override void ToDbValue(ref object value, Type type, out DbType dbtype)
        {
            if (type == typeof(bool))
            {
                dbtype = DbType.Int16;
                value = (bool)value ? 1 : 0;
            }
            else if (type == typeof(bool?))
            {
                dbtype = DbType.Int16;
                if (value == null)
                    value = DBNull.Value;
                else
                    value = ((bool)(bool?)value) ? 1 : 0;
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
            else
                base.ToDbValue(ref value, type, out dbtype);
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

        public override string GetSqlFunction(SqlFunctionId function, string[] args)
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

        public override string FormatValue(object value)
        {
            if (value is bool b)
                return FormatValue(b ? 1 : 0);
            if (value is DateTime dt)
                return $"'{dt.Year:0000}-{dt.Month:00}-{dt.Day:00}'";

            return base.FormatValue(value);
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
        public override bool SelectRequiresLimitWhenOffsetIsSet => true;
        public override bool HierarchicalQuerySupported => false;

        // neither MySQL nor MariaDB has FULL OUTER JOIN
        public override bool OuterJoinSupported => false;
    }
}
