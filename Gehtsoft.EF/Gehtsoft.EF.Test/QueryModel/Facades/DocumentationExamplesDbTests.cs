using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>A record of a dictionary, for the documentation examples.</summary>
    [Entity(Scope = "qmdoc", Table = "qmdoc_dict")]
    public class QmDocDictionary
    {
        [AutoId]
        public int ID { get; set; }

        [EntityProperty(Size = 32)]
        public string Name { get; set; }

        // statistics is a reserved word of SQL Server
        [EntityProperty(Field = "stat_count")]
        public int Statistics { get; set; }
    }

    /// <summary>An entity that refers to a dictionary record, for the documentation examples.</summary>
    [Entity(Scope = "qmdoc", Table = "qmdoc_entity")]
    public class QmDocEntity
    {
        [AutoId]
        public int ID { get; set; }

        [ForeignKey(Nullable = true)]
        public QmDocDictionary Dictionary { get; set; }

        [EntityProperty]
        public int Stock { get; set; }

        [EntityProperty(Size = 18, Precision = 2)]
        public decimal Total { get; set; }
    }

    /// <summary>
    /// The examples of the documentation (doc1 tutorial, skill/SKILL.md, EF.md) that use the expression API, run on
    /// every connection so the text of the documentation is code that works.
    ///
    /// Dictionary records a, b, c. Entities: two of a (stock 5 and 1), one of b (stock 3), one without a record (stock 0).
    /// </summary>
    public sealed class DocumentationExamplesDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public DocumentationExamplesDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private sealed class Seeded : IDisposable
        {
            public SqlDbConnection Connection { get; }
            public QmDocDictionary A { get; }
            public QmDocDictionary B { get; }
            public QmDocDictionary C { get; }

            public Seeded(SqlDbConnection connection)
            {
                Connection = connection;
                Drop(connection);
                using (var query = connection.GetCreateEntityQuery<QmDocDictionary>())
                    query.Execute();
                using (var query = connection.GetCreateEntityQuery<QmDocEntity>())
                    query.Execute();

                A = Insert(new QmDocDictionary { Name = "a" });
                B = Insert(new QmDocDictionary { Name = "b" });
                C = Insert(new QmDocDictionary { Name = "c" });
                Insert(new QmDocEntity { Dictionary = A, Stock = 5, Total = 2000m });
                Insert(new QmDocEntity { Dictionary = A, Stock = 1, Total = 900m });
                Insert(new QmDocEntity { Dictionary = B, Stock = 3, Total = 500m });
                Insert(new QmDocEntity { Stock = 0, Total = 100m });
            }

            private T Insert<T>(T entity)
            {
                using (var query = Connection.GetInsertEntityQuery<T>())
                    query.Execute(entity);
                return entity;
            }

            private static void Drop(SqlDbConnection connection)
            {
                using (var query = connection.GetDropEntityQuery<QmDocEntity>())
                    query.Execute();
                using (var query = connection.GetDropEntityQuery<QmDocDictionary>())
                    query.Execute();
            }

            public int Statistics(QmDocDictionary record)
            {
                using var query = Connection.GetSelectEntitiesQuery<QmDocDictionary>();
                query.Where.Property(nameof(QmDocDictionary.ID)).Eq(record.ID);
                return query.ReadOne<QmDocDictionary>().Statistics;
            }

            public int Stock(int id)
            {
                using var query = Connection.GetSelectEntitiesQuery<QmDocEntity>();
                query.Where.Property(nameof(QmDocEntity.ID)).Eq(id);
                return query.ReadOne<QmDocEntity>().Stock;
            }

            public void Dispose() => Drop(Connection);
        }

        // doc1 tutorial "Using plain SQL on entities": a subquery that refers to the row of the update
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheTutorial_CorrelatedSubquery_CountsTheEntitiesOfEachRecord(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;

            TableDescriptor dictionaryTable = AllEntities.Inst[typeof(QmDocDictionary)].TableDescriptor;
            TableDescriptor entityTable = AllEntities.Inst[typeof(QmDocEntity)].TableDescriptor;

            UpdateQueryBuilder updateBuilder = connection.GetUpdateQueryBuilder(dictionaryTable);

            SelectQueryBuilder countBuilder = connection.GetSelectQueryBuilder(entityTable);
            countBuilder.AddToResultset(AggFn.Count);
            countBuilder.Where.Property(entityTable[nameof(QmDocEntity.Dictionary)]).Is(CmpOp.Eq)
                .Expression(updateBuilder.Column(dictionaryTable[nameof(QmDocDictionary.ID)]));

            updateBuilder.AddUpdateColumnSubquery(dictionaryTable[nameof(QmDocDictionary.Statistics)], countBuilder);
            updateBuilder.Where.Property(dictionaryTable[nameof(QmDocDictionary.Statistics)]).Is(CmpOp.Eq).Parameter("param1");

            using (SqlDbQuery query = connection.GetQuery(updateBuilder))
            {
                query.BindParam("param1", 0);
                query.ExecuteNoData().Should().Be(3);
            }

            s.Statistics(s.A).Should().Be(2);
            s.Statistics(s.B).Should().Be(1);
            s.Statistics(s.C).Should().Be(0);
        }

        // doc1 tutorial "SQL Queries on the result of an entity query": the entity query as a source of a select
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheTutorial_EntityQueryAsASource_GivesTheAverageCount(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            double average;

            using (SelectEntitiesQueryBase subquery = connection.GetGenericSelectEntityQuery<QmDocEntity>())
            {
                subquery.AddEntity<QmDocDictionary>();
                subquery.AddToResultset(typeof(QmDocDictionary), nameof(QmDocDictionary.ID), "dictid");
                subquery.AddToResultset(AggFn.Count, null, "count");
                subquery.AddGroupBy(typeof(QmDocDictionary), nameof(QmDocDictionary.ID));

                TableDescriptor dictionaryTable = AllEntities.Inst[typeof(QmDocDictionary)].TableDescriptor;
                SelectQueryBuilder builder = connection.GetSelectQueryBuilder(dictionaryTable);
                QueryBuilderEntity counts = builder.AddTable(subquery.SelectBuilder, TableJoinType.Inner);
                counts.On.Property(counts.Table["dictid"], counts).Eq().Property(dictionaryTable.PrimaryKey);
                builder.AddToResultset(AggFn.Avg, counts.Table["count"], counts, "average");

                using (SqlDbQuery query = connection.GetQuery(builder))
                {
                    query.ExecuteReader();
                    query.ReadNext().Should().BeTrue();
                    average = query.GetValue<double>(0);
                }
            }

            // SQL Server averages integers as an integer
            if (connectionName.StartsWith("mssql", StringComparison.Ordinal))
                average.Should().Be(1);
            else
                average.Should().BeApproximately(1.5, 1e-9);
        }

        // skill/SKILL.md "Update (Mass/Bulk)": an expression in SET
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_MultiUpdate_SetsAnExpression(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            int firstId;
            using (var ids = connection.GetSelectEntitiesQuery<QmDocEntity>())
            {
                ids.AddOrderBy(nameof(QmDocEntity.ID));
                firstId = ids.ReadOne<QmDocEntity>().ID;
            }

            using (var query = connection.GetMultiUpdateEntityQuery<QmDocEntity>())
            {
                SqlExpr stock = query.GetReference(nameof(QmDocEntity.Stock)).Expression;
                query.AddUpdateColumn(nameof(QmDocEntity.Stock), SqlExpressions.Subtract(stock, SqlExpressions.Number(1)));
                query.Where.Property(nameof(QmDocEntity.Stock)).Gt(0);
                query.Execute().Should().Be(3);
            }

            s.Stock(firstId).Should().Be(4);
        }

        // skill/SKILL.md and EF.md "Expressions": a select of the low-level builder
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_LowLevelSelect_UsesAnExpression(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            TableDescriptor table = AllEntities.Inst[typeof(QmDocEntity)].TableDescriptor;

            var builder = connection.GetSelectQueryBuilder(table);
            SqlExpr doubled = SqlExpressions.Multiply(builder.Column(table["stock"]), SqlExpressions.Number(2));
            builder.AddToResultset(doubled, "doubled");
            builder.Where.Expression(SqlExpressions.Gt(doubled, SqlExpressions.Parameter("limit")));
            builder.AddOrderBy(doubled, SortDir.Desc);

            var rows = new System.Collections.Generic.List<int>();
            using (var query = connection.GetQuery(builder))
            {
                query.BindParam("limit", 5);
                query.ExecuteReader();
                while (query.ReadNext())
                    rows.Add(query.GetValue<int>("doubled"));
            }
            rows.Should().Equal(10, 6);
        }

        // skill/SKILL.md "Expressions": an update of the low-level builder
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_LowLevelUpdate_SetsAnExpression(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            TableDescriptor table = AllEntities.Inst[typeof(QmDocEntity)].TableDescriptor;

            var update = connection.GetUpdateQueryBuilder(table);
            update.AddUpdateColumn(table["stock"], SqlExpressions.Add(update.Column(table["stock"]), SqlExpressions.Parameter("delta")));
            update.Where.Property(table["stock"]).Eq().Value(0, System.Data.DbType.Int32);
            using (var query = connection.GetQuery(update))
            {
                query.BindParam("delta", 7);
                query.ExecuteNoData().Should().Be(1);
            }

            using var check = connection.GetSelectEntitiesQuery<QmDocEntity>();
            check.Where.Property(nameof(QmDocEntity.Stock)).Eq(7);
            check.ReadAll<QmDocEntity>().Count.Should().Be(1);
        }

        // skill/SKILL.md "Expressions": EXISTS with a subquery that refers to the row of the outer query
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_Exists_FindsTheRecordsThatHaveEntities(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            TableDescriptor dictionaries = AllEntities.Inst[typeof(QmDocDictionary)].TableDescriptor;
            TableDescriptor entities = AllEntities.Inst[typeof(QmDocEntity)].TableDescriptor;

            var select = connection.GetSelectQueryBuilder(dictionaries);
            select.AddToResultset(dictionaries["name"]);
            var used = connection.GetSelectQueryBuilder(entities);
            used.AddToResultset(entities.PrimaryKey);
            used.Where.Property(entities[nameof(QmDocEntity.Dictionary)]).Eq().Expression(select.Column(dictionaries.PrimaryKey));
            select.Where.Expression(SqlExpressions.Exists(used));
            select.AddOrderBy(dictionaries["name"]);

            var rows = new System.Collections.Generic.List<string>();
            using (var query = connection.GetQuery(select))
            {
                query.ExecuteReader();
                while (query.ReadNext())
                    rows.Add(query.GetValue<string>(0));
            }
            rows.Should().Equal("a", "b");
        }

        // skill/SKILL.md and EF.md "Expressions": an entity query
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_EntityQuery_FiltersAndOrdersByAnExpression(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;

            using var query = connection.GetSelectEntitiesQuery<QmDocEntity>();
            SqlExpr stock = query.GetReference(nameof(QmDocEntity.Stock)).Expression;
            SqlExpr doubled = SqlExpressions.Multiply(stock, SqlExpressions.Number(2));
            query.Where.Expression(SqlExpressions.Gt(doubled, SqlExpressions.Value(4, System.Data.DbType.Int32)));
            query.AddOrderBy(doubled, SortDir.Desc);

            query.ReadAll<QmDocEntity>().Select(e => e.Stock).Should().Equal(5, 3);
        }

        // EF.md "Expressions": decimal values, filter, order, resultset and a mass update
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheGuide_DecimalExpressions_Work(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;

            using (var query = connection.GetSelectEntitiesQuery<QmDocEntity>())
            {
                SqlExpr total = query.GetReference(nameof(QmDocEntity.Total)).Expression;
                SqlExpr withTax = SqlExpressions.Multiply(total, SqlExpressions.Value(1.2m, System.Data.DbType.Decimal));
                query.Where.Expression(SqlExpressions.Gt(withTax, SqlExpressions.Value(1000m, System.Data.DbType.Decimal)));
                query.AddOrderBy(withTax, SortDir.Desc);
                query.ReadAll<QmDocEntity>().Select(e => e.Total).Should().Equal(2000m, 900m);
            }

            using (var query = connection.GetMultiUpdateEntityQuery<QmDocEntity>())
            {
                SqlExpr total = query.GetReference(nameof(QmDocEntity.Total)).Expression;
                query.AddUpdateColumn(nameof(QmDocEntity.Total), SqlExpressions.Multiply(total, SqlExpressions.Value(0.9m, System.Data.DbType.Decimal)));
                query.Where.Property(nameof(QmDocEntity.Total)).Gt(1000m);
                query.Execute().Should().Be(1);
            }

            using (var query = connection.GetGenericSelectEntityQuery<QmDocEntity>())
            {
                SqlExpr total = query.GetReference(nameof(QmDocEntity.Total)).Expression;
                query.AddToResultset(SqlExpressions.Aggregate(AggFn.Sum, total), typeof(decimal), "sum");
                query.Execute();
                query.ReadNext().Should().BeTrue();
                query.GetValue<decimal>("sum").Should().Be(3300m);
            }
        }

        // SqlExpressions.Text: a text written like a number, bound as a parameter, quotes included
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheText_IsBound_AndFindsATextWithAQuote(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;
            using (var insert = connection.GetInsertEntityQuery<QmDocDictionary>())
                insert.Execute(new QmDocDictionary { Name = "O'Brien" });
            TableDescriptor table = AllEntities.Inst[typeof(QmDocDictionary)].TableDescriptor;

            var select = connection.GetSelectQueryBuilder(table);
            select.AddToResultset(table["name"]);
            select.Where.Expression(SqlExpressions.Or(
                SqlExpressions.Eq(select.Column(table["name"]), SqlExpressions.Text("O'Brien")),
                SqlExpressions.Eq(select.Column(table["name"]), SqlExpressions.Text("a"))));
            select.AddOrderBy(table["name"]);

            var rows = new System.Collections.Generic.List<string>();
            using (var query = connection.GetQuery(select))
            {
                query.ExecuteReader();
                while (query.ReadNext())
                    rows.Add(query.GetValue<string>(0));
            }
            rows.Should().BeEquivalentTo(new[] { "O'Brien", "a" });
            select.Query.Should().Contain("WHERE").And.NotContain("Brien").And.NotContain("'a'");
        }

        [Fact]
        public void TheText_IsTheSameAsAStringValue()
        {
            SqlExpressions.Text("x").Should().Be(SqlExpressions.Value("x", System.Data.DbType.String));
            SqlExpressions.Text(null).Should().Be(SqlExpressions.Value(null, System.Data.DbType.String));
        }

        // skill/SKILL.md "Expressions": an expression in the resultset of a generic entity query
        [Theory]
        [MemberData(nameof(Connections))]
        public void TheSkill_GenericQuery_ReturnsAnExpression(string connectionName)
        {
            using var s = new Seeded(mFixture.GetInstance(connectionName));
            var connection = s.Connection;

            using var query = connection.GetGenericSelectEntityQuery<QmDocEntity>();
            SqlExpr stock = query.GetReference(nameof(QmDocEntity.Stock)).Expression;
            query.AddToResultset(SqlExpressions.Aggregate(AggFn.Sum, SqlExpressions.Multiply(stock, SqlExpressions.Number(2))), typeof(int), "total");
            query.Execute();
            query.ReadNext().Should().BeTrue();
            query.GetValue<int>("total").Should().Be(18);
        }
    }
}
