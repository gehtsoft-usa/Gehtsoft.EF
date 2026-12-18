using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>
    /// Phase 3, step 0: the standard generator's DDL against the base DDL builders, while both exist. Temporary:
    /// deleted in step 2, when the builders become facades of the generator (Phase 3 plan, step 0).
    /// </summary>
    public class StandardDdlParityTests
    {
        private static string Old(AQueryBuilder builder)
        {
            builder.PrepareQuery();
            return DdlTestTables.Normalize(builder.Query);
        }

        private static string New(SqlGenerator generator, params SqlDdlStatement[] operations) =>
            DdlTestTables.Normalize(generator.CompileDdl(operations, SqlScriptPackaging.OneCommand).Commands.Single().Text);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CreateTable(bool functions)
        {
            using var connection = new DummySqlConnection();
            connection.DummyDbSpecifics.SupportFunctionsInIndexesSpec = functions;
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;
            TableDescriptor dictionary = DdlTestTables.Dictionary(false);
            TableDescriptor main = DdlTestTables.Main(dictionary, "dummy", functions);

            var builder = connection.GetCreateTableBuilder(dictionary);
            builder.AddTable(main);

            New(generator, new SqlCreateTable(dictionary), new SqlCreateTable(main)).Should().Be(Old(builder));
        }

        [Fact]
        public void CreateTable_UnsupportedFunctionIndex_Throws()
        {
            using var connection = new DummySqlConnection();
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;
            TableDescriptor main = DdlTestTables.Main(DdlTestTables.Dictionary(false), functionIndex: true);

            ((Action)(() => connection.GetCreateTableBuilder(main).PrepareQuery())).Should().Throw<EfSqlException>();
            ((Action)(() => New(generator, new SqlCreateTable(main)))).Should().Throw<EfSqlException>()
                .Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
        }

        [Fact]
        public void CreateTable_JsonAndGeometry_NotSupported()
        {
            using var connection = new DummySqlConnection();
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;

            foreach (TableDescriptor table in new[] { DdlTestTables.Json(), DdlTestTables.Geometry() })
            {
                ((Action)(() => connection.GetCreateTableBuilder(table).PrepareQuery())).Should().Throw<EfSqlException>();
                ((Action)(() => New(generator, new SqlCreateTable(table)))).Should().Throw<EfSqlException>()
                    .Which.ErrorCode.Should().Be(EfExceptionCode.FeatureNotSupported);
            }
        }

        [Fact]
        public void DropTable()
        {
            using var connection = new DummySqlConnection();
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;
            TableDescriptor dictionary = DdlTestTables.Dictionary(false);
            TableDescriptor main = DdlTestTables.Main(dictionary);

            var builder = connection.GetDropTableBuilder(main);
            builder.AddTable(dictionary);

            New(generator, new SqlDropTable(main), new SqlDropTable(dictionary)).Should().Be(Old(builder));
        }

        [Fact]
        public void CreateAndDropIndex()
        {
            using var connection = new DummySqlConnection();
            connection.DummyDbSpecifics.SupportFunctionsInIndexesSpec = true;
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;
            TableDescriptor main = DdlTestTables.Main(DdlTestTables.Dictionary(false));
            var index = new CompositeIndex("idx") { { "title", SortDir.Desc }, { SqlFunctionId.Abs, "amount" }, "nocolumn" };

            New(generator, new SqlCreateIndex(main, SqlIndex.FromComposite(new SqlTableSource(main), index)))
                .Should().Be(Old(connection.GetCreateIndexBuilder(main, index)));
            New(generator, new SqlDropIndex(main, SqlIndex.ByName("idx"), true))
                .Should().Be(Old(connection.GetDropIndexBuilder(main, "idx")));
        }

        [Fact]
        public void View()
        {
            using var connection = new DummySqlConnection();
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;
            TableDescriptor main = DdlTestTables.Main(DdlTestTables.Dictionary(false));
            var select = connection.GetSelectQueryBuilder(main);
            select.AddToResultset(main["title"]);
            select.PrepareQuery();

            New(generator, new SqlCreateView("v_main", select.Query)).Should().Be(Old(connection.GetCreateViewBuilder("v_main", select)));
            New(generator, new SqlDropView("v_main")).Should().Be(Old(connection.GetDropViewBuilder("v_main")));
        }

        [Fact]
        public void Alter()
        {
            using var connection = new DummySqlConnection();
            SqlDbLanguageSpecifics specifics = connection.GetLanguageSpecifics();
            SqlGenerator generator = specifics.Generator;
            TableDescriptor dictionary = DdlTestTables.Dictionary(false);
            TableDescriptor main = DdlTestTables.Main(dictionary);
            TableDescriptor.ColumnInfo[] added = DdlTestTables.AddedColumns(dictionary);
            TableDescriptor.ColumnInfo[] dropped = { main["ratio"], main["dict"], main["title"] };

            var builder = new AlterTableQueryBuilder(specifics);
            builder.SetTable(main, added, dropped);
            string[] old = DdlTestTables.Normalize(builder.GetQueries());

            var operations = dropped.Select(c => (SqlDdlStatement)new SqlDropColumn(main, c))
                .Concat(added.Select(c => new SqlAddColumn(main, c)));
            string[] now = DdlTestTables.Normalize(generator.CompileDdl(operations, SqlScriptPackaging.CommandPerStatement).Commands.Select(c => c.Text));

            now.Should().Equal(old);
            foreach (TableDescriptor.ColumnInfo column in main.Concat(added))
                generator.NeedsIndex(column).Should().Be(builder.NeedIndex(column), column.Name);
        }

        [Fact]
        public void Alter_Geometry_NotSupported()
        {
            using var connection = new DummySqlConnection();
            connection.DummyDbSpecifics.SupportsGeometrySpec = true;
            SqlDbLanguageSpecifics specifics = connection.GetLanguageSpecifics();
            TableDescriptor geo = DdlTestTables.Geometry();

            var builder = new AlterTableQueryBuilder(specifics);
            builder.SetTable(geo, new[] { geo["shape"] }, null);
            ((Action)(() => builder.GetQueries())).Should().Throw<EfSqlException>();
            ((Action)(() => specifics.Generator.CompileDdl(new SqlAddColumn(geo, geo["shape"]), SqlScriptPackaging.CommandPerStatement)))
                .Should().Throw<EfSqlException>();
        }
    }
}
