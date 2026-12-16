using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// The same query sends the same text to the server however many times it is built, so the server can reuse
    /// its plan. The table aliases and the generated parameter names used to come from global counters, so every
    /// build of a query had its own text.
    /// </summary>
    public class QueryNamesTest : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public static TheoryData<string> ConnectionNames(string flags = null) => SqlConnectionSources.SqlConnectionNames(flags);

        public QueryNamesTest(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        [Entity(Scope = "qnames", Table = "qn_category")]
        public class Category
        {
            [AutoId]
            public int Id { get; set; }

            [EntityProperty(Size = 32)]
            public string Name { get; set; }
        }

        [Entity(Scope = "qnames", Table = "qn_item")]
        public class Item
        {
            [AutoId]
            public int Id { get; set; }

            [EntityProperty(Size = 32)]
            public string Name { get; set; }

            [EntityProperty]
            public int Amount { get; set; }

            [ForeignKey]
            public Category Category { get; set; }
        }

        [Entity(Scope = "qnames", Table = "qn_node")]
        public class Node
        {
            [AutoId]
            public int Id { get; set; }

            [EntityProperty(Size = 32)]
            public string Name { get; set; }

            [ForeignKey(Nullable = true)]
            public Node Parent { get; set; }
        }

        private static void Drop(SqlDbConnection connection)
        {
            using (var q = connection.GetDropEntityQuery<Node>())
                q.Execute();
            using (var q = connection.GetDropEntityQuery<Item>())
                q.Execute();
            using (var q = connection.GetDropEntityQuery<Category>())
                q.Execute();
        }

        private static void Create(SqlDbConnection connection)
        {
            Drop(connection);
            using (var q = connection.GetCreateEntityQuery<Category>())
                q.Execute();
            using (var q = connection.GetCreateEntityQuery<Item>())
                q.Execute();
            using (var q = connection.GetCreateEntityQuery<Node>())
                q.Execute();
        }

        private static T Insert<T>(SqlDbConnection connection, T entity)
        {
            using (var q = connection.GetInsertEntityQuery<T>())
                q.Execute(entity);
            return entity;
        }

        // Items in a group that has another item, with a name and a value filter: a join, a generated
        // parameter, a LINQ parameter and a correlated subquery that refers to the outer aliases.
        private static (string Text, List<string> Names) SelectSharingAGroup(SqlDbConnection connection, string notThisName)
        {
            using var other = connection.GetSelectEntitiesQueryBase<Item>();
            other.AddToResultset(nameof(Item.Id));

            using var query = connection.GetSelectEntitiesQuery<Item>();
            other.Where.Property(nameof(Item.Category)).Eq().Reference(query.GetReference(nameof(Item.Category)));
            other.Where.Property(nameof(Item.Id)).Neq().Reference(query.GetReference(nameof(Item.Id)));

            query.Where.Property(nameof(Item.Name)).Neq(notThisName);
            query.Where.Expression<Item>(i => i.Amount > 0);
            query.Where.Exists(other);
            query.AddOrderBy(nameof(Item.Name));

            var names = query.ReadAll<Item>().Select(i => i.Name).ToList();
            return (query.Query.Command.CommandText, names);
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void EntityQuery_BuiltTwice_SendsTheSameText(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Create(connection);
            try
            {
                var g1 = Insert(connection, new Category { Name = "g1" });
                var g2 = Insert(connection, new Category { Name = "g2" });
                Insert(connection, new Item { Name = "a", Amount = 1, Category = g1 });
                Insert(connection, new Item { Name = "b", Amount = 1, Category = g1 });
                Insert(connection, new Item { Name = "c", Amount = 1, Category = g1 });
                Insert(connection, new Item { Name = "d", Amount = 1, Category = g2 });

                var first = SelectSharingAGroup(connection, "c");
                var second = SelectSharingAGroup(connection, "a");

                second.Text.Should().Be(first.Text);
                first.Text.Should().NotContain("{__ef_");
                first.Names.Should().Equal("a", "b");
                second.Names.Should().Equal("b", "c");
            }
            finally
            {
                Drop(connection);
            }
        }

        private static (string Text, List<string> Names) SelectTree(SqlDbConnection connection, int root)
        {
            using var tree = connection.GetSelectEntitiesTreeQuery<Node>();
            tree.Root = root;
            tree.AddToResultset(nameof(Node.Id));

            using var query = connection.GetSelectEntitiesQuery<Node>();
            query.Where.Property(nameof(Node.Id)).In(tree);
            query.AddOrderBy(nameof(Node.Name));
            var names = query.ReadAll<Node>().Select(n => n.Name).ToList();
            return (query.Query.Command.CommandText, names);
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "-mysql")]
        public void TreeQuery_BuiltTwice_SendsTheSameText(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Create(connection);
            try
            {
                var r1 = Insert(connection, new Node { Name = "r1" });
                Insert(connection, new Node { Name = "r1a", Parent = r1 });
                var r2 = Insert(connection, new Node { Name = "r2" });
                var r2a = Insert(connection, new Node { Name = "r2a", Parent = r2 });
                Insert(connection, new Node { Name = "r2aa", Parent = r2a });

                var first = SelectTree(connection, r1.Id);
                var second = SelectTree(connection, r2.Id);

                second.Text.Should().Be(first.Text);
                first.Text.Should().NotContain("{__ef_");
                first.Names.Should().Equal("r1", "r1a");
                second.Names.Should().Equal("r2", "r2a", "r2aa");
            }
            finally
            {
                Drop(connection);
            }
        }

        [Fact]
        public void Resolve_NumbersEachKindByFirstAppearance()
        {
            string e1 = QueryNames.Placeholder("entity");
            string e2 = QueryNames.Placeholder("entity");
            string p1 = QueryNames.Placeholder("leq");

            QueryNames.Resolve($"SELECT {e2}.a, {e1}.b FROM t AS {e2}, u AS {e1} WHERE {e2}.c = @{p1}")
                .Should().Be("SELECT entity0.a, entity1.b FROM t AS entity0, u AS entity1 WHERE entity0.c = @leq0");
        }

        [Fact]
        public void Resolver_GivesTheSameNameToTheSamePlaceholder()
        {
            string e1 = QueryNames.Placeholder("entity");
            string a1 = QueryNames.Placeholder("auto");
            var resolver = new QueryNameResolver();

            resolver.Resolve($"SELECT {e1}.id AS {e1}_id FROM t AS {e1} WHERE {e1}.x = @{a1}_1").Should()
                .Be("SELECT entity0.id AS entity0_id FROM t AS entity0 WHERE entity0.x = @auto0_1");
            resolver.Resolve($"{e1}_id").Should().Be("entity0_id");
            resolver.Resolve($"{a1}_2").Should().Be("auto0_2");
            resolver.Resolve("plain").Should().Be("plain");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Entity")]
        [InlineData("entity1")]
        [InlineData("my_alias")]
        public void Placeholder_KindNotLowercaseLetters_Throws(string kind)
        {
            Action act = () => QueryNames.Placeholder(kind);
            act.Should().Throw<ArgumentException>();
        }
    }
}
