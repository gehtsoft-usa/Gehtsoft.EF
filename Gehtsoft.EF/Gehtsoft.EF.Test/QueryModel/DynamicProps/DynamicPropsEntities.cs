using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Test.QueryModel.DynamicProps
{
    /// <summary>
    /// An owner of dynamic properties for the Phase 5 tests (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md).
    /// </summary>
    [Entity(Scope = "qm_dprop", Table = "qmdp_owner")]
    [DynamicProperties]
    public class QmdpOwner : IDynamicPropertiesOwner
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        public DynamicPropertyBag DynamicProperties { get; private set; }
    }

    /// <summary>
    /// An entity that references the owner, to embed a select of owners as a subquery.
    /// </summary>
    [Entity(Scope = "qm_dprop", Table = "qmdp_item")]
    public class QmdpItem
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey]
        public QmdpOwner Owner { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Title { get; set; }
    }
}
