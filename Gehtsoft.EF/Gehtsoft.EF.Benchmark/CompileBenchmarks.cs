using System.Collections.Generic;
using System.Data;
using BenchmarkDotNet.Attributes;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;

namespace Gehtsoft.EF.Benchmark
{
    /// <summary>
    /// Phase 1 of the query-model rewrite: the generator alone. Hand-built models shaped like the five queries of
    /// <see cref="QueryBenchmarks"/> are compiled (rewrite, render, placeholder resolution as the query does it).
    /// No baseline before Phase 1; the numbers are the reference for Phase 2.
    /// </summary>
    [MemoryDiagnoser]
    public class CompileBenchmarks
    {
        private SqlGenerator mGenerator;
        private SqlStatement mById, mJoinWhere, mAggregate, mUpdate, mProjection;

        [GlobalSetup]
        public void Setup()
        {
            mGenerator = new SqliteDbLanguageSpecifics().Generator;
            mById = SelectById();
            mJoinWhere = SelectJoinWhere();
            mAggregate = SelectAggregate();
            mUpdate = UpdateByCondition();
            mProjection = Projection();
        }

        private static TableDescriptor Table<T>() => AllEntities.Get<T>().TableDescriptor;

        // The whole tree of an entity, as SelectEntitiesQuery reads it: the columns of every table and a join for
        // every foreign key (self-references are not followed).
        private static SqlSelect Tree(TableDescriptor root, out Dictionary<TableDescriptor, SqlTableSource> sources)
        {
            var map = new Dictionary<TableDescriptor, SqlTableSource>();
            var rootSource = new SqlTableSource(root);
            var select = new SqlSelect(rootSource);
            map[root] = rootSource;
            void Add(SqlTableSource source)
            {
                foreach (TableDescriptor.ColumnInfo column in source.Table)
                {
                    select.Columns.Add(new SqlResultColumn(SqlFactory.Column(source, column)));
                    if (column.ForeignKey && column.ForeignTable != source.Table)
                    {
                        var joined = new SqlTableSource(column.ForeignTable);
                        if (!map.ContainsKey(column.ForeignTable))
                            map[column.ForeignTable] = joined;
                        select.From.Add(new SqlFromItem(joined, column.Nullable ? TableJoinType.Left : TableJoinType.Inner,
                            SqlFactory.Eq(SqlFactory.Column(joined, column.ForeignTable.PrimaryKey), SqlFactory.Column(source, column))));
                        Add(joined);
                    }
                }
            }
            Add(rootSource);
            sources = map;
            return select;
        }

        private static SqlStatement SelectById()
        {
            TableDescriptor orders = Table<Order>();
            SqlSelect select = Tree(orders, out var sources);
            select.Where = SqlFactory.Eq(SqlFactory.Column(sources[orders], orders.PrimaryKey), SqlFactory.Value(10250, DbType.Int32));
            return select;
        }

        private static SqlStatement SelectJoinWhere()
        {
            TableDescriptor details = Table<OrderDetail>(), orders = Table<Order>();
            SqlSelect select = Tree(details, out var sources);
            select.Where = SqlFactory.And(
                SqlFactory.Eq(SqlFactory.Column(sources[orders], orders[nameof(Order.ShipCountry)]), SqlFactory.Value("Germany", DbType.String)),
                SqlFactory.Gt(SqlFactory.Column(sources[details], details[nameof(OrderDetail.Quantity)]), SqlFactory.Value(10.0, DbType.Double)));
            select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(sources[orders], orders[nameof(Order.OrderDate)])));
            return select;
        }

        private static SqlStatement SelectAggregate()
        {
            TableDescriptor details = Table<OrderDetail>(), orders = Table<Order>();
            var detail = new SqlTableSource(details);
            var order = new SqlTableSource(orders);
            var select = new SqlSelect(detail);
            select.From.Add(new SqlFromItem(order, TableJoinType.Inner,
                SqlFactory.Eq(SqlFactory.Column(order, orders.PrimaryKey), SqlFactory.Column(detail, details[nameof(OrderDetail.Order)]))));
            SqlExpr country = SqlFactory.Column(order, orders[nameof(Order.ShipCountry)]);
            select.Columns.Add(new SqlResultColumn(country));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(detail, details[nameof(OrderDetail.Quantity)])), "column1"));
            select.GroupBy.Add(country);
            return select;
        }

        private static SqlStatement UpdateByCondition()
        {
            TableDescriptor products = Table<Product>();
            var target = new SqlTableSource(products);
            var update = new SqlUpdate(target)
            {
                Where = SqlFactory.Gt(SqlFactory.Column(target, products[nameof(Product.UnitPrice)]), SqlFactory.Value(20.0, DbType.Double))
            };
            update.Set.Add(new SqlAssignment(products[nameof(Product.UnitsOnOrder)], SqlFactory.Value(5.0, DbType.Double)));
            return update;
        }

        private static SqlStatement Projection()
        {
            TableDescriptor orders = Table<Order>();
            var order = new SqlTableSource(orders);
            var select = new SqlSelect(order)
            {
                Where = SqlFactory.And(
                    SqlFactory.Eq(SqlFactory.Column(order, orders[nameof(Order.ShipCountry)]), SqlFactory.Value("Germany", DbType.String)),
                    SqlFactory.Gt(SqlFactory.Column(order, orders[nameof(Order.Freight)]), SqlFactory.Value(10.0, DbType.Double)))
            };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(order, orders.PrimaryKey), "col0"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(order, orders[nameof(Order.ShipCity)]), "col1"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(order, orders[nameof(Order.Freight)]), "col2"));
            select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(order, orders[nameof(Order.OrderDate)])));
            return select;
        }

        private string Compile(SqlStatement statement) => new QueryNameResolver().Resolve(mGenerator.Compile(statement).Text);

        [Benchmark, BenchmarkCategory("Compile")]
        public string Compile_SelectById() => Compile(mById);

        [Benchmark, BenchmarkCategory("Compile")]
        public string Compile_SelectJoinWhere() => Compile(mJoinWhere);

        [Benchmark, BenchmarkCategory("Compile")]
        public string Compile_SelectTreeAggregate() => Compile(mAggregate);

        [Benchmark, BenchmarkCategory("Compile")]
        public string Compile_UpdateByCondition() => Compile(mUpdate);

        [Benchmark, BenchmarkCategory("Compile")]
        public string Compile_LinqProjection() => Compile(mProjection);
    }
}
