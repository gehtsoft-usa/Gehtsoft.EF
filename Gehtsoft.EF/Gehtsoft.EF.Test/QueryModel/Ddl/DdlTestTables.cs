using System;
using System.Collections.Generic;
using System.Data;
using System.Text.RegularExpressions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>
    /// The tables the Phase 3 DDL tests render: every column shape the DDL generators treat differently. Each call
    /// makes new descriptors (ALTER sets <c>column.Table</c>).
    /// </summary>
    internal static partial class DdlTestTables
    {
        private sealed class IndexList : ICompositeIndexMetadata
        {
            private readonly CompositeIndex[] mIndexes;

            public IndexList(params CompositeIndex[] indexes)
            {
                mIndexes = indexes;
            }

            public IEnumerable<CompositeIndex> Indexes => mIndexes;
        }

        /// <summary>
        /// A dictionary: an autoincrement key, a unique not-null string, defaults, a sorted date. A bool default only
        /// where the dialect formats one (the standard <c>FormatValue</c> does not).
        /// </summary>
        public static TableDescriptor Dictionary(bool boolDefault = true)
        {
            return new TableDescriptor("ddl_dict", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true },
                new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String, Size = 32, Unique = true },
                new TableDescriptor.ColumnInfo { Name = "code", DbType = DbType.Int32, Nullable = true, DefaultValue = 5 },
                new TableDescriptor.ColumnInfo { Name = "label", DbType = DbType.String, Size = 16, DefaultValue = "abc" },
                new TableDescriptor.ColumnInfo { Name = "flag", DbType = DbType.Boolean, DefaultValue = boolDefault ? (object)true : null },
                new TableDescriptor.ColumnInfo { Name = "created", DbType = DbType.Date, Nullable = true, Sorted = true },
            });
        }

        /// <summary>
        /// A table that references the dictionary and itself, with a sorted column and composite indexes (two
        /// columns with a direction, a function, one excluded for <paramref name="excludedFor"/>).
        /// </summary>
        public static TableDescriptor MainTable(TableDescriptor dictionary, string excludedFor = "nothing", bool functionIndex = false)
        {
            var table = new TableDescriptor("ddl_main", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true },
                new TableDescriptor.ColumnInfo { Name = "dict", DbType = DbType.Int32, Nullable = true, ForeignTable = dictionary },
                new TableDescriptor.ColumnInfo { Name = "title", DbType = DbType.String, Size = 64, Sorted = true },
                new TableDescriptor.ColumnInfo { Name = "amount", DbType = DbType.Decimal, Size = 18, Precision = 2 },
                new TableDescriptor.ColumnInfo { Name = "ratio", DbType = DbType.Double, Nullable = true },
                new TableDescriptor.ColumnInfo { Name = "big", DbType = DbType.Int64, Nullable = true },
                new TableDescriptor.ColumnInfo { Name = "moment", DbType = DbType.DateTime, Nullable = true },
                new TableDescriptor.ColumnInfo { Name = "uid", DbType = DbType.Guid, Nullable = true },
                new TableDescriptor.ColumnInfo { Name = "blob", DbType = DbType.Binary, Nullable = true },
            });
            var parent = new TableDescriptor.ColumnInfo { Name = "parent", DbType = DbType.Int32, Nullable = true };
            table.Add(parent);
            parent.Table = table;
            parent.ForeignTable = table;

            var indexes = new List<CompositeIndex>
            {
                new CompositeIndex("byboth") { { "title", SortDir.Asc }, { "amount", SortDir.Desc } },
                new CompositeIndex("excluded") { "ratio" },
            };
            indexes[1].ExcludeFor = new[] { excludedFor };
            if (functionIndex)
                indexes.Add(new CompositeIndex("byupper") { { SqlFunctionId.Upper, "title" } });
            table.Metadata = new IndexList(indexes.ToArray());
            return table;
        }

        /// <summary>A table with a JSON column and two JSON indexes.</summary>
        public static TableDescriptor Json()
        {
            return new TableDescriptor("ddl_json", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
                new TableDescriptor.ColumnInfo
                {
                    Name = "data", DbType = DbType.String, Nullable = true,
                    Json = new JsonColumnMetadata(typeof(object), new[]
                    {
                        new JsonIndexDefinition("$.name", DbType.String, false, "data_name"),
                        new JsonIndexDefinition("$.age", DbType.Int32, false, "data_age"),
                    }),
                },
            });
        }

        public static SpatialIndexDefinition Box(string name) => new SpatialIndexDefinition(name, true, -180, -90, 180, 90, 0.005);

        public static SpatialIndexDefinition NoBox(string name) => new SpatialIndexDefinition(name, false, double.NaN, double.NaN, double.NaN, double.NaN, 0.005);

        public static TableDescriptor.ColumnInfo GeometryColumn(string name, bool nullable, params SpatialIndexDefinition[] indexes) =>
            new TableDescriptor.ColumnInfo
            {
                Name = name,
                DbType = DbType.Binary,
                Nullable = nullable,
                Geometry = new GeometryColumnMetadata(typeof(byte[]), 4326, GeometrySubtype.Point, false, false, nullable, indexes),
            };

        /// <summary>A table with a geometry column and a spatial index.</summary>
        public static TableDescriptor Geometry()
        {
            return new TableDescriptor("ddl_geo", new[]
            {
                new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true },
                GeometryColumn("shape", false, Box("shape_sidx")),
            });
        }

        /// <summary>Columns to add to <see cref="Main"/> by ALTER: plain with a default, sorted, a foreign key.</summary>
        public static TableDescriptor.ColumnInfo[] AddedColumns(TableDescriptor dictionary) => new[]
        {
            new TableDescriptor.ColumnInfo { Name = "extra", DbType = DbType.Int32, DefaultValue = 0 },
            new TableDescriptor.ColumnInfo { Name = "sorted_extra", DbType = DbType.String, Size = 32, Nullable = true, Sorted = true },
            new TableDescriptor.ColumnInfo { Name = "dict2", DbType = DbType.Int32, Nullable = true, ForeignTable = dictionary },
        };

        /// <summary>
        /// The text with whitespace collapsed, no whitespace around <c>;</c> and no trailing <c>;</c>: layout is
        /// allowed to differ (Phase 3 plan §2.1, item 1).
        /// </summary>
        public static string Normalize(string text)
        {
            if (text == null)
                return null;
            text = Whitespace().Replace(text, " ");
            text = AroundSemicolon().Replace(text, ";");
            text = AroundOpening().Replace(text, "(");
            text = BeforeClosing().Replace(text, ")");
            return text.Trim().TrimEnd(';');
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        [GeneratedRegex(@"\s*;\s*", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex AroundSemicolon();

        [GeneratedRegex(@"\s*\(\s*", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex AroundOpening();

        [GeneratedRegex(@"\s*\)", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex BeforeClosing();

        public static string[] Normalize(IEnumerable<string> texts)
        {
            var result = new List<string>();
            foreach (string text in texts)
                result.Add(Normalize(text));
            return result.ToArray();
        }
    }
}
