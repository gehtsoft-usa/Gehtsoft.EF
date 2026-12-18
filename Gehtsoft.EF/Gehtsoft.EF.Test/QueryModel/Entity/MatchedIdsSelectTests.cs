using System.Data;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>
    /// Phase 4 step 4 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the multi-row delete and update of an owner of
    /// dynamic properties read the matched ids with a select that references the owner condition instead of copying
    /// its text. The select takes the target of the owner statement as its source and the condition's nodes as they
    /// are; a value node written twice in one command is one parameter.
    /// </summary>
    public class MatchedIdsSelectTests
    {
        private static (ConditionBuilder Where, SelectQueryBuilder Ids) Build(DummySqlConnection connection, MultiDeleteEntityQuery query)
        {
            query.Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            ConditionBuilder ownerWhere = query.Where.BaseWhere.ConditionBuilder;
            return (ownerWhere, DynamicPropertiesSaver.BuildMatchedIdsSelect(connection, AllEntities.Get(typeof(QmmvOwner)), ownerWhere));
        }

        [Fact]
        public void TheSelect_TakesTheTargetOfTheOwnerStatement()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmmvOwner));
            query.Where.Property(nameof(QmmvOwner.Name)).Eq().Value("a");

            var (ownerWhere, ids) = Build(connection, query);
            SqlSelect statement = ids.BuildStatement(false);

            var target = ((SingleTableQueryWithWhereBuilder)ownerWhere.InfoProvider).Target;
            statement.From.Should().ContainSingle();
            statement.From[0].Source.Should().BeSameAs(target);
            var reference = SqlWalk.Expressions(statement.Where).OfType<SqlColumnRef>().Single();
            reference.Source.Should().BeSameAs(target);
        }

        [Fact]
        public void TheSelect_HoldsTheSameValueNode_NotACopy()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmmvOwner));
            query.Where.Property(nameof(QmmvOwner.Name)).Eq().Value("a");

            var (ownerWhere, ids) = Build(connection, query);

            SqlValue inOwner = SqlWalk.Expressions(ownerWhere.Expression).OfType<SqlValue>().Single();
            SqlValue inSelect = SqlWalk.Expressions(ids.BuildStatement(false).Where).OfType<SqlValue>().Single();
            inSelect.Should().BeSameAs(inOwner);
        }

        [Fact]
        public void EachCommand_BindsTheValue_UnderTheNameItsOwnTextUses()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmmvOwner));
            query.Where.Property(nameof(QmmvOwner.Name)).Eq().Value("a");

            var (_, ids) = Build(connection, query);
            ids.PrepareQuery();

            CompiledParameter value = ids.Compiled.Parameters.Single(p => p.HasValue);
            value.Value.Should().Be("a");
            ids.Query.Should().Contain(value.Name);

            using var executable = connection.GetQuery(ids);
            executable.GetParamValue<string>(value.Name).Should().Be("a");
        }

        // The shared target is named by its table, so the select aliases the table by its own name (the text of the
        // owner condition, a caller's raw text included, reads "table.column" there as in the owner statement).
        [Fact]
        public void TheSelect_NamesTheTargetByItsTable()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmmvOwner));
            query.Where.Property(nameof(QmmvOwner.Name)).Eq().Value("a");

            var (_, ids) = Build(connection, query);
            ids.PrepareQuery();

            ids.Query.Should().MatchRegex(@"^SELECT qmmv_owner\.id FROM qmmv_owner (AS )?qmmv_owner WHERE qmmv_owner\.name = @\{__ef_qmp\d+\}$");
        }

        [Fact]
        public void AValueNode_WrittenTwice_IsOneParameter()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmmvOwner));
            query.Where.Property(nameof(QmmvOwner.Name)).Eq().Value("a");

            var (_, ids) = Build(connection, query);
            SqlSelect statement = ids.BuildStatement(false);
            SqlColumnRef name = SqlWalk.Expressions(statement.Where).OfType<SqlColumnRef>().Single();
            var value = new SqlValue("b", DbType.String);
            statement.Where = SqlFactory.Or(SqlFactory.Eq(name, value), SqlFactory.Like(name, value));

            CompiledCommand command = connection.GetLanguageSpecifics().Generator.Compile(statement, SqlCompileOptions.Entity);

            command.Parameters.Where(p => p.HasValue).Should().ContainSingle();
        }
    }
}
