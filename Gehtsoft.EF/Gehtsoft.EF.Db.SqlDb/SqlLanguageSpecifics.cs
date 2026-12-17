using System;
using System.Collections.Generic;
using System.Reflection;
using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Utils;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Gehtsoft.EF.Db.SqlDb
{
    /// <summary>
    /// The set of the rules specific for a particular database driver.
    /// </summary>
    public abstract class SqlDbLanguageSpecifics
    {
        /// <summary>
        /// The driver identifier of this dialect (one of the <see cref="UniversalSqlDbFactory"/>
        /// names, e.g. <c>"sqlite"</c>, <c>"npgsql"</c>, <c>"oracle"</c>, <c>"mssql"</c>,
        /// <c>"mysql"</c>). It matches the owning connection's
        /// <see cref="SqlDbConnection.ConnectionType"/> and is used to evaluate a composite index's
        /// <see cref="Metadata.CompositeIndex.ExcludeFor"/>. The default is an empty string
        /// (matches no driver).
        /// </summary>
        public virtual string DbName => "";

        /// <summary>
        /// Produces the physical (database) name of an index from the owner table name and the
        /// logical index name. The default is <c>&lt;table&gt;_&lt;index&gt;</c>.
        ///
        /// This is the single authority for index naming; index DDL and automatic index
        /// reconciliation both go through it, so a dialect can override it to satisfy its own
        /// identifier rules. Any override must keep the physical name starting with
        /// <c>&lt;table&gt;_</c> and be a deterministic, reversible function of its inputs, so that
        /// reconciliation can recognise and match framework-owned indexes.
        /// </summary>
        /// <param name="tableName">The owner table name.</param>
        /// <param name="indexName">The logical index name.</param>
        public virtual string IndexName(string tableName, string indexName) => $"{tableName}_{indexName}";

        /// <summary>
        /// Flag indicating whether the dialect supports JSON columns
        /// (<see cref="Gehtsoft.EF.Entities.JsonEntityPropertyAttribute"/>). `false` on the dialects
        /// where JSON values cannot be indexed with a plain expression index (MS SQL Server, MySQL);
        /// creating a JSON column on such a dialect throws <see cref="EfExceptionCode.FeatureNotSupported"/>.
        /// </summary>
        public virtual bool SupportsJson => false;

        /// <summary>
        /// Flag indicating whether the dialect supports geometry (spatial) columns
        /// (<see cref="Gehtsoft.EF.Entities.GeometryEntityPropertyAttribute"/>). `false` by default;
        /// creating a geometry column on a dialect where it is `false` throws
        /// <see cref="EfExceptionCode.FeatureNotSupported"/>.
        /// </summary>
        public virtual bool SupportsGeometry => false;

        /// <summary>
        /// Renders the inline column-declaration tail (everything after the column name) for a geometry
        /// column: the native spatial type plus any SRID / NOT NULL the dialect folds into the column.
        /// The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; only the spatial-capable
        /// dialects override it. (SpatiaLite adds its geometry column after CREATE TABLE and does not use
        /// this.)
        /// </summary>
        /// <param name="column">The geometry column; its geometry metadata carries subtype/SRID/dimensionality.</param>
        public virtual string GeometryColumnDDL(QueryBuilder.TableDescriptor.ColumnInfo column)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Flag indicating whether the dialect can render the geometry query surface (spatial predicates,
        /// measurements, accessors and the WKB construction/output wrappers). Defaults to
        /// <see cref="SupportsGeometry"/>: a dialect that can create a geometry column can also query it.
        /// </summary>
        public virtual bool SupportsGeometryQuery => SupportsGeometry;

        /// <summary>
        /// Renders the complete SQL fragment for a geometry value or scalar operation (WKB construction
        /// and output, measurement, accessors) in the dialect's own grammar. The default throws
        /// <see cref="EfExceptionCode.FeatureNotSupported"/>; only the spatial-capable dialects override it.
        /// </summary>
        /// <param name="request">The operation together with its operand expressions, SRID and tolerance.</param>
        public virtual string GeometryFunction(in GeoFunctionRequest request)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Renders the complete boolean SQL fragment for a geometry predicate (a DE-9IM topological
        /// relationship or a within-distance test), already normalized to a boolean in the dialect's
        /// grammar (SQL Server compares the resulting bit to 1; Oracle compares the RELATE mask against
        /// the string FALSE). The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; a
        /// dialect that cannot express a particular predicate (Oracle <c>Crosses</c>) throws the same
        /// code for that operation.
        /// </summary>
        /// <param name="request">The predicate together with its two operand expressions, distance and tolerance.</param>
        public virtual string GeometryPredicate(in GeoPredicateRequest request)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        /// <summary>
        /// Shared renderer for the OGC <c>ST_*</c> free-function grammar used by PostGIS, MySQL and
        /// SpatiaLite. The spatial-capable OGC dialects delegate <see cref="GeometryFunction"/> here.
        /// </summary>
        /// <param name="request">The operation and its operands.</param>
        protected static string RenderOgcGeometryFunction(in GeoFunctionRequest request)
        {
            switch (request.Op)
            {
                case SqlGeoFunctionId.FromWkb: return $"ST_GeomFromWKB({request.Parameter}, {request.Srid})";
                case SqlGeoFunctionId.AsBinary: return $"ST_AsBinary({request.A})";
                case SqlGeoFunctionId.Distance: return $"ST_Distance({request.A}, {request.B})";
                case SqlGeoFunctionId.Area: return $"ST_Area({request.A})";
                case SqlGeoFunctionId.Length: return $"ST_Length({request.A})";
                case SqlGeoFunctionId.Srid: return $"ST_SRID({request.A})";
                case SqlGeoFunctionId.GeometryType: return $"ST_GeometryType({request.A})";
                case SqlGeoFunctionId.IsEmpty: return $"ST_IsEmpty({request.A})";
                case SqlGeoFunctionId.X: return $"ST_X({request.A})";
                case SqlGeoFunctionId.Y: return $"ST_Y({request.A})";
                case SqlGeoFunctionId.Envelope: return $"ST_Envelope({request.A})";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>
        /// Shared renderer for the OGC <c>ST_*</c> predicate grammar (PostGIS, MySQL, SpatiaLite). OGC
        /// predicates already return a boolean. <paramref name="nativeDWithin"/> selects
        /// <c>ST_DWithin</c> (PostGIS) versus a portable <c>ST_Distance(...) &lt;= d</c> (MySQL,
        /// SpatiaLite) for the within-distance test.
        /// </summary>
        /// <param name="request">The predicate and its operands.</param>
        /// <param name="nativeDWithin">Whether the dialect has a native within-distance function.</param>
        protected static string RenderOgcGeometryPredicate(in GeoPredicateRequest request, bool nativeDWithin)
        {
            switch (request.Op)
            {
                case SqlGeoPredicateId.Intersects: return $"ST_Intersects({request.A}, {request.B})";
                case SqlGeoPredicateId.Disjoint: return $"ST_Disjoint({request.A}, {request.B})";
                case SqlGeoPredicateId.Equals: return $"ST_Equals({request.A}, {request.B})";
                case SqlGeoPredicateId.Touches: return $"ST_Touches({request.A}, {request.B})";
                case SqlGeoPredicateId.Within: return $"ST_Within({request.A}, {request.B})";
                case SqlGeoPredicateId.Contains: return $"ST_Contains({request.A}, {request.B})";
                case SqlGeoPredicateId.Overlaps: return $"ST_Overlaps({request.A}, {request.B})";
                case SqlGeoPredicateId.Crosses: return $"ST_Crosses({request.A}, {request.B})";
                case SqlGeoPredicateId.DWithin:
                    return nativeDWithin
                        ? $"ST_DWithin({request.A}, {request.B}, {Metadata.GeometryDdlHelper.Number(request.Distance)})"
                        : $"(ST_Distance({request.A}, {request.B}) <= {Metadata.GeometryDdlHelper.Number(request.Distance)})";
                default: throw new EfSqlException(EfExceptionCode.FeatureNotSupported);
            }
        }

        /// <summary>
        /// Renders an expression that extracts a single primitive value at the given JSON path from
        /// a JSON column, cast to the specified type. Used both to build a JSON value index and to
        /// query a JSON value, so the two always agree.
        ///
        /// <paramref name="forDdl"/> is `true` when the expression is emitted inside DDL that the
        /// dialect wraps in a quoted block (Oracle `EXECUTE IMMEDIATE '...'`), in which case the
        /// path's single quotes must be doubled.
        ///
        /// The default throws <see cref="EfExceptionCode.FeatureNotSupported"/>; only the dialects
        /// with <see cref="SupportsJson"/> override it.
        /// </summary>
        /// <param name="column">The JSON column reference (already qualified/aliased as needed).</param>
        /// <param name="path">The JSON path, for example <c>"$.age"</c>.</param>
        /// <param name="type">The primitive type of the value at the path.</param>
        /// <param name="forDdl">Whether the expression is emitted inside a quoted DDL block.</param>
        public virtual string JsonExtract(string column, string path, DbType type, bool forDdl)
            => throw new EfSqlException(EfExceptionCode.FeatureNotSupported);

        private static readonly Regex gJsonPathRegex = new Regex(@"\A\$(\.[A-Za-z_]\w*|\[\d+\])*\z",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        /// <summary>
        /// Checks that a JSON path is safe to embed into a SQL string literal.
        ///
        /// The path must start with `$`, followed by any number of `.name` steps (a name is
        /// a letter or an underscore followed by letters, digits or underscores) and `[N]` array
        /// index steps, for example `$.address.zip` or `$.children[0]`. Otherwise
        /// `ArgumentException` is thrown.
        /// </summary>
        /// <param name="path">The JSON path.</param>
        protected internal static void ValidateJsonPath(string path)
        {
            if (path == null || !gJsonPathRegex.IsMatch(path))
                throw new ArgumentException("The JSON path is not supported or may contain a SQL injection", nameof(path));
        }

        /// <summary>
        /// Encodes a CLR value into the form that <see cref="JsonExtract"/> yields for the same
        /// <paramref name="type"/> on this dialect, so a `WHERE extract = @value` comparison matches.
        ///
        /// The default is identity (numbers and strings compare directly). Dialects override it for the
        /// types whose JSON representation differs from the natural bound form: a JSON boolean
        /// (SQLite `1`/`0`, PostgreSQL `boolean`, Oracle `'true'`/`'false'`) and a `DateTime` (stored
        /// and extracted as an ISO-8601 string). It is the single place that knows the extraction
        /// convention, shared by the manual and the LINQ query surfaces.
        /// </summary>
        /// <param name="type">The declared value type of the JSON path.</param>
        /// <param name="value">The CLR value being compared, or <c>null</c>.</param>
        public virtual object JsonEncodeValue(DbType type, object value)
        {
            if (value == null)
                return null;
            // DateTime is stored/extracted as the ISO-8601 string System.Text.Json produces (uniform
            // across the JSON dialects), so it compares and sorts as that exact text.
            if ((type == DbType.DateTime || type == DbType.DateTime2 || type == DbType.Date) && value is DateTime dt)
                return System.Text.Json.JsonSerializer.Serialize(dt).Trim('"');
            return value;
        }

        /// <summary>
        /// Decodes a value read back from a <see cref="JsonExtract"/> expression into the CLR value of
        /// the declared <paramref name="type"/> - the inverse of <see cref="JsonEncodeValue"/>. Used
        /// when a projected JSON value is materialized. The default is identity.
        /// </summary>
        /// <param name="type">The declared value type of the JSON path.</param>
        /// <param name="value">The value read from the database, or <c>null</c>.</param>
        public virtual object JsonDecodeValue(DbType type, object value)
        {
            if (value == null || value is DBNull)
                return null;
            if ((type == DbType.DateTime || type == DbType.DateTime2 || type == DbType.Date) && value is string s)
                return System.Text.Json.JsonSerializer.Deserialize<DateTime>("\"" + s + "\"");
            return value;
        }

        /// <summary>
        /// Flag indicating whether the queries must be terminated with semicolon.
        /// </summary>
        public virtual bool TerminateWithSemicolon
        {
            get { return true; }
        }

        /// <summary>
        /// The transaction support modes.
        /// </summary>
        public enum TransactionSupport
        {
            /// <summary>
            /// Transactions aren't supported
            /// </summary>
            None,
            /// <summary>
            /// Only plain (one at a time) transactions are supported.
            /// </summary>
            Plain,
            /// <summary>
            /// Nested transactions are supported.
            /// </summary>
            Nested,
        }

        /// <summary>
        /// The flag indicating whether the transactions are supported.
        /// </summary>
        public virtual TransactionSupport SupportsTransactions => TransactionSupport.Nested;

        /// <summary>
        /// Whether the engine allows a `DELETE`/`UPDATE` whose sub-query reads the **same** table
        /// being modified (a self-reference). `true` on most engines (PostgreSQL, Oracle, SQL Server,
        /// SQLite); MySQL/MariaDB reject it (error 1093), so there such an operation must be rewritten
        /// as materialize-the-ids-then-`IN`. This is a general limitation of the caller's own
        /// statements too, not only of framework-generated cascades.
        /// </summary>
        public virtual bool SelfReferenceInDeleteAllowed => true;

        /// <summary>
        /// The paging support modes.
        /// </summary>
        public enum PagingSupport
        {
            /// <summary>
            /// Paging is not supported.
            ///
            /// Take and Skip parameters of select query will be ignored.
            /// </summary>
            None,
            /// <summary>
            /// DB has native support for paging.
            /// </summary>
            Native,
            /// <summary>
            /// DB has means to emulate paging.
            /// </summary>
            Emulated,
        }

        /// <summary>
        /// The flag indicating whether paging is supported.
        /// </summary>
        public virtual PagingSupport SupportsPaging => PagingSupport.Native;

        /// <summary>
        /// The block of the code to use before the block of the SQL statements.
        /// </summary>
        public virtual string PreBlock => "";

        /// <summary>
        /// The block of the code to use after the block of the SQL statements.
        /// </summary>
        public virtual string PostBlock => "";

        /// <summary>
        /// The block of code to use before each SQL statement.
        /// </summary>
        public virtual string PreQueryInBlock => "";

        /// <summary>
        /// The block of code to use after each SQL statement.
        /// </summary>
        public virtual string PostQueryInBlock => "";

        /// <summary>
        /// The terminator that separates SQL statements combined into a single command
        /// (see <see cref="QueryBuilder.MultiSqlQueryBuilder"/>).
        /// </summary>
        public virtual string StatementTerminator => ";";

        /// <summary>
        /// The prefix of the parameter name inside the query.
        /// </summary>
        public virtual string ParameterInQueryPrefix => "@";

        /// <summary>
        /// The prefix of the parameter when pass to ADO.NET query object.
        /// </summary>
        public virtual string ParameterPrefix => "@";

        /// <summary>
        /// The keyword used to set table alias in `SELECT` queries.
        /// </summary>
        public virtual string TableAliasInSelect => "AS";

        /// <summary>
        /// The flag indicating whether dialect requires to list all column that aren't aggregated in `GROUP BY` clause.
        /// </summary>
        public virtual bool AllNonAggregatesInGroupBy => false;

        /// <summary>
        /// The flag indicating that right outer join is supported.
        /// </summary>
        public virtual bool RightJoinSupported => true;

        /// <summary>
        /// The flag indicating that full outer join is supported.
        /// </summary>
        public virtual bool OuterJoinSupported => true;

        /// <summary>
        /// The flag indicating that the drop column is supported.
        /// </summary>
        public virtual bool DropColumnSupported => true;

        /// <summary>
        /// The flag indicating that modify column is supported.
        /// </summary>
        public virtual bool ModifyColumnSupported => true;

        /// <summary>
        /// The flag indicating that functions may be used in the indexes.
        /// </summary>
        public virtual bool SupportFunctionsInIndexes => false;

        /// <summary>
        /// The flag indicating that indexes are created for foreign key automatically.
        /// </summary>
        public virtual bool IndexForFKCreatedAutomatically => false;

        /// <summary>
        /// Returns the name of the type.
        /// </summary>
        /// <param name="type"></param>
        /// <param name="size"></param>
        /// <param name="precision"></param>
        /// <param name="autoincrement"></param>
        /// <returns></returns>
        public abstract string TypeName(DbType type, int size, int precision, bool autoincrement);

        /// <summary>
        /// The modes how dialect returns auto-assigned primary keys in the `INSERT` statements.
        /// </summary>
        public enum AutoincrementReturnStyle
        {
            /// <summary>
            /// As output parameter.
            /// </summary>
            Parameter,
            /// <summary>
            /// In the first resultset.
            /// </summary>
            FirstResultset,
            /// <summary>
            /// In the second resultset.
            /// </summary>
            SecondResultset,
        }

        /// <summary>
        /// The flag indicating how autoincrement is returned.
        /// </summary>
        public virtual AutoincrementReturnStyle AutoincrementReturnedAs => AutoincrementReturnStyle.FirstResultset;

        /// <summary>
        /// Converts the logical operation to SQL code.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        public virtual string GetLogOp(LogOp op)
        {
            if (op == LogOp.And)
                return " AND ";
            if (op == LogOp.Or)
                return " OR ";
            if (op == LogOp.Not)
                return " NOT (";
            if (op == (LogOp.Not | LogOp.Or))
                return " OR NOT (";
            if (op == (LogOp.Not | LogOp.And))
                return " AND NOT (";
            throw new EfSqlException(EfExceptionCode.UnknownOperator);
        }

        /// <summary>
        /// Closes the logical opertion in SQL code.
        /// </summary>
        /// <param name="op"></param>
        /// <returns></returns>
        public virtual string CloseLogOp(LogOp op)
        {
            if ((op & LogOp.Not) == LogOp.Not)
                return ")";
            return "";
        }

        /// <summary>
        /// Gets comparison operation in SQL code.
        /// </summary>
        /// <param name="op"></param>
        /// <param name="leftSide"></param>
        /// <param name="rightSide"></param>
        /// <returns></returns>
        public virtual string GetOp(CmpOp op, string leftSide, string rightSide)
        {
            switch (op)
            {
                case CmpOp.Eq:
                    return $"{leftSide} = {rightSide}";

                case CmpOp.Neq:
                    return $"{leftSide} <> {rightSide}";

                case CmpOp.Gt:
                    return $"{leftSide} > {rightSide}";

                case CmpOp.Ge:
                    return $"{leftSide} >= {rightSide}";

                case CmpOp.Le:
                    return $"{leftSide} <= {rightSide}";

                case CmpOp.Ls:
                    return $"{leftSide} < {rightSide}";

                case CmpOp.Exists:
                    if (rightSide.StartsWith("("))
                        return $"EXISTS {rightSide}";
                    else
                        return $"EXISTS ({rightSide})";

                case CmpOp.NotExists:
                    if (rightSide.StartsWith("("))
                        return $"NOT EXISTS {rightSide}";
                    else
                        return $"NOT EXISTS ({rightSide})";

                case CmpOp.Like:
                    return $"{leftSide} LIKE {rightSide}";

                case CmpOp.In:
                    if (rightSide.StartsWith("("))
                        return $"{leftSide} IN {rightSide}";
                    else
                        return $"{leftSide} IN ({rightSide})";

                case CmpOp.NotIn:
                    if (rightSide.StartsWith("("))
                        return $"{leftSide} NOT IN {rightSide}";
                    else
                        return $"{leftSide} NOT IN ({rightSide})";

                case CmpOp.IsNull:
                    return $"{leftSide} IS NULL";

                case CmpOp.NotNull:
                    return $"{leftSide} IS NOT NULL";

                default:
                    throw new EfSqlException(EfExceptionCode.UnknownOperator);
            }
        }

        /// <summary>
        /// Gets aggregate function in SQL code.
        /// </summary>
        /// <param name="aggregate"></param>
        /// <param name="argument"></param>
        /// <returns></returns>
        public virtual string GetAggFn(AggFn aggregate, string argument)
        {
            switch (aggregate)
            {
                case AggFn.Avg:
                    return $"AVG({argument})";

                case AggFn.Sum:
                    return $"SUM({argument})";

                case AggFn.Max:
                    return $"MAX({argument})";

                case AggFn.Min:
                    return $"MIN({argument})";

                case AggFn.Count:
                    if (string.IsNullOrEmpty(argument))
                        return "COUNT(*)";
                    else
                        return $"COUNT(DISTINCT {argument})";

                case AggFn.None:
                    return argument;

                default:
                    throw new EfSqlException(EfExceptionCode.UnknownOperator);
            }
        }

        private static readonly Dictionary<Type, DbType> gBaseTypeMap = new Dictionary<Type, DbType>
        {
            [typeof(bool)] = DbType.Boolean,
            [typeof(byte)] = DbType.Byte,
            [typeof(short)] = DbType.Int16,
            [typeof(int)] = DbType.Int32,
            [typeof(long)] = DbType.Int64,
            [typeof(float)] = DbType.Single,
            [typeof(double)] = DbType.Double,
            [typeof(decimal)] = DbType.Decimal,
            [typeof(DateTime)] = DbType.DateTime,
            [typeof(TimeSpan)] = DbType.Time,
            [typeof(Guid)] = DbType.Guid,
            [typeof(string)] = DbType.String,
            [typeof(byte[])] = DbType.Binary,
            [typeof(object)] = DbType.Object,
        };

        private static readonly Func<object, object> gCharAsString = v => new string((char)v, 1);

        /// <summary>
        /// The value converter that sends a boolean as the integer 1 or 0.
        /// </summary>
        protected static readonly Func<object, object> BoolAsInt = v => (bool)v ? 1 : 0;

        /// <summary>
        /// The value converter that sends a boolean as the string "1" or "0".
        /// </summary>
        protected static readonly Func<object, object> BoolAsString = v => (bool)v ? "1" : "0";

        /// <summary>
        /// The value converter that sends a GUID as its string in the D format.
        /// </summary>
        protected static readonly Func<object, object> GuidAsString = v => ((Guid)v).ToString("D");

        /// <summary>
        /// Maps a run-time type to the DB type of the parameter and to the conversion of its value.
        /// </summary>
        /// <remarks>
        /// This is the one type map of the dialect: both [c]TypeToDb[/c] and [c]ToDbValue[/c] use it, so a parameter
        /// gets the same DB type whether it is bound with a value or as a null. To change how a type is sent to the
        /// database, override this method and call the base method for the types the dialect keeps as they are.
        ///
        /// The type is never nullable and never an enumeration: a nullable type is mapped as its underlying type and an
        /// enumeration as an integer. The converter gets a non-null value of the type and returns the value to send,
        /// which may be DBNull; a null converter sends the value as it is.
        /// </remarks>
        /// <param name="type">The run-time type.</param>
        /// <param name="dbtype">The DB type of the parameter.</param>
        /// <param name="converter">The conversion of the value, or null if the value is sent as it is.</param>
        /// <returns>True if the type is supported.</returns>
        protected virtual bool MapType(Type type, out DbType dbtype, out Func<object, object> converter)
        {
            converter = null;
            if (type == typeof(char))
            {
                dbtype = DbType.String;
                converter = gCharAsString;
                return true;
            }
            if (gBaseTypeMap.TryGetValue(type, out dbtype))
                return true;
            dbtype = DbType.Object;
            return false;
        }

        // The type the map is looked up by: nullable types as their underlying type, enumerations as integers.
        private static Type MappedType(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type.IsEnum ? typeof(int) : type;
        }

        /// <summary>
        /// Converts run-time type to DB type.
        /// </summary>
        /// <remarks>
        /// The type is looked up in the same map that [c]ToDbValue[/c] uses (see [c]MapType[/c]).
        /// </remarks>
        /// <param name="type"></param>
        /// <param name="dbtype"></param>
        /// <returns></returns>
        public virtual bool TypeToDb(Type type, out DbType dbtype)
            => MapType(MappedType(type), out dbtype, out _);

        /// <summary>
        /// Converts the value of the type specified to DB-supported value.
        /// </summary>
        /// <remarks>
        /// The type is looked up in the same map that [c]TypeToDb[/c] uses (see [c]MapType[/c]). A null or DBNull value
        /// becomes DBNull with the DB type of the type specified. For the type object, the type of the value is used.
        /// </remarks>
        /// <param name="value"></param>
        /// <param name="type"></param>
        /// <param name="dbtype"></param>
        public virtual void ToDbValue(ref object value, Type type, out DbType dbtype)
        {
            bool isNull = value == null || value is DBNull;
            if (type == typeof(object) && !isNull)
                type = value.GetType();

            Type mappedType = MappedType(type);
            if (!MapType(mappedType, out dbtype, out var converter))
                throw new EfSqlException(EfExceptionCode.TypeIsUnsupported, mappedType.FullName);

            if (isNull)
            {
                value = DBNull.Value;
                return;
            }

            if (mappedType != type && value.GetType() != mappedType)
                value = Convert.ChangeType(value, mappedType, CultureInfo.InvariantCulture);

            if (converter != null)
                value = converter(value);
        }

        /// <summary>
        /// Translates DB value to the expected value of the specified run-time type.
        /// </summary>
        /// <param name="value"></param>
        /// <param name="type"></param>
        /// <returns></returns>
        public virtual object TranslateValue(object value, Type type)
            => TypeConverter.Convert(value, type, CultureInfo.InvariantCulture);

        /// <summary>
        /// Gets SQL function in SQL code.
        /// </summary>
        /// <param name="function"></param>
        /// <param name="args"></param>
        /// <returns></returns>
        public virtual string GetSqlFunction(SqlFunctionId function, string[] args)
        {
            switch (function)
            {
                case SqlFunctionId.Avg:
                    return $"AVG({args[0]})";

                case SqlFunctionId.Sum:
                    return $"SUM({args[0]})";

                case SqlFunctionId.Min:
                    return $"MIN({args[0]})";

                case SqlFunctionId.Max:
                    return $"MAX({args[0]})";

                case SqlFunctionId.Count:
                    if (args == null || args.Length < 1 || args[0] == null)
                        return "COUNT(*)";
                    else
                        return $"COUNT({args[0]})";

                case SqlFunctionId.Like:
                    return $"{args[0]} LIKE {args[1]}";

                case SqlFunctionId.ToString:
                    return $"TOSTRING({args[0]})";

                case SqlFunctionId.ToInteger:
                    return $"TOINT({args[0]})";

                case SqlFunctionId.ToDouble:
                    return $"TOREAL({args[0]})";

                case SqlFunctionId.ToDate:
                    return $"TODATE({args[0]})";

                case SqlFunctionId.ToTimestamp:
                    return $"TODATETIME({args[0]})";

                case SqlFunctionId.Abs:
                    return $"ABS({args[0]})";

                case SqlFunctionId.Round:
                    if (args.Length == 1)
                        return $"ROUND({args[0]}, 0)";
                    else
                        return $"ROUND({args[0]}, {args[1]})";

                case SqlFunctionId.Year:
                    return $"YEAR({args[0]})";

                case SqlFunctionId.Month:
                    return $"MONTH({args[0]})";

                case SqlFunctionId.Day:
                    return $"DAY({args[0]})";

                case SqlFunctionId.Hour:
                    return $"HOUR({args[0]})";

                case SqlFunctionId.Minute:
                    return $"MINUTE({args[0]})";

                case SqlFunctionId.Second:
                    return $"SECOND({args[0]})";

                case SqlFunctionId.Trim:
                    return $"TRIM({args[0]})";

                case SqlFunctionId.TrimLeft:
                    return $"LTRIM({args[0]})";

                case SqlFunctionId.TrimRight:
                    return $"RTRIM({args[0]})";

                case SqlFunctionId.Upper:
                    return $"UPPER({args[0]})";

                case SqlFunctionId.Lower:
                    return $"LOWER({args[0]})";

                case SqlFunctionId.Length:
                    return $"LENGTH({args[0]})";

                case SqlFunctionId.Left:
                    return $"LEFT({args[0]}, {args[1]})";

                case SqlFunctionId.Concat:
                    {
                        StringBuilder builder = new StringBuilder();
                        foreach (string arg in args)
                        {
                            if (builder.Length > 0)
                                builder.Append(" || ");
                            builder.Append(arg);
                        }

                        return builder.ToString();
                    }
            }
            return null;
        }

        /// <summary>
        /// Formats constant in SQL
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public virtual string FormatValue(object value)
        {
            if (value is null)
                return "NULL";
            if (value is short sw)
                return (sw).ToString(CultureInfo.InvariantCulture);
            if (value is int iv)
                return (iv).ToString(CultureInfo.InvariantCulture);
            if (value is long lv)
                return (lv).ToString(CultureInfo.InvariantCulture);
            if (value is float flt)
                return (flt).ToString(CultureInfo.InvariantCulture);
            if (value is double dblV)
                return (dblV).ToString(CultureInfo.InvariantCulture);
            if (value is decimal dcV)
                return (dcV).ToString(CultureInfo.InvariantCulture);
            if (value is string s)
            {
                if (s.Contains("\r") || s.Contains("\n") || s.Contains("'"))
                    throw new ArgumentException("Illegal string content", nameof(value));
                return $"'{s}'";
            }
            throw new ArgumentException("Unsupported type", nameof(value));
        }

        /// <summary>
        /// Minimum date supported in date datatype.
        /// </summary>
        public virtual DateTime? MinDate { get; } = null;
        /// <summary>
        /// Maximum date supported in date datatype.
        /// </summary>
        public virtual DateTime? MaxDate { get; } = null;
        /// <summary>
        /// Minimum date supported in timestamp datatype.
        /// </summary>
        public virtual DateTime? MinTimestamp { get; } = null;
        /// <summary>
        /// Maximum date supported in timestamp datatype.
        /// </summary>
        public virtual DateTime? MaxTimestamp { get; } = null;
        /// <summary>
        /// The flag indicating whether the database compares string case sensitive by default.
        /// </summary>
        public virtual bool CaseSensitiveStringComparison => true;

        public virtual double MaxNumericValue => Double.MaxValue;

        /// <summary>
        /// Returns builder for group of parameters.
        /// </summary>
        /// <returns></returns>
        public virtual ParameterGroupQueryBuilder GetParameterGroupBuilder()
        {
            return new ParameterGroupQueryBuilder(this);
        }

        [DocgenIgnore]
        public virtual bool SelectRequiresLimitWhenOffsetIsSet => false;

        /// <summary>
        /// The flag indicating whether hierarchal queries are supported.
        /// </summary>
        public virtual bool HierarchicalQuerySupported => true;

        // ---- query model (CLAUDE/QUERY_MODEL) -------------------------------------------------------------

        private QueryModel.SqlGenerator mGenerator;

        // The generator of this dialect: one per specifics instance, created on first use. It is stateless, so a
        // race on the first use creates an extra instance at worst.
        internal QueryModel.SqlGenerator Generator => mGenerator ?? (mGenerator = CreateGenerator());

        // The dialect's generator; the standard one unless a driver overrides it.
        internal virtual QueryModel.SqlGenerator CreateGenerator() => new QueryModel.SqlGenerator(this);

        // Whether a condition may stand where a value is expected (SELECT a > b) and a bool value where a condition
        // is expected (WHERE flag). Off by default: the general form (CASE WHEN ... and value = @true) is correct
        // everywhere (Phase 0, spike B); a dialect switches it on only when a test proves the short form.
        internal virtual bool BooleanIsValue => false;
    }

    [ExcludeFromCodeCoverage]
    internal class Sql92LanguageSpecifics : SqlDbLanguageSpecifics
    {
        public override string TypeName(DbType type, int size, int precision, bool autoincrement)
        {
            switch (type)
            {
                case DbType.Int32:
                    return "INTEGER";
                case DbType.Int64:
                    return "NUMERIC(19, 0)";
                case DbType.Single:
                case DbType.Double:
                case DbType.Decimal:
                    return $"NUMERIC({size}, {precision})";
                case DbType.Boolean:
                    return "VARCHAR(1)";
                case DbType.String:
                    return $"VARCHAR({size})";
                case DbType.Binary:
                    if (size > 0)
                        return $"BLOB({size})";
                    else
                        return "BLOB";
                case DbType.Date:
                    return "DATE";
                case DbType.DateTime:
                    return "TIMESTAMP";
                case DbType.Guid:
                    return "VARCHAR(40)";
                default:
                    throw new ArgumentException($"Type {type} is not supported in SQL92", nameof(type));
            }
        }

        protected override bool MapType(Type type, out DbType dbtype, out Func<object, object> converter)
        {
            if (type == typeof(bool))
            {
                dbtype = DbType.String;
                converter = BoolAsString;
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
                string t = (string)TranslateValue(value, typeof(string));
                return t != "0";
            }
            else if (type == typeof(bool?))
            {
                if (value == null)
                    return (bool?)null;
                string t = (string)TranslateValue(value, typeof(string));
                return (bool?)(t != "0");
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

        public override bool HierarchicalQuerySupported => false;
    }

    /// <summary>
    /// The SQL function identifier.
    /// </summary>
    public enum SqlFunctionId
    {
        ToString,
        ToDate,
        ToTimestamp,
        ToInteger,
        ToDouble,
        Like,
        Sum,
        Avg,
        Min,
        Max,
        Count,
        Abs,
        Trim,
        TrimLeft,
        TrimRight,
        Upper,
        Lower,
        Concat,
        Year,
        Month,
        Day,
        Hour,
        Minute,
        Second,
        Round,
        Left,
        Length,
        /// <summary>
        /// The database server's current date/time (UTC), rendered in the dialect's own `DateTime`
        /// representation so it round-trips through a `DateTime` column. Takes no arguments. Each
        /// dialect renders its own expression; there is no portable default, so
        /// <see cref="SqlDbLanguageSpecifics.GetSqlFunction"/> returns `null` for it on a dialect
        /// that does not implement it.
        /// </summary>
        Now,
        /// <summary>
        /// The database server's current time as integer Unix (Linux) epoch seconds - seconds since
        /// 1970-01-01 UTC. Takes no arguments. Useful as a monotonic, arithmetic-friendly clock when
        /// a real timestamp type is unavailable or inconvenient (for example the instance-lock lease).
        /// Each dialect renders its own expression; <see cref="SqlDbLanguageSpecifics.GetSqlFunction"/>
        /// returns `null` for it on a dialect that does not implement it.
        /// </summary>
        LinuxSeconds,
    }

    /// <summary>
    /// A geometry value or scalar function (WKB construction and output, measurement, accessors).
    /// Kept separate from <see cref="SqlFunctionId"/> and from <see cref="SqlGeoPredicateId"/> so the
    /// scalar-value and boolean-predicate geometry surfaces stay independent.
    /// </summary>
    public enum SqlGeoFunctionId
    {
        /// <summary>Construct a geometry from a bound WKB parameter and an SRID.</summary>
        FromWkb,
        /// <summary>Output a geometry as portable WKB (<c>byte[]</c>).</summary>
        AsBinary,
        /// <summary>The distance between two geometries.</summary>
        Distance,
        /// <summary>The area of a geometry.</summary>
        Area,
        /// <summary>The length or perimeter of a geometry.</summary>
        Length,
        /// <summary>The SRID of a geometry.</summary>
        Srid,
        /// <summary>The OGC geometry type of a geometry.</summary>
        GeometryType,
        /// <summary>Whether a geometry is empty.</summary>
        IsEmpty,
        /// <summary>The X ordinate of a point.</summary>
        X,
        /// <summary>The Y ordinate of a point.</summary>
        Y,
        /// <summary>The bounding envelope of a geometry.</summary>
        Envelope,
    }

    /// <summary>
    /// A geometry predicate: a DE-9IM topological relationship or a within-distance test.
    /// </summary>
    /// <remarks>
    /// Kept separate from <see cref="SqlGeoFunctionId"/> so predicates and value functions remain distinct concerns.
    /// </remarks>
    public enum SqlGeoPredicateId
    {
        /// <summary>The two geometries share any portion of space.</summary>
        Intersects,
        /// <summary>The two geometries share no portion of space.</summary>
        Disjoint,
        /// <summary>The two geometries are spatially equal.</summary>
        Equals,
        /// <summary>The two geometries touch at a boundary but do not overlap.</summary>
        Touches,
        /// <summary>The first geometry lies within the second.</summary>
        Within,
        /// <summary>The first geometry contains the second.</summary>
        Contains,
        /// <summary>The two geometries overlap.</summary>
        Overlaps,
        /// <summary>The two geometries cross. Not supported on Oracle (Locator).</summary>
        Crosses,
        /// <summary>The two geometries are within a given distance of each other.</summary>
        DWithin,
    }

    /// <summary>
    /// The form a geometry column takes when added to a resultset or used as a server-side operand.
    /// </summary>
    /// <remarks>
    /// Selects between a portable WKB <c>byte[]</c> and the engine's native geometry value.
    /// </remarks>
    public enum GeometryValueForm
    {
        /// <summary>
        /// The geometry is wrapped in the dialect's WKB output function so a portable WKB byte[] is returned.
        /// </summary>
        /// <remarks>
        /// (<c>ST_AsBinary</c> and its per-driver equivalents.) This is the only form that can be read back
        /// on the client through the engine-agnostic WKB decode; use it whenever the value travels to the client.
        /// </remarks>
        Wkb,
        /// <summary>
        /// The raw native geometry is selected as-is, with no output wrapping.
        /// </summary>
        /// <remarks>
        /// This form is meant to be consumed on the server - for example a subquery feeding a geometry
        /// predicate operand - because every provider returns a different native value (SpatiaLite stores a
        /// modified WKB BLOB, MySQL prefixes the SRID, SQL Server and Oracle return provider objects), so it
        /// is <b>not</b> portably readable through the engine-agnostic WKB decode. A driver-aware client can
        /// still read the raw value and interpret it for the specific provider.
        /// </remarks>
        Native,
    }

    /// <summary>
    /// A geometry value/scalar operation together with the operands the dialect renderer needs.
    /// Consumed by <see cref="SqlDbLanguageSpecifics.GeometryFunction"/>.
    /// </summary>
    public readonly struct GeoFunctionRequest
    {
        /// <summary>Initializes the request.</summary>
        /// <param name="op">The operation to render.</param>
        /// <param name="a">The primary geometry expression.</param>
        /// <param name="b">The second geometry expression (measurement only).</param>
        /// <param name="parameter">The bound WKB parameter placeholder (construction only).</param>
        /// <param name="srid">The SRID applied by construction.</param>
        /// <param name="tolerance">The tolerance for dialects that require one (Oracle).</param>
        public GeoFunctionRequest(SqlGeoFunctionId op, string a = null, string b = null, string parameter = null, int srid = 0, double tolerance = 0)
        {
            Op = op;
            A = a;
            B = b;
            Parameter = parameter;
            Srid = srid;
            Tolerance = tolerance;
        }

        /// <summary>The operation to render.</summary>
        public SqlGeoFunctionId Op { get; }
        /// <summary>The primary geometry expression (output, measurement and accessors).</summary>
        public string A { get; }
        /// <summary>The second geometry expression (measurement only, for example distance between two geometries).</summary>
        public string B { get; }
        /// <summary>The bound WKB parameter placeholder for the construction operation.</summary>
        public string Parameter { get; }
        /// <summary>The SRID applied by the construction operation.</summary>
        public int Srid { get; }
        /// <summary>The tolerance used by dialects that require one (Oracle measurement).</summary>
        public double Tolerance { get; }
    }

    /// <summary>
    /// A geometry predicate together with the two operands, distance and tolerance the dialect renderer needs.
    /// </summary>
    /// <remarks>
    /// Consumed by <see cref="SqlDbLanguageSpecifics.GeometryPredicate"/>.
    /// </remarks>
    public readonly struct GeoPredicateRequest
    {
        /// <summary>Initializes the request.</summary>
        /// <param name="op">The predicate to render.</param>
        /// <param name="a">The first geometry expression.</param>
        /// <param name="b">The second geometry expression.</param>
        /// <param name="distance">The distance bound for the within-distance predicate.</param>
        /// <param name="tolerance">The tolerance for dialects that require one (Oracle).</param>
        public GeoPredicateRequest(SqlGeoPredicateId op, string a, string b, double distance = 0, double tolerance = 0)
        {
            Op = op;
            A = a;
            B = b;
            Distance = distance;
            Tolerance = tolerance;
        }

        /// <summary>The predicate to render.</summary>
        public SqlGeoPredicateId Op { get; }
        /// <summary>The first geometry expression.</summary>
        public string A { get; }
        /// <summary>The second geometry expression.</summary>
        public string B { get; }
        /// <summary>The distance bound for the within-distance predicate.</summary>
        public double Distance { get; }
        /// <summary>The tolerance used by dialects that require one (Oracle).</summary>
        public double Tolerance { get; }
    }
}
