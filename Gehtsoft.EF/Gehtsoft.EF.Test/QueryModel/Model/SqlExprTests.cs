using System;
using System.Collections.Generic;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>Phase 1, step 1: expressions compare structurally, references by source object, and refuse bad input.</summary>
    public class SqlExprTests
    {
        private static readonly TableDescriptor gProducts = AllEntities.Get<Product>().TableDescriptor;
        private static readonly TableDescriptor gCategories = AllEntities.Get<Category>().TableDescriptor;

        private static TableDescriptor.ColumnInfo Price => gProducts[nameof(Product.UnitPrice)];
        private static TableDescriptor.ColumnInfo Name => gProducts[nameof(Product.ProductName)];

        // Builds the same expression twice over the given source; each pair must be equal, and differ from the
        // next pair.
        private static IEnumerable<Func<SqlTableSource, SqlExpr>> Builders()
        {
            yield return s => SqlFactory.Column(s, Price);
            yield return s => SqlFactory.Value(5, DbType.Int32);
            yield return s => SqlFactory.Value("abc", DbType.String);
            yield return s => SqlFactory.Param("p1", DbType.Int32);
            yield return s => SqlFactory.Number(5);
            yield return s => SqlFactory.Number(5.5);
            yield return s => SqlFactory.Null;
            yield return s => SqlFactory.True;
            yield return s => SqlFactory.List(SqlFactory.Value(1, DbType.Int32), SqlFactory.Value(2, DbType.Int32));
            yield return s => SqlFactory.Eq(SqlFactory.Column(s, Price), SqlFactory.Value(5.0, DbType.Double));
            yield return s => SqlFactory.Gt(SqlFactory.Column(s, Price), SqlFactory.Value(5.0, DbType.Double));
            yield return s => SqlFactory.Add(SqlFactory.Column(s, Price), SqlFactory.Number(1));
            yield return s => SqlFactory.And(SqlFactory.IsNull(SqlFactory.Column(s, Name)), SqlFactory.Gt(SqlFactory.Column(s, Price), SqlFactory.Number(1)));
            yield return s => SqlFactory.Or(SqlFactory.IsNull(SqlFactory.Column(s, Name)), SqlFactory.Gt(SqlFactory.Column(s, Price), SqlFactory.Number(1)));
            yield return s => SqlFactory.Not(SqlFactory.IsNull(SqlFactory.Column(s, Name)));
            yield return s => SqlFactory.NotNull(SqlFactory.Column(s, Name));
            yield return s => SqlFactory.In(SqlFactory.Column(s, Price), SqlFactory.List(SqlFactory.Number(1), SqlFactory.Number(2)));
            yield return s => SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(s, Price));
            yield return s => SqlFactory.Aggregate(AggFn.Count, SqlFactory.Column(s, Price), true);
            yield return s => SqlFactory.Aggregate(AggFn.Count);
            yield return s => SqlFactory.Call(SqlFunctionId.Upper, SqlFactory.Column(s, Name));
            yield return s => new SqlNamedCall("soundex", new SqlExpr[] { SqlFactory.Column(s, Name) }, DbType.String);
            yield return s => SqlFactory.Case(SqlFactory.Gt(SqlFactory.Column(s, Price), SqlFactory.Number(10)), SqlFactory.Number(1), SqlFactory.Number(0));
            yield return s => new SqlJsonValue(SqlFactory.Column(s, Name), "$.a.b[2]", DbType.String);
            yield return s => new SqlGeoFunction(SqlGeoFunctionId.Area, SqlFactory.Column(s, Name));
            yield return s => new SqlGeoPredicate(SqlGeoPredicateId.Intersects, SqlFactory.Column(s, Name), SqlFactory.Param("g"));
            yield return s => new SqlTransitionalText("{__ef_entity1}.x = 1", DbType.Boolean, true);
        }

        [Fact]
        public void EveryKind_EqualsItsTwin_AndDiffersFromTheOthers()
        {
            var source = new SqlTableSource(gProducts);
            var builders = new List<Func<SqlTableSource, SqlExpr>>(Builders());
            for (int i = 0; i < builders.Count; i++)
            {
                SqlExpr a = builders[i](source), b = builders[i](source);
                a.Equals(b).Should().BeTrue($"builder {i} ({a.GetType().Name}) builds equal expressions");
                a.GetHashCode().Should().Be(b.GetHashCode(), $"builder {i} gives equal hashes");
                for (int j = 0; j < builders.Count; j++)
                    if (j != i)
                        a.Equals(builders[j](source)).Should().BeFalse($"builder {i} differs from builder {j}");
            }
        }

        [Fact]
        public void ColumnReferences_CompareBySourceObject()
        {
            var first = new SqlTableSource(gProducts);
            var second = new SqlTableSource(gProducts);
            SqlFactory.Column(first, Price).Should().Be(SqlFactory.Column(first, Price));
            SqlFactory.Column(first, Price).Should().NotBe(SqlFactory.Column(second, Price), "two occurrences of a table are two sources");
            SqlFactory.Column(first, Price).Should().NotBe(SqlFactory.Column(first, Name));
        }

        [Fact]
        public void Subqueries_CompareByStatementObject()
        {
            var query = new SqlSelect(new SqlTableSource(gCategories));
            SqlFactory.Subquery(query).Should().Be(SqlFactory.Subquery(query));
            SqlFactory.Subquery(query).Should().NotBe(SqlFactory.Subquery(new SqlSelect(new SqlTableSource(gCategories))));
        }

        [Fact]
        public void Literal_RefusesText()
        {
            Action act = () => SqlFactory.Number("abc");
            act.Should().Throw<ArgumentException>();
            new SqlLiteral(10L).DbType.Should().Be(DbType.Int64);
            SqlFactory.True.IsCondition.Should().BeTrue();
            SqlFactory.Number(1).IsCondition.Should().BeFalse();
        }

        [Theory]
        [InlineData("soundex", true)]
        [InlineData("dbo.my_func", true)]
        [InlineData("x; DROP TABLE t", false)]
        [InlineData("f(1)", false)]
        [InlineData("", false)]
        public void NamedCall_AcceptsOnlyIdentifiers(string name, bool valid)
        {
            Action act = () => new SqlNamedCall(name, Array.Empty<SqlExpr>());
            if (valid)
                act.Should().NotThrow();
            else
                act.Should().Throw<ArgumentException>();
        }

        [Theory]
        [InlineData("$.a", true)]
        [InlineData("$.a.b[0]", true)]
        [InlineData("$.a'; DROP TABLE t; --", false)]
        [InlineData("a.b", false)]
        public void JsonValue_ChecksThePath(string path, bool valid)
        {
            var source = new SqlTableSource(gProducts);
            Action act = () => new SqlJsonValue(SqlFactory.Column(source, Name), path, DbType.String);
            if (valid)
                act.Should().NotThrow();
            else
                act.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void MapChildren_ReturnsTheSameInstance_WhenNothingChanges()
        {
            var source = new SqlTableSource(gProducts);
            foreach (var build in Builders())
            {
                SqlExpr e = build(source);
                e.MapChildren(c => c).Should().BeSameAs(e, $"{e.GetType().Name} without a change is not copied");
            }
        }

        [Fact]
        public void MapChildren_CopiesOnlyWhenAChildChanges()
        {
            var source = new SqlTableSource(gProducts);
            SqlExpr one = SqlFactory.Number(1), two = SqlFactory.Number(2);
            SqlExpr e = SqlFactory.And(SqlFactory.Gt(SqlFactory.Column(source, Price), one), SqlFactory.IsNull(SqlFactory.Column(source, Name)));
            SqlExpr mapped = e.MapChildren(c => c is SqlBinary b ? new SqlBinary(b.Op, b.Left, two) : c);
            mapped.Should().NotBeSameAs(e);
            ((SqlLogical)mapped).Operands[1].Should().BeSameAs(((SqlLogical)e).Operands[1], "an unchanged child is shared, not copied");
        }

        [Fact]
        public void Kinds_AreConditionsOrValues()
        {
            var source = new SqlTableSource(gProducts);
            SqlFactory.Eq(SqlFactory.Column(source, Price), SqlFactory.Number(1)).IsCondition.Should().BeTrue();
            SqlFactory.Add(SqlFactory.Column(source, Price), SqlFactory.Number(1)).IsCondition.Should().BeFalse();
            SqlFactory.Column(source, Price).IsCondition.Should().BeFalse();
            SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(source, Price)).HasAggregate.Should().BeTrue();
            SqlFactory.Add(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(source, Price)), SqlFactory.Number(1)).HasAggregate.Should().BeTrue();
            SqlFactory.Call(SqlFunctionId.Max, SqlFactory.Column(source, Price)).HasAggregate.Should().BeTrue();
            SqlFactory.Call(SqlFunctionId.Upper, SqlFactory.Column(source, Name)).HasAggregate.Should().BeFalse();
            SqlFactory.Aggregate(AggFn.Count).DbType.Should().Be(DbType.Int32);
        }
    }
}
