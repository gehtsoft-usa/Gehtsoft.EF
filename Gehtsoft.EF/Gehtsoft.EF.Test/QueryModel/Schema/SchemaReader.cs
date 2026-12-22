using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Test.QueryModel.Schema
{
    /// <summary>
    /// The physical shape of one table or view, as the database catalogue describes it.
    /// </summary>
    /// <remarks>
    /// Every entry is one catalogue row turned into text ("COLUMN=value|..."), so two snapshots compare as
    /// sets. Names the database generates itself are replaced by "&lt;generated&gt;".
    /// </remarks>
    public sealed class TableSnapshot
    {
        public string Kind { get; set; }
        public SortedSet<string> Columns { get; set; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> Constraints { get; set; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> Indexes { get; set; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> Other { get; set; } = new SortedSet<string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Reads the shape of tables from the catalogue of each engine (CLAUDE/QUERY_MODEL/PHASE_0, step 4).
    /// </summary>
    /// <remarks>
    /// <c>SqlDbConnection.Schema()</c> returns only column names, which is not enough to show that two ways of
    /// creating a table give the same table, so each engine has its own catalogue queries here. Table names are
    /// written into the queries, not bound: they come from entity descriptors and are checked to be plain
    /// identifiers.
    /// </remarks>
    internal static class SchemaReader
    {
        private const string Generated = "<generated>";
        private static readonly Regex gIdentifier = new Regex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
        private static readonly Regex gSpaces = new Regex(@"\s+", RegexOptions.CultureInvariant);

        public static TableSnapshot Read(SqlDbConnection connection, string driver, string table)
        {
            if (!gIdentifier.IsMatch(table))
                throw new ArgumentException($"Not a plain identifier: {table}", nameof(table));

            switch (driver)
            {
                case "sqlite":
                    return ReadSqlite(connection, table);
                case "npgsql":
                    return ReadPostgres(connection, table.ToLowerInvariant());
                case "mssql":
                    return ReadMssql(connection, table);
                case "mysql":
                    return ReadMysql(connection, table);
                case "oracle":
                    return ReadOracle(connection, table.ToUpperInvariant());
                default:
                    throw new ArgumentException($"Unknown driver {driver}", nameof(driver));
            }
        }

        // ---- helpers ------------------------------------------------------------------------------------

        private static List<Dictionary<string, string>> Rows(SqlDbConnection connection, string sql, Action<SqlDbQuery> prepare = null)
        {
            var rows = new List<Dictionary<string, string>>();
            using (SqlDbQuery query = connection.GetQuery(sql, true))
            {
                prepare?.Invoke(query);
                query.ExecuteReader();
                while (query.ReadNext())
                {
                    var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < query.FieldCount; i++)
                        row[query.Field(i).Name] = query.IsNull(i) ? "null" : Text(query.GetValue(i));
                    rows.Add(row);
                }
            }
            return rows;
        }

        private static string Text(object value)
        {
            string text = value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : value?.ToString();
            return gSpaces.Replace(text ?? "", " ").Trim();
        }

        private static string Line(Dictionary<string, string> row, params string[] columns)
        {
            var text = new StringBuilder();
            foreach (string column in columns)
            {
                if (text.Length > 0)
                    text.Append('|');
                row.TryGetValue(column, out string value);
                text.Append(column.ToUpperInvariant()).Append('=').Append(value ?? "absent");
            }
            return text.ToString();
        }

        private static void AddAll(SortedSet<string> set, IEnumerable<Dictionary<string, string>> rows, Func<Dictionary<string, string>, string> line)
        {
            foreach (var row in rows)
                set.Add(line(row));
        }

        private static void Rename(Dictionary<string, string> row, string column, Regex generated)
        {
            if (row.TryGetValue(column, out string name) && generated.IsMatch(name))
                row[column] = Generated;
        }

        private static bool Exists(SqlDbConnection connection, string sql) => Rows(connection, sql).Count > 0;

        // ---- SQLite --------------------------------------------------------------------------------------

        private static readonly Regex gSqliteGenerated = new Regex("^sqlite_autoindex_", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static TableSnapshot ReadSqlite(SqlDbConnection connection, string table)
        {
            var master = Rows(connection, $"SELECT type, name FROM sqlite_master WHERE lower(name) = lower('{table}') AND type IN ('table', 'view')");
            if (master.Count == 0)
                return null;
            var snapshot = new TableSnapshot { Kind = master[0]["type"] };

            AddAll(snapshot.Columns, Rows(connection, $"PRAGMA table_info('{table}')"),
                r => Line(r, "name", "type", "notnull", "dflt_value", "pk"));
            AddAll(snapshot.Constraints, Rows(connection, $"PRAGMA foreign_key_list('{table}')"),
                r => "FK|" + Line(r, "from", "table", "to", "on_update", "on_delete"));

            foreach (var index in Rows(connection, $"PRAGMA index_list('{table}')"))
            {
                string name = index["name"];
                var columns = Rows(connection, $"PRAGMA index_xinfo('{name}')")
                    .Where(c => c["key"] == "1")
                    .Select(c => (c["name"] == "null" ? "<expr>" : c["name"]) + (c["desc"] == "1" ? " DESC" : ""));
                string expression = "";
                if (index["origin"] == "c")
                {
                    var sql = Rows(connection, $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{name}'");
                    expression = sql.Count > 0 ? sql[0]["sql"].Replace(" ", "").ToUpperInvariant() : "";
                }
                Rename(index, "name", gSqliteGenerated);
                snapshot.Indexes.Add(Line(index, "name", "unique", "origin", "partial") + "|COLUMNS=" + string.Join(",", columns) + "|SQL=" + expression);
            }

            if (Exists(connection, "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'geometry_columns'"))
                AddAll(snapshot.Other, Rows(connection, $"SELECT f_geometry_column, geometry_type, coord_dimension, srid, spatial_index_enabled FROM geometry_columns WHERE lower(f_table_name) = lower('{table}')"),
                    r => "GEOMETRY|" + Line(r, "f_geometry_column", "geometry_type", "coord_dimension", "srid", "spatial_index_enabled"));
            return snapshot;
        }

        // ---- PostgreSQL ----------------------------------------------------------------------------------

        private static TableSnapshot ReadPostgres(SqlDbConnection connection, string table)
        {
            var kind = Rows(connection, $"SELECT table_type FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = '{table}'");
            if (kind.Count == 0)
                return null;
            var snapshot = new TableSnapshot { Kind = kind[0]["table_type"] };

            AddAll(snapshot.Columns, Rows(connection,
                $"SELECT column_name, data_type, udt_name, character_maximum_length, numeric_precision, numeric_scale, is_nullable, column_default " +
                $"FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = '{table}'"),
                r => Line(r, "column_name", "data_type", "udt_name", "character_maximum_length", "numeric_precision", "numeric_scale", "is_nullable", "column_default"));

            AddAll(snapshot.Constraints, Rows(connection,
                "SELECT tc.constraint_type, tc.constraint_name, kcu.column_name, ccu.table_name AS ref_table, ccu.column_name AS ref_column " +
                "FROM information_schema.table_constraints tc " +
                "JOIN information_schema.key_column_usage kcu ON tc.constraint_name = kcu.constraint_name AND tc.table_schema = kcu.table_schema " +
                "LEFT JOIN information_schema.constraint_column_usage ccu ON tc.constraint_type = 'FOREIGN KEY' AND tc.constraint_name = ccu.constraint_name AND tc.table_schema = ccu.table_schema " +
                $"WHERE tc.table_schema = current_schema() AND tc.table_name = '{table}' AND tc.constraint_type IN ('PRIMARY KEY', 'UNIQUE', 'FOREIGN KEY')"),
                r => Line(r, "constraint_type", "constraint_name", "column_name", "ref_table", "ref_column"));

            AddAll(snapshot.Indexes, Rows(connection, $"SELECT indexname, indexdef FROM pg_indexes WHERE schemaname = current_schema() AND tablename = '{table}'"),
                r => Line(r, "indexname", "indexdef"));

            if (Exists(connection, "SELECT 1 FROM information_schema.tables WHERE table_name = 'geometry_columns'"))
                AddAll(snapshot.Other, Rows(connection, $"SELECT f_geometry_column, type, srid, coord_dimension FROM geometry_columns WHERE f_table_schema = current_schema() AND f_table_name = '{table}'"),
                    r => "GEOMETRY|" + Line(r, "f_geometry_column", "type", "srid", "coord_dimension"));
            return snapshot;
        }

        // ---- SQL Server ----------------------------------------------------------------------------------

        private static readonly Regex gMssqlGenerated = new Regex("^(PK|UQ|FK|DF)__", RegexOptions.CultureInvariant);

        private static TableSnapshot ReadMssql(SqlDbConnection connection, string table)
        {
            var kind = Rows(connection, $"SELECT TABLE_TYPE FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = SCHEMA_NAME() AND TABLE_NAME = '{table}'");
            if (kind.Count == 0)
                return null;
            var snapshot = new TableSnapshot { Kind = kind[0]["TABLE_TYPE"] };

            AddAll(snapshot.Columns, Rows(connection,
                "SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, IS_NULLABLE, COLUMN_DEFAULT, " +
                "COLUMNPROPERTY(OBJECT_ID(TABLE_SCHEMA + '.' + TABLE_NAME), COLUMN_NAME, 'IsIdentity') AS IS_IDENTITY " +
                $"FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = SCHEMA_NAME() AND TABLE_NAME = '{table}'"),
                r => Line(r, "COLUMN_NAME", "DATA_TYPE", "CHARACTER_MAXIMUM_LENGTH", "NUMERIC_PRECISION", "NUMERIC_SCALE", "IS_NULLABLE", "COLUMN_DEFAULT", "IS_IDENTITY"));

            AddAll(snapshot.Constraints, Rows(connection,
                "SELECT tc.CONSTRAINT_TYPE, tc.CONSTRAINT_NAME, kcu.COLUMN_NAME, ref.TABLE_NAME AS REF_TABLE, ref.COLUMN_NAME AS REF_COLUMN " +
                "FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc " +
                "JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu ON tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME AND tc.TABLE_SCHEMA = kcu.TABLE_SCHEMA " +
                "LEFT JOIN INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc ON rc.CONSTRAINT_NAME = tc.CONSTRAINT_NAME AND rc.CONSTRAINT_SCHEMA = tc.TABLE_SCHEMA " +
                "LEFT JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE ref ON ref.CONSTRAINT_NAME = rc.UNIQUE_CONSTRAINT_NAME AND ref.TABLE_SCHEMA = rc.UNIQUE_CONSTRAINT_SCHEMA " +
                $"WHERE tc.TABLE_SCHEMA = SCHEMA_NAME() AND tc.TABLE_NAME = '{table}'"),
                r => { Rename(r, "CONSTRAINT_NAME", gMssqlGenerated); return Line(r, "CONSTRAINT_TYPE", "CONSTRAINT_NAME", "COLUMN_NAME", "REF_TABLE", "REF_COLUMN"); });

            AddAll(snapshot.Indexes, Rows(connection,
                "SELECT i.name AS INDEX_NAME, i.type_desc AS INDEX_TYPE, i.is_unique AS IS_UNIQUE, i.is_primary_key AS IS_PRIMARY, " +
                "c.name AS COLUMN_NAME, ic.key_ordinal AS KEY_ORDINAL, ic.is_descending_key AS IS_DESC " +
                "FROM sys.indexes i JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id " +
                "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
                $"WHERE i.object_id = OBJECT_ID(SCHEMA_NAME() + '.{table}')"),
                r => { Rename(r, "INDEX_NAME", gMssqlGenerated); return Line(r, "INDEX_NAME", "INDEX_TYPE", "IS_UNIQUE", "IS_PRIMARY", "COLUMN_NAME", "KEY_ORDINAL", "IS_DESC"); });

            AddAll(snapshot.Other, Rows(connection,
                "SELECT i.name AS INDEX_NAME, t.tessellation_scheme, t.bounding_box_xmin, t.bounding_box_ymin, t.bounding_box_xmax, t.bounding_box_ymax " +
                "FROM sys.spatial_index_tessellations t JOIN sys.indexes i ON i.object_id = t.object_id AND i.index_id = t.index_id " +
                $"WHERE t.object_id = OBJECT_ID(SCHEMA_NAME() + '.{table}')"),
                r => "SPATIAL|" + Line(r, "INDEX_NAME", "tessellation_scheme", "bounding_box_xmin", "bounding_box_ymin", "bounding_box_xmax", "bounding_box_ymax"));
            return snapshot;
        }

        // ---- MySQL and MariaDB ---------------------------------------------------------------------------

        private static TableSnapshot ReadMysql(SqlDbConnection connection, string table)
        {
            var kind = Rows(connection, $"SELECT TABLE_TYPE FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND lower(TABLE_NAME) = lower('{table}')");
            if (kind.Count == 0)
                return null;
            var snapshot = new TableSnapshot { Kind = kind[0]["TABLE_TYPE"] };

            AddAll(snapshot.Columns, Rows(connection,
                $"SELECT COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, EXTRA FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND lower(TABLE_NAME) = lower('{table}')"),
                r => Line(r, "COLUMN_NAME", "COLUMN_TYPE", "IS_NULLABLE", "COLUMN_DEFAULT", "EXTRA"));

            AddAll(snapshot.Constraints, Rows(connection,
                "SELECT CONSTRAINT_NAME, COLUMN_NAME, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME FROM information_schema.KEY_COLUMN_USAGE " +
                $"WHERE TABLE_SCHEMA = DATABASE() AND lower(TABLE_NAME) = lower('{table}')"),
                r => Line(r, "CONSTRAINT_NAME", "COLUMN_NAME", "REFERENCED_TABLE_NAME", "REFERENCED_COLUMN_NAME"));

            // SELECT *: MariaDB has no EXPRESSION column (MySQL 8 has); a missing column is written as "absent"
            AddAll(snapshot.Indexes, Rows(connection, $"SELECT * FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND lower(TABLE_NAME) = lower('{table}')"),
                r => Line(r, "INDEX_NAME", "NON_UNIQUE", "SEQ_IN_INDEX", "COLUMN_NAME", "COLLATION", "SUB_PART", "INDEX_TYPE", "EXPRESSION"));
            return snapshot;
        }

        // ---- Oracle --------------------------------------------------------------------------------------

        private static readonly Regex gOracleGenerated = new Regex("^SYS_", RegexOptions.CultureInvariant);
        private static readonly Regex gOracleHiddenColumn = new Regex(@"^SYS_NC\d+\$$", RegexOptions.CultureInvariant);

        private static TableSnapshot ReadOracle(SqlDbConnection connection, string table)
        {
            var kind = Rows(connection, $"SELECT 'TABLE' AS KIND FROM USER_TABLES WHERE TABLE_NAME = '{table}' UNION ALL SELECT 'VIEW' AS KIND FROM USER_VIEWS WHERE VIEW_NAME = '{table}'");
            if (kind.Count == 0)
                return null;
            var snapshot = new TableSnapshot { Kind = kind[0]["KIND"] };

            AddAll(snapshot.Columns, Rows(connection,
                $"SELECT COLUMN_NAME, DATA_TYPE, DATA_LENGTH, DATA_PRECISION, DATA_SCALE, NULLABLE, DATA_DEFAULT, IDENTITY_COLUMN FROM USER_TAB_COLUMNS WHERE TABLE_NAME = '{table}'", AskForLongData),
                r => Line(r, "COLUMN_NAME", "DATA_TYPE", "DATA_LENGTH", "DATA_PRECISION", "DATA_SCALE", "NULLABLE", "DATA_DEFAULT", "IDENTITY_COLUMN"));

            AddAll(snapshot.Constraints, Rows(connection,
                "SELECT c.CONSTRAINT_TYPE, c.CONSTRAINT_NAME, cc.COLUMN_NAME, r.TABLE_NAME AS REF_TABLE, rc.COLUMN_NAME AS REF_COLUMN " +
                "FROM USER_CONSTRAINTS c JOIN USER_CONS_COLUMNS cc ON c.CONSTRAINT_NAME = cc.CONSTRAINT_NAME " +
                "LEFT JOIN USER_CONSTRAINTS r ON c.R_CONSTRAINT_NAME = r.CONSTRAINT_NAME " +
                "LEFT JOIN USER_CONS_COLUMNS rc ON r.CONSTRAINT_NAME = rc.CONSTRAINT_NAME AND rc.POSITION = cc.POSITION " +
                $"WHERE c.TABLE_NAME = '{table}' AND c.CONSTRAINT_TYPE IN ('P', 'U', 'R')"),
                r => { Rename(r, "CONSTRAINT_NAME", gOracleGenerated); return Line(r, "CONSTRAINT_TYPE", "CONSTRAINT_NAME", "COLUMN_NAME", "REF_TABLE", "REF_COLUMN"); });

            AddAll(snapshot.Indexes, Rows(connection,
                "SELECT i.INDEX_NAME, i.INDEX_TYPE, i.UNIQUENESS, i.ITYP_NAME, ic.COLUMN_NAME, ic.COLUMN_POSITION, ic.DESCEND " +
                $"FROM USER_INDEXES i JOIN USER_IND_COLUMNS ic ON i.INDEX_NAME = ic.INDEX_NAME WHERE i.TABLE_NAME = '{table}'"),
                r =>
                {
                    Rename(r, "INDEX_NAME", gOracleGenerated);
                    Rename(r, "COLUMN_NAME", gOracleHiddenColumn);
                    return Line(r, "INDEX_NAME", "INDEX_TYPE", "UNIQUENESS", "ITYP_NAME", "COLUMN_NAME", "COLUMN_POSITION", "DESCEND");
                });

            // the expression of a function-based index, like a column default, is a LONG column, which the
            // provider returns only when the command asks for LONG data
            AddAll(snapshot.Indexes, Rows(connection,
                $"SELECT INDEX_NAME, COLUMN_POSITION, COLUMN_EXPRESSION FROM USER_IND_EXPRESSIONS WHERE TABLE_NAME = '{table}'", AskForLongData),
                r => { Rename(r, "INDEX_NAME", gOracleGenerated); return "EXPRESSION|" + Line(r, "INDEX_NAME", "COLUMN_POSITION", "COLUMN_EXPRESSION"); });

            AddAll(snapshot.Other, Rows(connection, $"SELECT SEQUENCE_NAME, INCREMENT_BY, MIN_VALUE FROM USER_SEQUENCES WHERE SEQUENCE_NAME LIKE '{table}\\_%' ESCAPE '\\'"),
                r => "SEQUENCE|" + Line(r, "SEQUENCE_NAME", "INCREMENT_BY", "MIN_VALUE"));

            if (Exists(connection, "SELECT 1 FROM ALL_VIEWS WHERE VIEW_NAME = 'USER_SDO_GEOM_METADATA'"))
                AddAll(snapshot.Other, Rows(connection, $"SELECT COLUMN_NAME, SRID FROM USER_SDO_GEOM_METADATA WHERE TABLE_NAME = '{table}'"),
                    r => "GEOMETRY|" + Line(r, "COLUMN_NAME", "SRID"));
            return snapshot;
        }

        private static void AskForLongData(SqlDbQuery query)
        {
            var property = query.Command.GetType().GetProperty("InitialLONGFetchSize");
            property?.SetValue(query.Command, -1);
        }
    }
}
