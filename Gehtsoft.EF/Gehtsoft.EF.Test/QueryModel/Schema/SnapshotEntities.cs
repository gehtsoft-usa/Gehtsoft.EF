using System;
using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;

namespace Gehtsoft.EF.Test.QueryModel.Schema
{
    /// <summary>
    /// The entities of the schema snapshot (CLAUDE/QUERY_MODEL/PHASE_0, step 4): every DDL feature once.
    /// </summary>
    /// <remarks>
    /// Three scopes, because not every engine supports everything: <see cref="Core"/> on every engine,
    /// <see cref="Json"/> where the dialect supports JSON, <see cref="Geo"/> where it supports geometry.
    /// </remarks>
    internal static class SnapshotScopes
    {
        public const string Core = "qm_snapshot";
        public const string Json = "qm_snapshot_json";
        public const string Geo = "qm_snapshot_geo";
    }

    [Entity(Scope = SnapshotScopes.Core, Table = "qms_dict")]
    public class QmsDict
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Unique = true)]
        public string Code { get; set; }

        [EntityProperty(Size = 64, Nullable = true, Sorted = true)]
        public string Name { get; set; }
    }

    public class QmsMainMetadata : ICompositeIndexMetadata
    {
        public IEnumerable<CompositeIndex> Indexes
        {
            get
            {
                yield return new CompositeIndex("qms_cmp")
                {
                    nameof(QmsMain.IntValue),
                    { nameof(QmsMain.Created), SortDir.Desc },
                };
                // a function in an index is not supported by SQL Server and MySQL: excluded there
                var functional = new CompositeIndex("qms_fn")
                {
                    ExcludeFor = new[] { UniversalSqlDbFactory.MSSQL, UniversalSqlDbFactory.MYSQL },
                };
                functional.Add(SqlFunctionId.Upper, nameof(QmsMain.Text));
                functional.Add(nameof(QmsMain.IntValue), SortDir.Desc);
                yield return functional;
            }
        }
    }

    [Entity(Scope = SnapshotScopes.Core, Table = "qms_main", Metadata = typeof(QmsMainMetadata))]
    public class QmsMain
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey]
        public QmsDict Dict { get; set; }

        [EntityProperty(ForeignKey = true, Nullable = true)]
        public QmsDict OptionalDict { get; set; }

        [EntityProperty(DefaultValue = true)]
        public bool Flag { get; set; }

        [EntityProperty(DefaultValue = 5)]
        public int IntValue { get; set; }

        [EntityProperty]
        public long LongValue { get; set; }

        [EntityProperty(DbType = System.Data.DbType.Double, DefaultValue = 1.5)]
        public double RealValue { get; set; }

        [EntityProperty(Size = 18, Precision = 4)]
        public decimal Money { get; set; }

        [EntityProperty]
        public DateTime Created { get; set; }

        [EntityProperty(Nullable = true)]
        public DateTime? OptionalDate { get; set; }

        [EntityProperty(Size = 32, DefaultValue = "abc")]
        public string Text { get; set; }

        [EntityProperty(Nullable = true)]
        public Guid Guid { get; set; }

        [EntityProperty(Nullable = true)]
        public byte[] Payload { get; set; }
    }

    [Entity(Scope = SnapshotScopes.Core, Table = "qms_dyn")]
    [DynamicProperties]
    public class QmsDyn : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    public class QmsViewMetadata : IViewCreationMetadata
    {
        public SelectQueryBuilder GetSelectQuery(SqlDbConnection connection)
        {
            TableDescriptor dict = AllEntities.Get<QmsDict>().TableDescriptor;
            SelectQueryBuilder builder = connection.GetSelectQueryBuilder(dict);
            builder.AddToResultset(dict[nameof(QmsDict.Code)], nameof(QmsView.Code));
            builder.AddToResultset(dict[nameof(QmsDict.Name)], nameof(QmsView.Name));
            return builder;
        }
    }

    [Entity(Scope = SnapshotScopes.Core, View = true, Metadata = typeof(QmsViewMetadata), Table = "qms_view")]
    public class QmsView
    {
        [EntityProperty(Size = 32)]
        public string Code { get; set; }

        [EntityProperty(Size = 64, Nullable = true)]
        public string Name { get; set; }
    }

    public class QmsJsonPayload
    {
        public int Age { get; set; }
        public string City { get; set; }
    }

    [Entity(Scope = SnapshotScopes.Json, Table = "qms_json")]
    public class QmsJson
    {
        [EntityProperty(Field = "id", AutoId = true)]
        public int Id { get; set; }

        [JsonEntityProperty(Field = "data", Nullable = true)]
        [JsonIndex("$.age", System.Data.DbType.Int32)]
        public QmsJsonPayload Data { get; set; }
    }

    [Entity(Scope = SnapshotScopes.Geo, Table = "qms_geo")]
    public class QmsGeo
    {
        [EntityProperty(Field = "id", AutoId = true)]
        public int Id { get; set; }

        [GeometryEntityProperty(Field = "shape", Subtype = GeometrySubtype.Point)]
        [SpatialIndex(-180, -90, 180, 90)]
        public byte[] Shape { get; set; }
    }
}
