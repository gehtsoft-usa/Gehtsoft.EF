using System;
using AwesomeAssertions;
using Gehtsoft.EF.Entities;
using Xunit;

namespace Gehtsoft.EF.Test.Entity.Tools
{
    /// <summary>
    /// Entities that reference each other by foreign keys cannot be ordered for create/drop. Ordering
    /// them used to recurse until the stack overflowed (which kills the whole process); it now throws.
    /// </summary>
    public class EntityFinderCycleTest
    {
        private const string Scope = "entity_finder_cycle";

        [Entity(Scope = Scope, Table = "efc_a")]
        public class CycleA
        {
            [AutoId]
            public int Id { get; set; }

            [ForeignKey]
            public CycleB B { get; set; }
        }

        [Entity(Scope = Scope, Table = "efc_b")]
        public class CycleB
        {
            [AutoId]
            public int Id { get; set; }

            [ForeignKey]
            public CycleA A { get; set; }
        }

        [Fact]
        public void ArrangeEntities_CyclicForeignKeys_Throws()
        {
            var types = EntityFinder.FindEntities(new[] { typeof(EntityFinderCycleTest).Assembly }, Scope, false);
            types.Should().HaveCount(2);

            Action act = () => EntityFinder.ArrageEntities(types);

            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*cyclic dependency*")
                .Which.Message.Should().Contain(nameof(CycleA)).And.Contain(nameof(CycleB));
        }
    }
}
