using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Schema;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>
    /// Phase 4 step 2 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the conditions of an entity query are built as
    /// expressions of the model, not as text. The text golden cannot tell the two apart, so the shapes are pinned here.
    /// </summary>
    public class EntityConditionShapeTests
    {
        // the condition being written is pushed when the next one starts or the query is prepared; push it now
        private static SqlExpr WhereOf(ConditionEntityQueryBase query)
        {
            query.Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            return query.Where.BaseWhere.ConditionBuilder.Expression;
        }

        [Fact]
        public void APropertySide_OfASelect_IsAColumnReference()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery(typeof(QmsMain));
            query.Where.Property(nameof(QmsMain.IntValue)).Eq().Parameter("p");

            var comparison = WhereOf(query).Should().BeOfType<SqlBinary>().Subject;
            comparison.Op.Should().Be(SqlBinaryOp.Eq);
            comparison.Left.Should().BeOfType<SqlColumnRef>().Which.Column.PropertyAccessor.Name.Should().Be(nameof(QmsMain.IntValue));
            comparison.Right.Should().BeOfType<SqlParam>().Which.Name.Should().Be("p");
        }

        [Fact]
        public void AJoinedPath_IsAReferenceToTheJoinedTable()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery(typeof(QmsMain));
            query.Where.Property($"{nameof(QmsMain.Dict)}.{nameof(QmsDict.Code)}").IsNull();

            var isNull = WhereOf(query).Should().BeOfType<SqlIsNull>().Subject;
            var reference = isNull.Children.Single().Should().BeOfType<SqlColumnRef>().Subject;
            reference.Column.Table.Name.Should().Be("qms_dict");
        }

        [Fact]
        public void AFunctionWrap_IsACall()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery(typeof(QmsMain));
            query.Where.Property(nameof(QmsMain.RealValue)).Round(2).Le().Parameter("p");

            var comparison = WhereOf(query).Should().BeOfType<SqlBinary>().Subject;
            var call = comparison.Left.Should().BeOfType<SqlCall>().Subject;
            call.Function.Should().Be(SqlFunctionId.Round);
            call.Arguments.Should().HaveCount(2);
            call.Arguments[0].Should().BeOfType<SqlColumnRef>();
            call.Arguments[1].Should().BeOfType<SqlLiteral>();
        }

        [Fact]
        public void TheParameterList_IsAListOfParameters()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery(typeof(QmsMain));
            query.Where.Property(nameof(QmsMain.IntValue)).In().Parameters(new[] { "a", "b" });

            var list = WhereOf(query).Should().BeOfType<SqlIn>().Subject.Children.OfType<SqlValueList>().Single();
            list.Children.Should().AllBeOfType<SqlParam>().And.HaveCount(2);
        }

        [Fact]
        public void TheOnClause_OfAnAddedEntity_IsBuiltFromReferences()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQueryBase(typeof(QmsMain));
            query.AddToResultset(nameof(QmsMain.Id));
            query.AddEntity(typeof(QmsDict), TableJoinType.Left, typeof(QmsMain), 0, nameof(QmsMain.Dict), CmpOp.Eq, typeof(QmsDict), 0, nameof(QmsDict.Id));

            var on = query.SelectBuilder.Entities.Last().On.Expression.Should().BeOfType<SqlBinary>().Subject;
            on.Left.Should().BeOfType<SqlColumnRef>();
            on.Right.Should().BeOfType<SqlColumnRef>();
        }

        [Fact]
        public void TheRawText_OfTheCaller_StaysText()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery(typeof(QmsMain));
            query.Where.Add(LogOp.And, "1 = 1");

            WhereOf(query).Should().BeOfType<SqlTransitionalText>();
        }

        // The low-level update and delete builders give a reference to their target (Phase 4, step 4), so a property
        // side of a multi-row update or delete is a reference to the target's source, which a select can share.
        [Fact]
        public void APropertySide_OfAMultiDelete_IsAReferenceToTheTarget()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery(typeof(QmsDict));
            query.Where.Property(nameof(QmsDict.Code)).Eq().Parameter("p");

            var comparison = WhereOf(query).Should().BeOfType<SqlBinary>().Subject;
            var reference = comparison.Left.Should().BeOfType<SqlColumnRef>().Subject;
            reference.Source.Table.Name.Should().Be("qms_dict");
            query.Where.ToString().Should().StartWith("qms_dict.");
        }
    }
}
