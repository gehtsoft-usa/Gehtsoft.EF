using System;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityGenericAccessor;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Xunit;
using FieldInfo = System.Reflection.FieldInfo;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// The library-wide objects are created once, when their type is initialized, and are never replaced. They used to be
    /// created on the first use with no synchronization, so two threads could each create one and the settings made on
    /// one of them (a resiliency policy, an entity discoverer) were lost. A race cannot be reproduced reliably, so the
    /// test checks how the fields are declared.
    /// </summary>
    public class GlobalStateTest
    {
        private static FieldInfo StaticField(Type type, string name)
            => type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);

        private static FieldInfo InstanceField(Type type, string name)
            => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);

        [Theory]
        [InlineData(typeof(AllEntities), "gEntities")]
        [InlineData(typeof(ColumnReferences), "gInst")]
        [InlineData(typeof(SqlInjectionProtectionPolicy), "mInstance")]
        [InlineData(typeof(ResiliencyPolicyDictionary), "mInstance")]
        public void Singleton_IsCreatedOnceAndNeverReplaced(Type type, string fieldName)
        {
            var field = StaticField(type, fieldName);
            field.Should().NotBeNull();
            field.IsInitOnly.Should().BeTrue();
            field.GetValue(null).Should().NotBeNull();
        }

        [Theory]
        [InlineData(typeof(GenericEntityAccessorFilter))]
        [InlineData(typeof(GenericEntityAccessorUpdateRecord))]
        public void FieldCache_IsSafeForConcurrentUse(Type type)
        {
            var field = StaticField(type, "mCache");
            field.Should().NotBeNull();
            field.IsInitOnly.Should().BeTrue();
            field.FieldType.GetGenericTypeDefinition().Should().Be(typeof(System.Collections.Concurrent.ConcurrentDictionary<,>));
        }

        [Fact]
        public void ResiliencyPolicyDictionary_PolicyMap_IsCreatedWithTheObject()
        {
            var field = InstanceField(typeof(ResiliencyPolicyDictionary), "mConnectionResiliencyPolicies");
            field.Should().NotBeNull();
            field.IsInitOnly.Should().BeTrue();
        }
    }
}
