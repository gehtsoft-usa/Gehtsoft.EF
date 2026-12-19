using System;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// A kind of goods, the target of a reference, for the Phase 7 tests (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md).
    /// </summary>
    [Entity(Scope = "qm7", Table = "qm7_kind")]
    public class Qm7Kind
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32)]
        public string Title { get; set; }
    }

    /// <summary>Goods with an integer key: a string that may be null, a number, a flag and a date.</summary>
    [Entity(Scope = "qm7", Table = "qm7_good")]
    public class Qm7Good
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }

        [EntityProperty]
        public double Price { get; set; }

        [EntityProperty]
        public bool Active { get; set; }

        [EntityProperty]
        public DateTime Made { get; set; }

        [ForeignKey(Nullable = true)]
        public Qm7Kind Kind { get; set; }
    }

    /// <summary>A code with a string key.</summary>
    [Entity(Scope = "qm7", Table = "qm7_code")]
    public class Qm7Code
    {
        [PrimaryKey(Size = 8)]
        public string Code { get; set; }

        [EntityProperty(Size = 32)]
        public string Title { get; set; }
    }
}
