using System;
using System.Data;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Entities.Geometry;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>A kind of an item, stored as its number.</summary>
    public enum QmlKind
    {
        First = 1,
        Second = 2,
    }

    /// <summary>
    /// A category of items, the target of a join, for the Phase 6 tests (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md).
    /// </summary>
    [Entity(Scope = "qm_linq", Table = "qml_category")]
    public class QmlCategory
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }

    /// <summary>
    /// An item with a column of every kind LINQ translates.
    /// </summary>
    [Entity(Scope = "qm_linq", Table = "qml_item")]
    public class QmlItem
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey(Nullable = true)]
        public QmlCategory Category { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        [EntityProperty]
        public int Amount { get; set; }

        [EntityProperty]
        public double Price { get; set; }

        [EntityProperty]
        public bool Active { get; set; }

        [EntityProperty]
        public DateTime Created { get; set; }

        [EntityProperty(Nullable = true)]
        public int? Score { get; set; }

        [EntityProperty(DbType = DbType.Int32)]
        public QmlKind Kind { get; set; }
    }

    /// <summary>
    /// An owner of dynamic properties.
    /// </summary>
    [Entity(Scope = "qm_linq", Table = "qml_owner")]
    [DynamicProperties]
    public class QmlOwner : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    /// <summary>
    /// An entity that references the owner, to select owners by a subquery.
    /// </summary>
    [Entity(Scope = "qm_linq", Table = "qml_tag")]
    public class QmlTag
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey]
        public QmlOwner Owner { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Title { get; set; }
    }

    /// <summary>The JSON value of <see cref="QmlJson"/>.</summary>
    public class QmlProfile
    {
        public int Age { get; set; }
        public bool Active { get; set; }
        public DateTime Since { get; set; }
        public int[] Scores { get; set; }
    }

    /// <summary>
    /// An entity with a JSON property (text only: not created in a database).
    /// </summary>
    [Entity(Scope = "qm_linq_text", Table = "qml_json")]
    public class QmlJson
    {
        [AutoId]
        public int Id { get; set; }

        [JsonEntityProperty(Nullable = true)]
        public QmlProfile Profile { get; set; }
    }

    /// <summary>
    /// An entity with a geometry property (text only: not created in a database).
    /// </summary>
    [Entity(Scope = "qm_linq_text", Table = "qml_geo")]
    public class QmlGeo
    {
        [AutoId]
        public int Id { get; set; }

        [GeometryEntityProperty(Subtype = GeometrySubtype.Geometry, Srid = 4326, Nullable = true)]
        public byte[] Shape { get; set; }
    }
}
