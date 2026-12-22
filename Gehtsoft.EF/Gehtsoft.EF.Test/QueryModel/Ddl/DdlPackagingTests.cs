using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>Phase 3, step 0: the packagings of the standard generator (Phase 3 plan, rule 3).</summary>
    public class DdlPackagingTests
    {
        private static SqlGenerator Standard()
        {
            using var connection = new DummySqlConnection();
            return connection.GetLanguageSpecifics().Generator;
        }

        private static readonly SqlDdlStep[] gSteps =
        {
            new SqlDdlStep("CREATE TABLE t (a INTEGER, b VARCHAR(8) DEFAULT 'x')"),
            new SqlDdlStep("CREATE INDEX t_a ON t(a)"),
        };

        [Fact]
        public void OneCommand_EachStepTerminated_OnItsOwnLine()
        {
            CompiledScript script = Standard().Package(gSteps, SqlScriptPackaging.OneCommand);

            script.Commands.Should().HaveCount(1);
            script.Commands[0].Text.Should().Be("CREATE TABLE t (a INTEGER, b VARCHAR(8) DEFAULT 'x');\r\nCREATE INDEX t_a ON t(a);");
            script.Commands[0].Kind.Should().Be(SqlCommandKind.Ddl);
            script.Commands[0].Parameters.Should().BeEmpty();
        }

        [Fact]
        public void CommandPerStatement_BareStatements()
        {
            CompiledScript script = Standard().Package(gSteps, SqlScriptPackaging.CommandPerStatement);

            script.Commands.Select(c => c.Text).Should().Equal(gSteps[0].Text, gSteps[1].Text);
        }

        [Fact]
        public void BareStatement_NoTerminator()
        {
            Standard().Package(new[] { new SqlDdlStep("CREATE VIEW v AS SELECT 1") }, SqlScriptPackaging.BareStatement)
                .Commands.Single().Text.Should().Be("CREATE VIEW v AS SELECT 1");
        }

        [Fact]
        public void BareStatement_SeveralSteps_OneCommand_LineBreakBetween()
        {
            Standard().Package(gSteps, SqlScriptPackaging.BareStatement).Commands.Single().Text
                .Should().Be("CREATE TABLE t (a INTEGER, b VARCHAR(8) DEFAULT 'x')\r\nCREATE INDEX t_a ON t(a)");
        }

        [Fact]
        public void DirectSteps_TerminatedAndFollowedByLineBreak()
        {
            var steps = new[] { new SqlDdlStep("DELETE FROM a", direct: true), new SqlDdlStep("DELETE FROM b", direct: true) };

            Standard().Package(steps, SqlScriptPackaging.OneCommand).Commands.Single().Text
                .Should().Be("DELETE FROM a;\r\nDELETE FROM b;\r\n");
        }

        [Fact]
        public void IgnoreErrors_TheStandardWritesTheStatement()
        {
            // the standard dialect writes "if exists" into the text; it never ignores errors
            Standard().Package(new[] { new SqlDdlStep("DROP TABLE IF EXISTS t", ignoreErrors: true) }, SqlScriptPackaging.OneCommand)
                .Commands.Single().Text.Should().Be("DROP TABLE IF EXISTS t;");
        }

        [Fact]
        public void CreateView_IsOneBareStep()
        {
            Standard().DdlSteps(new SqlCreateView("v", "SELECT a FROM t")).Select(s => s.Text)
                .Should().Equal("CREATE VIEW v AS SELECT a FROM t");
        }

        [Fact]
        public void IndexKnownByName_CannotBeCreated()
        {
            TableDescriptor table = DdlTestTables.Dictionary(false);
            ((Action)(() => Standard().DdlSteps(new SqlCreateIndex(table, SqlIndex.ByName("x"))))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void DropIndex_GuardedOrBare()
        {
            TableDescriptor table = DdlTestTables.Dictionary(false);
            SqlGenerator generator = Standard();

            generator.DdlSteps(new SqlDropIndex(table, SqlIndex.ByName("x"), true)).Single().Text
                .Should().Be("DROP INDEX IF EXISTS ddl_dict_x ON ddl_dict");
            generator.DdlSteps(new SqlDropIndex(table, SqlIndex.ByName("x"), false)).Single().Text
                .Should().Be("DROP INDEX ddl_dict_x ON ddl_dict");
        }

        [Fact]
        public void CompositeIndex_FieldNotInTable_UsedAsWritten()
        {
            TableDescriptor table = DdlTestTables.Dictionary(false);
            var index = new Gehtsoft.EF.Db.SqlDb.Metadata.CompositeIndex("ix") { "name", "missing" };

            Standard().DdlSteps(new SqlCreateIndex(table, SqlIndex.FromComposite(new SqlTableSource(table), index))).Single().Text
                .Should().Be("CREATE INDEX ddl_dict_ix ON ddl_dict(name, missing)");
            table.Select(c => c.Name).Should().NotContain("missing");
        }

        [Fact]
        public void SpatialIndex_StandardHasNone()
        {
            TableDescriptor.ColumnInfo shape = DdlTestTables.GeometryColumn("shape", false, DdlTestTables.Box("sidx"));
            var g = new TableDescriptor("g", new[] { shape });
            SqlIndex index = SqlIndex.ForSpatial(shape, shape.Geometry.Indexes[0]);

            foreach (Action action in new Action[]
            {
                () => Standard().DdlSteps(new SqlCreateIndex(g, index)),
                () => Standard().DdlSteps(new SqlDropIndex(g, index, false)),
                () => Standard().DdlSteps(new SqlDropColumn(g, shape)),
            })
            {
                action.Should().Throw<Gehtsoft.EF.Db.SqlDb.EfSqlException>()
                    .Which.ErrorCode.Should().Be(Gehtsoft.EF.Db.SqlDb.EfExceptionCode.FeatureNotSupported);
            }
        }
    }
}
