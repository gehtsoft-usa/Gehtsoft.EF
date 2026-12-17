using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.SqlParser;
using Gehtsoft.EF.Test.SqlDb.SqlQueryBuilder;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>
    /// Phase 1, step 4: the standard render of every DML node. What the test grammar (SqlTest.g4) can parse is parsed
    /// and checked by structure; the rest (CASE, WITH, hierarchy, vendor calls) by exact text.
    /// </summary>
    public class RenderTests
    {
        private static SqlTableSource P() => new SqlTableSource(Products);

        // ---- clauses (parsed) ----------------------------------------------------------------------------

        [Fact]
        public void Select_EveryClause()
        {
            var p = P();
            var select = new SqlSelect(p) { Distinct = true, Limit = 10, Skip = 20 };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductCategory)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(p, Price)), "total"));
            select.Where = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Value(1.0, DbType.Double));
            select.GroupBy.Add(SqlFactory.Column(p, ProductCategory));
            select.Having = SqlFactory.Gt(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(p, Price)), SqlFactory.Number(100));
            select.OrderBy.Add(new SqlOrderItem(SqlFactory.Column(p, ProductCategory), SortDir.Desc));

            string text = TextOwn(select);
            text.Should().Be("SELECT DISTINCT t0.categoryID, SUM(t0.unitPrice) AS total FROM nw_prod AS t0 WHERE t0.unitPrice > @qmp0 " +
                             "GROUP BY t0.categoryID HAVING SUM(t0.unitPrice) > 100 ORDER BY t0.categoryID DESC LIMIT 10 OFFSET 20");

            var ast = text.ParseSql().SelectStatement();
            ast.Table(0).TableAlias().Value.Should().Be("t0");
            ast.SelectWhere().Should().NotBeNull();
            ast.SelectGroupBy().Should().NotBeNull();
            ast.SelectHaving().Should().NotBeNull();
            ast.SelectSort().SortOrder(0).SortOrderDirection().Should().Be("DESC");
            ast.SelectLimitClause().LimitOffsetValue().Should().Be(10);
            ast.SelectOffsetClause().LimitOffsetValue().Should().Be(20);
        }

        [Fact]
        public void Select_WithoutColumns_IsStar() =>
            TextOwn(new SqlSelect(P())).Should().Be("SELECT * FROM nw_prod AS t0");

        [Theory]
        [InlineData(0, 5, " LIMIT 5")]
        [InlineData(7, 0, " OFFSET 7")]
        [InlineData(7, 5, " LIMIT 5 OFFSET 7")]
        public void Paging_StandardForm(int skip, int limit, string expected) =>
            TextOwn(new SqlSelect(P()) { Skip = skip, Limit = limit }).Should().EndWith(expected);

        [Fact]
        public void Paging_OffsetWithoutLimit_WhereTheDialectNeedsALimit()
        {
            var select = new SqlSelect(P()) { Skip = 7 };
            new SqliteDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().EndWith(" LIMIT 1000000 OFFSET 7");
        }

        [Fact]
        public void Joins()
        {
            var p = P();
            var c = new SqlTableSource(Categories);
            var c2 = new SqlTableSource(Categories);
            var select = new SqlSelect(p);
            select.From.Add(new SqlFromItem(c, TableJoinType.Left, SqlFactory.Eq(SqlFactory.Column(p, ProductCategory), SqlFactory.Column(c, CategoryId))));
            select.From.Add(new SqlFromItem(c2));
            string text = TextOwn(select);
            text.Should().Be("SELECT * FROM nw_prod AS t0 LEFT JOIN nw_cat AS t1 ON t0.categoryID = t1.categoryID, nw_cat AS t2");
            text.ParseSql().SelectStatement().Should().NotBeNull();
        }

        [Fact]
        public void Joins_RightAndFull_AreRefusedWhereNotSupported()
        {
            var p = P();
            var c = new SqlTableSource(Categories);
            var select = new SqlSelect(p);
            select.From.Add(new SqlFromItem(c, TableJoinType.Outer, SqlFactory.Eq(SqlFactory.Column(p, ProductCategory), SqlFactory.Column(c, CategoryId))));
            new SqliteDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().Contain(" FULL OUTER JOIN nw_cat AS t1 ON ");
            Action mysql = () => new MySql8LanguageSpecifics().Generator.Compile(select, Own);
            mysql.Should().Throw<EfSqlException>();
        }

        [Fact]
        public void Union_AndItsOrder()
        {
            var first = new SqlSelect(P());
            var name = new SqlResultColumn(SqlFactory.Column((SqlTableSource)first.From[0].Source, ProductName), "n");
            first.Columns.Add(name);
            var second = new SqlSelect(new SqlTableSource(Categories));
            second.Columns.Add(new SqlResultColumn(SqlFactory.Column((SqlTableSource)second.From[0].Source, CategoryName), "n"));
            var union = new SqlUnion { Parts = { new SqlUnionPart(first, false), new SqlUnionPart(second, true) } };
            union.OrderBy.Add(new SqlUnionOrder(name, SortDir.Desc));

            string text = TextOwn(union);
            text.Should().Be("SELECT t0.productName AS n FROM nw_prod AS t0 UNION ALL SELECT t1.categoryName AS n FROM nw_cat AS t1 ORDER BY n DESC");
            text.ParseSql().Should().NotBeNull();
        }

        [Fact]
        public void Insert_Values_Select_AndEmpty()
        {
            var insert = new SqlInsert(new SqlTableSource(Categories));
            insert.Values.Add(new SqlAssignment(CategoryName, SqlFactory.Param("name")));
            insert.Values.Add(new SqlAssignment(Categories[nameof(Gehtsoft.EF.Northwind.Category.Description)], SqlFactory.Value("d", DbType.String)));
            string text = TextOwn(insert);
            text.Should().Be("INSERT INTO nw_cat (categoryName, description) VALUES (@name, @qmp0)");
            text.ParseSql().Should().NotBeNull();

            var source = new SqlSelect(P());
            source.Columns.Add(new SqlResultColumn(SqlFactory.Column((SqlTableSource)source.From[0].Source, ProductName)));
            var fromSelect = new SqlInsert(new SqlTableSource(Categories)) { Source = source };
            fromSelect.SourceColumns.Add(CategoryName);
            TextOwn(fromSelect).Should().Be("INSERT INTO nw_cat (categoryName) SELECT t0.productName FROM nw_prod AS t0");

            TextOwn(new SqlInsert(new SqlTableSource(Categories))).Should().Be("INSERT INTO nw_cat DEFAULT VALUES");
            CompileOwn(insert).Kind.Should().Be(SqlCommandKind.Insert);
        }

        [Fact]
        public void Update_WithASubquery()
        {
            var target = new SqlTableSource(Products);
            var c = new SqlTableSource(Categories);
            var max = new SqlSelect(c);
            max.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Max, SqlFactory.Column(c, CategoryId))));
            var update = new SqlUpdate(target);
            update.Set.Add(new SqlAssignment(ProductCategory, SqlFactory.Subquery(max)));
            string text = TextOwn(update);
            text.Should().Be("UPDATE nw_prod SET categoryID = (SELECT MAX(t0.categoryID) AS column1 FROM nw_cat AS t0)");
            text.ParseSql().Should().NotBeNull();
        }

        [Fact]
        public void Predicates()
        {
            var p = P();
            var c = new SqlTableSource(Categories);
            var ids = new SqlSelect(c);
            ids.Columns.Add(new SqlResultColumn(SqlFactory.Column(c, CategoryId)));

            var select = new SqlSelect(p)
            {
                Where = SqlFactory.And(
                    SqlFactory.In(SqlFactory.Column(p, ProductCategory), SqlFactory.List(SqlFactory.Number(1), SqlFactory.Number(2))),
                    SqlFactory.NotIn(SqlFactory.Column(p, ProductCategory), ids),
                    SqlFactory.Like(SqlFactory.Column(p, ProductName), SqlFactory.Value("a%", DbType.String)),
                    SqlFactory.NotNull(SqlFactory.Column(p, ProductName)),
                    SqlFactory.Not(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(5))),
                    new SqlExists(SqlFactory.Subquery(new SqlSelect(new SqlTableSource(Categories))), true))
            };
            string text = TextOwn(select);
            text.Should().Be("SELECT * FROM nw_prod AS t0 WHERE t0.categoryID IN (1, 2) AND t0.categoryID NOT IN (SELECT t1.categoryID FROM nw_cat AS t1) " +
                             "AND t0.productName LIKE @qmp0 AND t0.productName IS NOT NULL AND NOT (t0.unitPrice > 5) AND NOT EXISTS (SELECT * FROM nw_cat AS t2)");
            text.ParseSql().Should().NotBeNull();
        }

        // ---- precedence ----------------------------------------------------------------------------------

        [Fact]
        public void Parentheses_FollowPrecedence()
        {
            var p = P();
            SqlExpr a = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(1));
            SqlExpr b = SqlFactory.IsNull(SqlFactory.Column(p, ProductName));
            SqlExpr c = SqlFactory.Ls(SqlFactory.Column(p, Price), SqlFactory.Number(9));

            string Where(SqlExpr e) => TextOwn(new SqlSelect(p) { Where = e }).Substring("SELECT * FROM nw_prod AS t0 WHERE ".Length);

            Where(SqlFactory.And(SqlFactory.Or(a, b), c)).Should().Be("(t0.unitPrice > 1 OR t0.productName IS NULL) AND t0.unitPrice < 9");
            Where(SqlFactory.Or(SqlFactory.And(a, b), c)).Should().Be("t0.unitPrice > 1 AND t0.productName IS NULL OR t0.unitPrice < 9");
            // a comparison as an operand of a comparison is a value: boolean normalisation makes it a CASE (step 5)
            Where(SqlFactory.Eq(SqlFactory.Column(p, Discontinued), a)).Should().Be("t0.discontinued = CASE WHEN t0.unitPrice > 1 THEN @qmp0 ELSE @qmp1 END");

            SqlExpr price = SqlFactory.Column(p, Price);
            Where(SqlFactory.Gt(new SqlBinary(SqlBinaryOp.Subtract, price, new SqlBinary(SqlBinaryOp.Subtract, price, SqlFactory.Number(1))), SqlFactory.Number(0)))
                .Should().Be("t0.unitPrice - (t0.unitPrice - 1) > 0");
            Where(SqlFactory.Gt(new SqlBinary(SqlBinaryOp.Multiply, SqlFactory.Add(price, SqlFactory.Number(1)), SqlFactory.Number(2)), SqlFactory.Number(0)))
                .Should().Be("(t0.unitPrice + 1) * 2 > 0");
        }

        [Fact]
        public void TransitionalText_IsParenthesisedUnlessItIsAName()
        {
            var p = P();
            string Where(SqlExpr e) => TextOwn(new SqlSelect(p) { Where = e }).Substring("SELECT * FROM nw_prod AS t0 WHERE ".Length);
            Where(SqlFactory.Eq(new SqlTransitionalText("{__ef_entity5}.x"), SqlFactory.Number(1))).Should().Be("{__ef_entity5}.x = 1");
            Where(SqlFactory.Eq(new SqlTransitionalText("a + b"), SqlFactory.Number(1))).Should().Be("(a + b) = 1");
            Where(new SqlTransitionalText("a = 1 OR b = 2", isCondition: true)).Should().Be("a = 1 OR b = 2");
        }

        // ---- exact text: what the test grammar cannot parse ----------------------------------------------

        [Fact]
        public void Case_AndBooleanLiterals()
        {
            var p = P();
            var select = new SqlSelect(p) { Where = SqlFactory.False };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Case(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(10)), SqlFactory.Number(1), SqlFactory.Number(0)), "big"));
            select.Columns.Add(new SqlResultColumn(new SqlCase(new[] { (SqlFactory.True, (SqlExpr)SqlFactory.Number(1)) }, null), "x"));
            TextOwn(select).Should().Be("SELECT CASE WHEN t0.unitPrice > 10 THEN 1 ELSE 0 END AS big, CASE WHEN (1 = 1) THEN 1 END AS x FROM nw_prod AS t0 WHERE (1 = 0)");
        }

        [Fact]
        public void Functions_AggregatesAndVendorCalls()
        {
            var p = P();
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Call(SqlFunctionId.Upper, SqlFactory.Column(p, ProductName)), "u"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count, SqlFactory.Column(p, ProductName), true), "d"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Count, SqlFactory.Column(p, ProductName)), "n"));
            select.Columns.Add(new SqlResultColumn(new SqlNamedCall("soundex", new SqlExpr[] { SqlFactory.Column(p, ProductName) }), "s"));
            select.Columns.Add(new SqlResultColumn(new SqlBinary(SqlBinaryOp.Concat, SqlFactory.Column(p, ProductName), SqlFactory.Add(SqlFactory.Number(1), SqlFactory.Number(2))), "c"));
            TextOwn(select).Should().Be("SELECT UPPER(t0.productName) AS u, COUNT(DISTINCT t0.productName) AS d, COUNT(t0.productName) AS n, " +
                                        "soundex(t0.productName) AS s, t0.productName || (1 + 2) AS c FROM nw_prod AS t0");
        }

        [Fact]
        public void With_AndCteSource()
        {
            var inner = new SqlSelect(P());
            var name = new SqlResultColumn(SqlFactory.Column((SqlTableSource)inner.From[0].Source, ProductName), "n");
            inner.Columns.Add(name);
            var cte = new SqlCte(inner);
            var source = new SqlCteSource(cte);
            var outer = new SqlSelect(source);
            outer.With.Add(cte);
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Output(source, name)));
            // the CTE is written first, so its source is numbered first
            TextOwn(outer).Should().Be("WITH c0 AS (SELECT t0.productName AS n FROM nw_prod AS t0) SELECT t1.n FROM c0 AS t1");
        }

        [Fact]
        public void DerivedTable_AndItsColumns()
        {
            var inner = new SqlSelect(P());
            var price = new SqlResultColumn(SqlFactory.Column((SqlTableSource)inner.From[0].Source, Price));
            inner.Columns.Add(price);
            var derived = new SqlQuerySource(inner);
            var outer = new SqlSelect(derived);
            outer.Columns.Add(new SqlResultColumn(SqlFactory.Output(derived, price)));
            string text = TextOwn(outer);
            text.Should().Be("SELECT t0.unitPrice FROM (SELECT t1.unitPrice FROM nw_prod AS t1) AS t0");
        }

        [Fact]
        public void Hierarchy_StandardRecursiveCte()
        {
            var tree = new SqlHierarchySource(Categories, CategoryId, SqlFactory.Param("root"), idOnly: false);
            var select = new SqlSelect(tree);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Output(tree, tree.Id)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Output(tree, tree.Level)));
            TextOwn(select).Should().Be(
                "SELECT t0.id, t0.level FROM (WITH RECURSIVE h0 (id, parent, level) AS (SELECT categoryID, categoryID, 1 FROM nw_cat WHERE categoryID = @root " +
                "UNION ALL SELECT h1.categoryID, h1.categoryID, h0.level + 1 FROM nw_cat AS h1 INNER JOIN h0 ON h1.categoryID = h0.id) " +
                "SELECT id, parent, level FROM h0) AS t0");

            var idOnly = new SqlHierarchySource(Categories, CategoryId, null, idOnly: true);
            TextOwn(new SqlSelect(idOnly)).Should().Be(
                "SELECT * FROM (WITH RECURSIVE h0 (id) AS (SELECT categoryID FROM nw_cat WHERE categoryID IS NULL " +
                "UNION ALL SELECT h1.categoryID FROM nw_cat AS h1 INNER JOIN h0 ON h1.categoryID = h0.id) SELECT DISTINCT id FROM h0) AS t0");
        }

        [Fact]
        public void Json_IsRenderedByTheDialect()
        {
            var p = P();
            var select = new SqlSelect(p) { Where = SqlFactory.Eq(new SqlJsonValue(SqlFactory.Column(p, ProductName), "$.a", DbType.Int32), SqlFactory.Number(1)) };
            new SqliteDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().Be("SELECT * FROM nw_prod AS t0 WHERE json_extract(t0.productName, '$.a') = 1");
        }

        [Fact]
        public void Geometry_IsRenderedByTheDialect()
        {
            var p = P();
            var select = new SqlSelect(p)
            {
                Where = new SqlGeoPredicate(SqlGeoPredicateId.Intersects, SqlFactory.Column(p, ProductName),
                    new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: SqlFactory.Param("g"), srid: 4326))
            };
            select.Columns.Add(new SqlResultColumn(new SqlGeoFunction(SqlGeoFunctionId.Area, SqlFactory.Column(p, ProductName)), "a"));
            string text = new SqliteDbLanguageSpecifics().Generator.Compile(select, Own).Text;
            text.Should().Be("SELECT ST_Area(t0.productName) AS a FROM nw_prod AS t0 WHERE ST_Intersects(t0.productName, ST_GeomFromWKB(@g, 4326))");
        }

        [Fact]
        public void Batch_JoinsTheStatements()
        {
            var first = new SqlDelete(new SqlTableSource(Products));
            var second = new SqlDelete(new SqlTableSource(Categories));
            CompiledCommand command = CompileOwn(new SqlBatch { Statements = { first, second } });
            command.Text.Should().Be("DELETE FROM nw_prod;\r\nDELETE FROM nw_cat;\r\n");
            command.Kind.Should().Be(SqlCommandKind.Batch);
        }

        [Fact]
        public void InsertWithGeneratedKey_IsNotTheStandardGeneratorsJob()
        {
            var insert = new SqlInsert(new SqlTableSource(Categories)) { ReturnGeneratedKey = true };
            insert.Values.Add(new SqlAssignment(CategoryName, SqlFactory.Param("n")));
            Action act = () => CompileOwn(insert);
            act.Should().Throw<EfSqlException>();
        }
    }
}
