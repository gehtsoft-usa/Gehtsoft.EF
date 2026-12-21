using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Schema;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Generator
{
    /// <summary>Phase 1, step 5: the dialect-independent rewrites, each on and off, never changing their input.</summary>
    public class RewriteTests
    {
        private static string Where(SqlStatement statement, string text) =>
            text.Substring(text.IndexOf(" WHERE ", System.StringComparison.Ordinal) + " WHERE ".Length);

        // ---- boolean normalisation ----------------------------------------------------------------------

        [Fact]
        public void BoolColumn_AsACondition_IsComparedWithABoundTrue()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.And(SqlFactory.Column(p, Discontinued), SqlFactory.Not(SqlFactory.Column(p, Discontinued))) };
            CompiledCommand command = CompileOwn(select);
            Where(select, command.Text).Should().Be("entity0.discontinued = @qmp0 AND NOT (entity0.discontinued = @qmp1)");
            command.Parameters.Select(x => (x.DbType, x.Value)).Should().Equal((DbType.Boolean, (object)true), (DbType.Boolean, (object)true));
        }

        [Fact]
        public void Condition_AsAValue_IsACase_UnlessABooleanIsAValue()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(10)), "big"));

            TextOwn(select).Should().Be("SELECT CASE WHEN entity0.unitPrice > 10 THEN @qmp0 ELSE @qmp1 END AS big FROM nw_prod AS entity0");

            var shortForm = (SqlSelect)SqlRewrites.NormalizeBooleans(select, true);
            shortForm.Should().BeSameAs(select, "a condition may stand as a value: nothing to change");
        }

        [Fact]
        public void CaseCondition_AndBooleanLiteralAsValue()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Case(SqlFactory.Column(p, Discontinued), SqlFactory.Number(1), SqlFactory.Number(0)), "c"));
            select.Columns.Add(new SqlResultColumn(SqlFactory.True, "t"));
            TextOwn(select).Should().Be("SELECT CASE WHEN entity0.discontinued = @qmp0 THEN 1 ELSE 0 END AS c, @qmp1 AS t FROM nw_prod AS entity0");
        }

        [Fact]
        public void Normalisation_ReachesNestedStatements()
        {
            var p = new SqlTableSource(Products);
            var inner = new SqlSelect(p) { Where = SqlFactory.Column(p, Discontinued) };
            var c = new SqlTableSource(Categories);
            var outer = new SqlSelect(c) { Where = SqlFactory.Exists(inner) };
            TextOwn(outer).Should().EndWith("WHERE EXISTS (SELECT * FROM nw_prod AS entity1 WHERE entity1.discontinued = @qmp0)");
        }

        [Fact]
        public void Normalisation_ReturnsTheSameInstance_WhenNothingChanges()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(1)) };
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));
            SqlRewrites.NormalizeBooleans(select, false).Should().BeSameAs(select);
        }

        [Fact]
        public void Normalisation_LeavesItsInputUntouched_AndLinksChangedColumns()
        {
            var p = new SqlTableSource(Products);
            var select = new SqlSelect(p) { Where = SqlFactory.Column(p, Discontinued) };
            var flag = new SqlResultColumn(SqlFactory.Gt(SqlFactory.Column(p, Price), SqlFactory.Number(1)), "f");
            var name = new SqlResultColumn(SqlFactory.Column(p, ProductName));
            select.Columns.Add(flag);
            select.Columns.Add(name);
            SqlExpr where = select.Where;

            var result = (SqlSelect)SqlRewrites.NormalizeBooleans(select, false);

            result.Should().NotBeSameAs(select);
            select.Where.Should().BeSameAs(where, "the input is not changed");
            select.Columns[0].Should().BeSameAs(flag);
            result.From[0].Source.Should().BeSameAs(p, "the rewritten statement shares the sources");
            result.Columns[0].Should().NotBeSameAs(flag);
            result.Columns[0].Root.Should().BeSameAs(flag);
            result.Columns[1].Should().BeSameAs(name, "an unchanged column is shared");
        }

        // ---- GROUP BY completion ------------------------------------------------------------------------

        private static SqlSelect Grouped(out SqlTableSource p)
        {
            p = new SqlTableSource(Products);
            var select = new SqlSelect(p);
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductCategory)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));
            select.Columns.Add(new SqlResultColumn(SqlFactory.Aggregate(AggFn.Sum, SqlFactory.Column(p, Price)), "s"));
            select.GroupBy.Add(SqlFactory.Column(p, ProductCategory));
            return select;
        }

        [Fact]
        public void GroupBy_IsCompleted_WhereTheDialectNeedsIt()
        {
            SqlSelect select = Grouped(out _);
            new MssqlDbLanguageSpecifics().Generator.Compile(select, Own).Text.Should().EndWith("GROUP BY entity0.categoryID, entity0.productName");
            select.GroupBy.Should().HaveCount(1, "the input is not changed");
            TextOwn(select).Should().EndWith("GROUP BY entity0.categoryID", "the standard dialect does not need it");
        }

        [Fact]
        public void GroupBy_IsLeftAlone_WithoutAGroupByOrAnAggregate()
        {
            SqlSelect select = Grouped(out SqlTableSource p);
            select.GroupBy.Clear();
            var mssql = new MssqlDbLanguageSpecifics();
            SqlRewrites.CompleteGroupBy(select, mssql).Should().BeSameAs(select);

            var noAggregate = new SqlSelect(p);
            noAggregate.Columns.Add(new SqlResultColumn(SqlFactory.Column(p, ProductName)));
            noAggregate.GroupBy.Add(SqlFactory.Column(p, ProductCategory));
            SqlRewrites.CompleteGroupBy(noAggregate, mssql).Should().BeSameAs(noAggregate);

            SqlSelect complete = Grouped(out SqlTableSource q);
            complete.GroupBy.Add(SqlFactory.Column(q, ProductName));
            SqlRewrites.CompleteGroupBy(complete, mssql).Should().BeSameAs(complete, "structurally equal items are found");
        }

        // ---- geometry values ----------------------------------------------------------------------------

        [Fact]
        public void GeometryValues_AreWrappedInTheConstructor()
        {
            TableDescriptor geo = AllEntities.Get<QmsGeo>().TableDescriptor;
            TableDescriptor.ColumnInfo shape = geo[nameof(QmsGeo.Shape)];
            var sqlite = new SqliteDbLanguageSpecifics().Generator;

            var insert = new SqlInsert(new SqlTableSource(geo));
            insert.Values.Add(new SqlAssignment(shape, SqlFactory.Param("shape")));
            sqlite.Compile(insert, Own).Text.Should().Be("INSERT INTO qms_geo (shape) VALUES (ST_GeomFromWKB(@shape, 4326))");
            insert.Values[0].Value.Should().BeOfType<SqlParam>("the input is not changed");

            var target = new SqlTableSource(geo);
            var update = new SqlUpdate(target);
            update.Set.Add(new SqlAssignment(shape, SqlFactory.Value(new byte[] { 1 }, DbType.Binary)));
            sqlite.Compile(update, Own).Text.Should().Be("UPDATE qms_geo SET shape = ST_GeomFromWKB(@qmp0, 4326)");

            var expression = new SqlUpdate(new SqlTableSource(geo));
            expression.Set.Add(new SqlAssignment(shape, new SqlGeoFunction(SqlGeoFunctionId.FromWkb, parameter: SqlFactory.Param("g"), srid: 4326)));
            SqlRewrites.WrapGeometryValues(expression).Should().BeSameAs(expression, "an expression the caller wrote is left as is");
        }
    }
}
