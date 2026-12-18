using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.Metadata;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>
    /// Phase 3, step 1, temporary live differential: on every configured connection the text of today's DDL builder
    /// (from the connection's factory) is compared with the dialect generator's output, whitespace-normalised. No
    /// command is executed. Deleted in step 2, when the builders become facades (Phase 3 plan, step 1).
    /// </summary>
    public class DialectDdlDifferentialTests : IClassFixture<DialectDdlDifferentialTests.Fixture>
    {
        public class Fixture : SqlConnectionFixtureBase
        {
        }

        private readonly Fixture mFixture;
        private readonly ITestOutputHelper mOutput;

        public DialectDdlDifferentialTests(Fixture fixture, ITestOutputHelper output)
        {
            mFixture = fixture;
            mOutput = output;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        /// <summary>Both sides give the same normalised texts, or both throw the same exception type.</summary>
        private void Same(string what, Func<string[]> old, Func<string[]> now)
        {
            string[] oldTexts = null, newTexts = null;
            Exception oldError = null, newError = null;
            try { oldTexts = DdlTestTables.Normalize(old()); } catch (Exception e) { oldError = e; }
            try { newTexts = DdlTestTables.Normalize(now()); } catch (Exception e) { newError = e; }

            if (oldError != null || newError != null)
            {
                mOutput.WriteLine($"{what}: old {oldError?.GetType().Name ?? "ok"}, new {newError?.GetType().Name ?? "ok"}");
                (newError?.GetType()).Should().Be(oldError?.GetType(), $"{what}: {newError?.Message} / {oldError?.Message}");
                if (oldError is EfSqlException oldSql)
                    ((EfSqlException)newError).ErrorCode.Should().Be(oldSql.ErrorCode, what);
                return;
            }
            mOutput.WriteLine($"{what}:");
            foreach (string text in newTexts)
                mOutput.WriteLine("    " + text);
            newTexts.Should().Equal(oldTexts, what);
        }

        private static string[] One(AQueryBuilder builder)
        {
            builder.PrepareQuery();
            return new[] { builder.Query };
        }

        private static string[] Texts(CompiledScript script) => script.Commands.Select(c => c.Text).ToArray();

        [Theory]
        [MemberData(nameof(Connections))]
        public void CreateAndDrop(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            SqlDbLanguageSpecifics specifics = connection.GetLanguageSpecifics();
            SqlGenerator generator = specifics.Generator;

            foreach (bool boolDefault in new[] { false, true })
            {
                TableDescriptor dictionary = DdlTestTables.Dictionary(boolDefault);
                TableDescriptor main = DdlTestTables.Main(dictionary, specifics.DbName, specifics.SupportFunctionsInIndexes);
                Same($"create (bool default {boolDefault})",
                    () => { var b = connection.GetCreateTableBuilder(dictionary); b.AddTable(main); return One(b); },
                    () => Texts(generator.CompileDdl(new SqlDdlStatement[] { new SqlCreateTable(dictionary), new SqlCreateTable(main) }, SqlScriptPackaging.OneCommand)));
                Same("drop",
                    () => { var b = connection.GetDropTableBuilder(main); b.AddTable(dictionary); return One(b); },
                    () => Texts(generator.CompileDdl(new SqlDdlStatement[] { new SqlDropTable(main), new SqlDropTable(dictionary) }, SqlScriptPackaging.OneCommand)));
            }

            TableDescriptor functions = DdlTestTables.Main(DdlTestTables.Dictionary(false), functionIndex: true);
            Same("create with a function index",
                () => One(connection.GetCreateTableBuilder(functions)),
                () => Texts(generator.CompileDdl(new SqlCreateTable(functions), SqlScriptPackaging.OneCommand)));

            TableDescriptor json = DdlTestTables.Json();
            Same("create json",
                () => One(connection.GetCreateTableBuilder(json)),
                () => Texts(generator.CompileDdl(new SqlCreateTable(json), SqlScriptPackaging.OneCommand)));

            TableDescriptor geo = DdlTestTables.Geometry();
            Same("create geometry",
                () => One(connection.GetCreateTableBuilder(geo)),
                () => Texts(generator.CompileDdl(new SqlCreateTable(geo), SqlScriptPackaging.OneCommand)));
            Same("drop geometry",
                () => One(connection.GetDropTableBuilder(geo)),
                () => Texts(generator.CompileDdl(new SqlDropTable(geo), SqlScriptPackaging.OneCommand)));
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void IndexesAndViews(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            SqlDbLanguageSpecifics specifics = connection.GetLanguageSpecifics();
            SqlGenerator generator = specifics.Generator;
            TableDescriptor main = DdlTestTables.Main(DdlTestTables.Dictionary(false));

            var indexes = new List<CompositeIndex>
            {
                new CompositeIndex("idx") { { "title", SortDir.Desc }, "amount", "nocolumn" },
                new CompositeIndex("fidx") { { SqlFunctionId.Upper, "title" } },
            };
            foreach (CompositeIndex index in indexes)
            {
                Same("create index " + index.Name,
                    () => One(connection.GetCreateIndexBuilder(main, index)),
                    () => Texts(generator.CompileDdl(new SqlCreateIndex(main, SqlIndex.FromComposite(new SqlTableSource(main), index)), SqlScriptPackaging.OneCommand)));
            }

            TableDescriptor json = DdlTestTables.Json();
            CompositeIndex jsonIndex = CompositeIndex.ForJson("data_name", "data", "$.name", System.Data.DbType.String);
            Same("create json index",
                () => One(connection.GetCreateIndexBuilder(json, jsonIndex)),
                () => Texts(generator.CompileDdl(new SqlCreateIndex(json, SqlIndex.FromComposite(new SqlTableSource(json), jsonIndex)), SqlScriptPackaging.OneCommand)));

            Same("drop index",
                () => One(connection.GetDropIndexBuilder(main, "idx")),
                () => Texts(generator.CompileDdl(new SqlDropIndex(main, SqlIndex.ByName("idx"), true), SqlScriptPackaging.OneCommand)));

            var select = connection.GetSelectQueryBuilder(main);
            select.AddToResultset(main["title"]);
            select.PrepareQuery();
            Same("create view",
                () => One(connection.GetCreateViewBuilder("v_ddl", select)),
                () => Texts(generator.CompileDdl(new SqlCreateView("v_ddl", select.Query), SqlScriptPackaging.BareStatement)));
            Same("drop view",
                () => One(connection.GetDropViewBuilder("v_ddl")),
                () => Texts(generator.CompileDdl(new SqlDropView("v_ddl"), SqlScriptPackaging.OneCommand)));
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void Alter(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            SqlGenerator generator = connection.GetLanguageSpecifics().Generator;

            TableDescriptor dictionary = DdlTestTables.Dictionary(false);
            TableDescriptor main = DdlTestTables.Main(dictionary);
            var added = DdlTestTables.AddedColumns(dictionary).ToList();
            added.Add(DdlTestTables.GeometryColumn("shape2", true, DdlTestTables.Box("shape2_sidx")));
            added.Add(new TableDescriptor.ColumnInfo { Name = "sdef", DbType = System.Data.DbType.String, Size = 8, DefaultValue = "abc" });
            added.Add(new TableDescriptor.ColumnInfo { Name = "bdef", DbType = System.Data.DbType.Boolean, DefaultValue = true });
            added.Add(new TableDescriptor.ColumnInfo { Name = "uniq", DbType = System.Data.DbType.Int32, Nullable = true, Unique = true });
            added.Add(new TableDescriptor.ColumnInfo { Name = "ufk", DbType = System.Data.DbType.Int32, Nullable = true, Unique = true, ForeignTable = dictionary });
            added.Add(new TableDescriptor.ColumnInfo { Name = "selfref", DbType = System.Data.DbType.Int32, Nullable = true, ForeignTable = main });
            var autoincrement = new TableDescriptor.ColumnInfo { Name = "seq", DbType = System.Data.DbType.Int32, Autoincrement = true };

            Same("alter add",
                () => { var b = connection.GetAlterTableQueryBuilder(); b.SetTable(main, added.ToArray(), null); return b.GetQueries(); },
                () => Texts(generator.CompileDdl(added.Select(c => new SqlAddColumn(main, c)), SqlScriptPackaging.CommandPerStatement)));

            TableDescriptor geo = DdlTestTables.Geometry();
            var dropped = new[] { main["ratio"], main["dict"], main["title"], main["parent"], main["id"] };
            Same("alter drop",
                () => { var b = connection.GetAlterTableQueryBuilder(); b.SetTable(main, null, dropped); return b.GetQueries(); },
                () => Texts(generator.CompileDdl(dropped.Select(c => new SqlDropColumn(main, c)), SqlScriptPackaging.CommandPerStatement)));
            Same("alter drop geometry",
                () => { var b = connection.GetAlterTableQueryBuilder(); b.SetTable(geo, null, new[] { geo["shape"] }); return b.GetQueries(); },
                () => Texts(generator.CompileDdl(new SqlDropColumn(geo, geo["shape"]), SqlScriptPackaging.CommandPerStatement)));
            Same("alter add autoincrement",
                () => { var b = connection.GetAlterTableQueryBuilder(); b.SetTable(main, new[] { autoincrement }, null); return b.GetQueries(); },
                () => Texts(generator.CompileDdl(new SqlAddColumn(main, autoincrement), SqlScriptPackaging.CommandPerStatement)));

            SpatialIndexDefinition box = geo["shape"].Geometry.Indexes[0];
            Same("spatial index create",
                () => connection.GetAlterTableQueryBuilder().GetCreateSpatialIndexQueries(geo, geo["shape"], box),
                () => Texts(generator.CompileDdl(new SqlCreateIndex(geo, SqlIndex.ForSpatial(geo["shape"], box)), SqlScriptPackaging.CommandPerStatement)));
            Same("spatial index drop",
                () => connection.GetAlterTableQueryBuilder().GetDropSpatialIndexQueries(geo, geo["shape"], box),
                () => Texts(generator.CompileDdl(new SqlDropIndex(geo, SqlIndex.ForSpatial(geo["shape"], box), false), SqlScriptPackaging.CommandPerStatement)));
            SpatialIndexDefinition noBox = DdlTestTables.NoBox("nobox");
            Same("spatial index without a box",
                () => connection.GetAlterTableQueryBuilder().GetCreateSpatialIndexQueries(geo, geo["shape"], noBox),
                () => Texts(generator.CompileDdl(new SqlCreateIndex(geo, SqlIndex.ForSpatial(geo["shape"], noBox)), SqlScriptPackaging.CommandPerStatement)));

            AlterTableQueryBuilder builder = connection.GetAlterTableQueryBuilder();
            foreach (TableDescriptor.ColumnInfo column in main.Concat(added))
                generator.NeedsIndex(column).Should().Be(builder.NeedIndex(column), column.Name);
        }
    }
}
