using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;

namespace Gehtsoft.EF.Benchmark
{
    /// <summary>
    /// Five typical queries on Northwind, measured twice: Build (from creating the query to the final
    /// command text, with the placeholder resolution the query does when it runs; no database round trip)
    /// and Execute (end to end on an in-memory SQLite database).
    /// </summary>
    [MemoryDiagnoser]
    public class QueryBenchmarks
    {
        private const int OrderId = 10250;
        private const string Country = "Germany";

        private SqlDbConnection mConnection;
        private QueryableEntityProvider mProvider;

        [GlobalSetup]
        public void Setup()
        {
            mConnection = SqliteDbConnectionFactory.CreateMemory();
            new Snapshot().Create(mConnection, 200);
            mProvider = new QueryableEntityProvider(new ExistingConnectionFactory(mConnection));
        }

        [GlobalCleanup]
        public void Cleanup() => mConnection?.Dispose();

        // The text the query sends: the builder text with the name placeholders resolved, as SqlDbQuery does.
        private static string Text(EntityQuery query)
        {
            query.PrepareQuery();
            return new QueryNameResolver().Resolve(query.Query.CommandText);
        }

        private SelectEntitiesQuery SelectById() => mConnection.GetSelectOneEntityQuery<Order>(OrderId);

        private SelectEntitiesQuery SelectJoinWhere()
        {
            var query = mConnection.GetSelectEntitiesQuery<OrderDetail>();
            query.Where.Property($"{nameof(OrderDetail.Order)}.{nameof(Order.ShipCountry)}").Eq(Country);
            query.Where.Property(nameof(OrderDetail.Quantity)).Gt(10.0);
            query.AddOrderBy($"{nameof(OrderDetail.Order)}.{nameof(Order.OrderDate)}");
            return query;
        }

        private SelectEntitiesQueryBase SelectTreeAggregate()
        {
            var query = mConnection.GetSelectEntitiesQueryBase<OrderDetail>();
            query.AddEntity(typeof(Order));
            query.AddToResultset(typeof(Order), nameof(Order.ShipCountry));
            query.AddToResultset(AggFn.Sum, nameof(OrderDetail.Quantity));
            query.AddGroupBy(typeof(Order), nameof(Order.ShipCountry));
            return query;
        }

        private MultiUpdateEntityQuery UpdateByCondition()
        {
            var query = mConnection.GetMultiUpdateEntityQuery<Product>();
            query.AddUpdateColumn(nameof(Product.UnitsOnOrder), 5.0);
            query.Where.Property(nameof(Product.UnitPrice)).Gt(20.0);
            return query;
        }

        // The projection into an anonymous type is written at each use: the provider expects the bare
        // "new { ... }" as the body of Select.
        private IQueryable<Order> LinqFilter()
        {
            string country = Country;
            double freight = 10.0;
            return mProvider.Entities<Order>()
                .Where(o => o.ShipCountry == country && o.Freight > freight)
                .OrderBy(o => o.OrderDate);
        }

        [Benchmark, BenchmarkCategory("Build")]
        public string Build_SelectById()
        {
            using var query = SelectById();
            return Text(query);
        }

        [Benchmark, BenchmarkCategory("Build")]
        public string Build_SelectJoinWhere()
        {
            using var query = SelectJoinWhere();
            return Text(query);
        }

        [Benchmark, BenchmarkCategory("Build")]
        public string Build_SelectTreeAggregate()
        {
            using var query = SelectTreeAggregate();
            return Text(query);
        }

        [Benchmark, BenchmarkCategory("Build")]
        public string Build_UpdateByCondition()
        {
            using var query = UpdateByCondition();
            return Text(query);
        }

        [Benchmark, BenchmarkCategory("Build")]
        public string Build_LinqProjection()
        {
            var linq = LinqFilter().Select(o => new { o.OrderID, o.ShipCity, o.Freight });
            using var compiled = mProvider.CompileToQuery(mConnection, linq.Expression);
            return Text(compiled.Query);
        }

        [Benchmark, BenchmarkCategory("Execute")]
        public object Execute_SelectById()
        {
            using var query = SelectById();
            return query.ReadOne<Order>();
        }

        [Benchmark, BenchmarkCategory("Execute")]
        public int Execute_SelectJoinWhere()
        {
            using var query = SelectJoinWhere();
            return query.ReadAll<OrderDetail>().Count;
        }

        [Benchmark, BenchmarkCategory("Execute")]
        public int Execute_SelectTreeAggregate()
        {
            using var query = SelectTreeAggregate();
            query.Execute();
            int rows = 0;
            while (query.ReadNext())
                rows++;
            return rows;
        }

        [Benchmark, BenchmarkCategory("Execute")]
        public int Execute_UpdateByCondition()
        {
            using var query = UpdateByCondition();
            return query.Execute();
        }

        [Benchmark, BenchmarkCategory("Execute")]
        public int Execute_LinqProjection() => LinqFilter().Select(o => new { o.OrderID, o.ShipCity, o.Freight }).ToList().Count;
    }
}
