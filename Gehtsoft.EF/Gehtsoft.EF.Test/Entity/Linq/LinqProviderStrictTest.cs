using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Northwind;
using Gehtsoft.EF.Test.Northwind;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.Entity.Linq
{
    /// <summary>
    /// The LINQ provider gives the result LINQ defines, or throws NotSupportedException; it does not translate a query
    /// it does not support into a different one.
    /// </summary>
    [Collection(nameof(NorthwindFixture))]
    public class LinqProviderStrictTest
    {
        public static TheoryData<string> ConnectionNames(string flags = "") => SqlConnectionSources.SqlConnectionNames(flags, "");

        private readonly NorthwindFixture mFixture;

        public LinqProviderStrictTest(NorthwindFixture fixture)
        {
            mFixture = fixture;
        }

        private IQueryable<Product> Products(string connectionName) => mFixture.GetInstance(connectionName).GetCollectionOf<Product>();

        private IOrderedEnumerable<Product> SnapshotProducts => mFixture.Snapshot.Products.OrderBy(p => p.ProductID);

        // Order by

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void OrderBy_Expression_IsNotDropped(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID * -1).Take(5).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderBy(p => p.ProductID * -1).Take(5).Select(p => p.ProductID));
            Products(connectionName).OrderBy(p => new { Id = -p.ProductID }).Take(5).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderBy(p => -p.ProductID).Take(5).Select(p => p.ProductID));
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void OrderByDescending_AndThenBy(string connectionName)
        {
            Products(connectionName).OrderByDescending(p => p.ProductID).Take(5).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderByDescending(p => p.ProductID).Take(5).Select(p => p.ProductID));

            Products(connectionName).OrderByDescending(p => p.UnitPrice).ThenBy(p => p.ProductID).Take(20).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderByDescending(p => p.UnitPrice).ThenBy(p => p.ProductID).Take(20).Select(p => p.ProductID));

            Products(connectionName).OrderBy(p => p.UnitPrice).ThenByDescending(p => p.ProductID).Take(20).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderBy(p => p.UnitPrice).ThenByDescending(p => p.ProductID).Take(20).Select(p => p.ProductID));

            // a later OrderBy is the primary key, the earlier ordering breaks its ties
            Products(connectionName).OrderBy(p => p.ProductID).OrderByDescending(p => p.UnitPrice).Take(20).Select(p => p.ProductID).ToList()
                .Should().Equal(mFixture.Snapshot.Products.OrderBy(p => p.ProductID).OrderByDescending(p => p.UnitPrice).Take(20).Select(p => p.ProductID));
        }

        // Conditional expression and a counted condition in a group

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void CountWithPredicate_InGroup_CountsWithinTheGroup(string connectionName)
        {
            var details = mFixture.GetInstance(connectionName).GetCollectionOf<OrderDetail>();

            var rows = details.GroupBy(o => o.Order.OrderID)
                .Select(g => new { Id = g.Key, Big = g.Count(o => o.Quantity > 20), Members = g.Count(), Total = g.Sum(o => o.Quantity) })
                .ToList();

            rows.Count.Should().Be(mFixture.Snapshot.Orders.Count);
            foreach (var row in rows)
            {
                int id = (int)row.Id;
                var group = mFixture.Snapshot.OrderDetails.Where(o => o.Order.OrderID == id).ToList();
                ((int)row.Big).Should().Be(group.Count(o => o.Quantity > 20));
                ((int)row.Members).Should().Be(group.Count);
                ((double)row.Total).Should().BeApproximately(group.Sum(o => o.Quantity), 1e-6);
            }
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void Conditional_IsCaseWhen(string connectionName)
        {
            Products(connectionName).Count(p => (p.UnitPrice > 20 ? p.UnitsInStock : 0) > 10)
                .Should().Be(mFixture.Snapshot.Products.Count(p => (p.UnitPrice > 20 ? p.UnitsInStock : 0) > 10));

            Products(connectionName).OrderBy(p => p.UnitPrice > 30 ? 0 : 1).ThenBy(p => p.ProductID).Take(15).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.OrderBy(p => p.UnitPrice > 30 ? 0 : 1).ThenBy(p => p.ProductID).Take(15).Select(p => p.ProductID));

            // a condition on a captured value is decided before the query is sent
            bool byPrice = true;
            Products(connectionName).Count(p => (byPrice ? p.UnitPrice : p.UnitsInStock) > 30)
                .Should().Be(mFixture.Snapshot.Products.Count(p => p.UnitPrice > 30));
        }

        // A bool value as a condition

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void BoolColumn_AsCondition(string connectionName)
        {
            var snapshot = mFixture.Snapshot.Products;
            Products(connectionName).Count(p => p.Discontinued).Should().Be(snapshot.Count(p => p.Discontinued));
            Products(connectionName).Count(p => !p.Discontinued).Should().Be(snapshot.Count(p => !p.Discontinued));
            Products(connectionName).Count(p => p.Discontinued && p.UnitPrice > 10).Should().Be(snapshot.Count(p => p.Discontinued && p.UnitPrice > 10));
            Products(connectionName).Count(p => p.Discontinued | p.UnitPrice > 50).Should().Be(snapshot.Count(p => p.Discontinued | p.UnitPrice > 50));
            Products(connectionName).Count(p => (p.UnitPrice > 30 ? p.Discontinued : !p.Discontinued)).Should().Be(snapshot.Count(p => p.UnitPrice > 30 ? p.Discontinued : !p.Discontinued));
            Products(connectionName).OrderBy(p => p.Discontinued ? 0 : 1).ThenBy(p => p.ProductID).Take(10).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.OrderBy(p => p.Discontinued ? 0 : 1).ThenBy(p => p.ProductID).Take(10).Select(p => p.ProductID));

            bool all = true;
            Products(connectionName).Count(p => all).Should().Be(snapshot.Count);
            Products(connectionName).Count(p => !all).Should().Be(0);

            // a bool value in the projection stays a value
            Products(connectionName).OrderBy(p => p.ProductID).Select(p => p.Discontinued).ToList()
                .Should().Equal(SnapshotProducts.Select(p => p.Discontinued));
        }

        // Projection member names

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void ProjectionMembers_NamedLikeSqlKeywords(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Select(p => new { All = p.ProductID, Order = p.UnitPrice, Group = p.ProductName, Lines = p.UnitsInStock }).ToList()
                .Should().BeEquivalentTo(SnapshotProducts.Select(p => new { All = p.ProductID, Order = p.UnitPrice, Group = p.ProductName, Lines = p.UnitsInStock }), o => o.WithStrictOrdering());

            var details = mFixture.GetInstance(connectionName).GetCollectionOf<OrderDetail>();
            var rows = details.GroupBy(o => o.Order.OrderID).Select(g => new { Select = g.Key, All = g.Count() }).ToList();
            rows.Count.Should().Be(mFixture.Snapshot.Orders.Count);
            foreach (var row in rows)
                ((int)row.All).Should().Be(mFixture.Snapshot.OrderDetails.Count(o => o.Order.OrderID == (int)row.Select));
        }

        // Bitwise operations

        [Theory]
        [MemberData(nameof(ConnectionNames), "+sqlite")]
        public void BitwiseOperation_Throws(string connectionName)
        {
            var products = Products(connectionName);

            Action and = () => products.Where(p => (p.ProductID & 1) == 1).ToList();
            Action or = () => products.Where(p => (p.ProductID | 1) == 3).ToList();
            Action not = () => products.Where(p => ~p.ProductID == -2).ToList();

            and.Should().Throw<NotSupportedException>();
            or.Should().Throw<NotSupportedException>();
            not.Should().Throw<NotSupportedException>();
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void LogicalAndOr_OnBool_StillWork(string connectionName)
        {
            Products(connectionName).Count(p => p.UnitsInStock > 20 & p.UnitPrice > 10)
                .Should().Be(mFixture.Snapshot.Products.Count(p => p.UnitsInStock > 20 & p.UnitPrice > 10));
            Products(connectionName).Count(p => p.UnitsInStock > 100 | p.UnitPrice > 50)
                .Should().Be(mFixture.Snapshot.Products.Count(p => p.UnitsInStock > 100 | p.UnitPrice > 50));
            Products(connectionName).Count(p => !(p.UnitPrice > 10))
                .Should().Be(mFixture.Snapshot.Products.Count(p => !(p.UnitPrice > 10)));
        }

        // Skip and Take

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void TakeThenTake_TakesTheSmaller(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Take(10).Take(5).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.Take(10).Take(5).Select(p => p.ProductID));
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void SkipThenSkip_SkipsBoth(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Skip(2).Skip(3).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.Skip(2).Skip(3).Select(p => p.ProductID));
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void TakeThenSkip_SkipsWithinTheTaken(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Take(10).Skip(4).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.Take(10).Skip(4).Select(p => p.ProductID));
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void TakeNothing_ReturnsNothing(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Take(0).ToList().Should().BeEmpty();
            Products(connectionName).OrderBy(p => p.ProductID).Take(5).Skip(10).ToList().Should().BeEmpty();
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void SkipThenTake_AndFirst(string connectionName)
        {
            Products(connectionName).OrderBy(p => p.ProductID).Skip(2).Take(3).Select(p => p.ProductID).ToList()
                .Should().Equal(SnapshotProducts.Skip(2).Take(3).Select(p => p.ProductID));
            Products(connectionName).OrderBy(p => p.ProductID).Skip(4).First().ProductID
                .Should().Be(SnapshotProducts.Skip(4).First().ProductID);
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "+sqlite")]
        public void OperationAfterTake_Throws(string connectionName)
        {
            var products = Products(connectionName);

            Action count = () => products.OrderBy(p => p.ProductID).Take(5).Count();
            Action where = () => products.OrderBy(p => p.ProductID).Take(5).Where(p => p.UnitPrice > 10).ToList();
            Action orderBy = () => products.Take(5).OrderBy(p => p.ProductName).ToList();
            Action first = () => products.OrderBy(p => p.ProductID).Skip(5).First(p => p.UnitPrice > 10);
            Action max = () => products.OrderBy(p => p.ProductID).Take(5).Max(p => p.UnitPrice);

            count.Should().Throw<NotSupportedException>();
            where.Should().Throw<NotSupportedException>();
            orderBy.Should().Throw<NotSupportedException>();
            first.Should().Throw<NotSupportedException>();
            max.Should().Throw<NotSupportedException>();
        }
    }
}
