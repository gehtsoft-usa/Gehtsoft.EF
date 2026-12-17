using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Test.QueryModel.Spike
{
    // Throw-away entities of the Phase 0 spikes (CLAUDE/QUERY_MODEL/PHASE_0, step 7). Deleted with the spikes.

    [Entity(Scope = "qm_spike", Table = "qmsp_item")]
    public class SpikeItem
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }

        [EntityProperty]
        public int Qty { get; set; }

        [EntityProperty]
        public double Price { get; set; }

        [EntityProperty]
        public bool Flag { get; set; }
    }

    [Entity(Scope = "qm_spike", Table = "qmsp_tag")]
    public class SpikeTag
    {
        [AutoId]
        public int Id { get; set; }

        [ForeignKey]
        public SpikeItem Item { get; set; }

        [EntityProperty(Size = 32)]
        public string Tag { get; set; }
    }
}
