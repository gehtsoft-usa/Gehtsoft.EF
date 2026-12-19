using System;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

using Vt = Gehtsoft.EF.Db.SqlDb.EntityQueries.DynamicPropertyValueType;

namespace Gehtsoft.EF.Test.QueryModel.DynamicProps
{
    /// <summary>
    /// Phase 5 step 1 (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md, rules 2 to 4): a dynamic property is a logical node
    /// the generator never renders; the lowering, run first when a marked statement is compiled, makes it a join or a
    /// subquery and never changes the statement it is given.
    /// </summary>
    public sealed class DynamicPropertyLoweringTests
    {
        private sealed class DialectConnection : DummySqlConnection
        {
            private readonly SqlDbLanguageSpecifics mSpecifics;

            public DialectConnection(SqlDbLanguageSpecifics specifics) => mSpecifics = specifics;

            public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mSpecifics ?? base.GetLanguageSpecifics();
        }

        private static DialectConnection Dialect(string name)
        {
            switch (name)
            {
                case "mssql": return new DialectConnection(new MssqlDbLanguageSpecifics());
                case "oracle": return new DialectConnection(new OracleDbLanguageSpecifics());
                case "pgsql": return new DialectConnection(new PostgresDbLanguageSpecifics());
                case "sqlite": return new DialectConnection(new SqliteDbLanguageSpecifics());
                case "mysql8": return new DialectConnection(new MySql8LanguageSpecifics());
                case "mariadb": return new DialectConnection(new MariaDbLanguageSpecifics());
                default: return new DialectConnection(null);
            }
        }

        public static TheoryData<string> Dialects => new TheoryData<string> { "standard", "mssql", "oracle", "pgsql", "sqlite", "mysql8", "mariadb" };

        private static SelectEntitiesQueryBase Owners(SqlDbConnection connection)
        {
            var query = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            query.AddToResultset(nameof(QmdpOwner.Id));
            return query;
        }

        // the statement of the query as it is now: the condition started last is added first, as a compile does
        private static SqlSelect Built(SelectEntitiesQueryBase query)
        {
            query.Where.SetCurrentSingleEntityQueryConditionBuilder(null);
            query.Having.SetCurrentSingleEntityQueryConditionBuilder(null);
            return query.SelectBuilder.BuildStatement(true);
        }

        private static SqlGenerator Generator(SqlDbConnection connection) => connection.GetLanguageSpecifics().Generator;

        private static int Count<T>(SqlStatement statement) where T : SqlExpr =>
            SqlWalk.AllExpressions(statement).OfType<T>().Count();

        [Fact]
        public void TheGenerator_Throws_OnAPropertyOfAStatementNotLowered()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");

            SqlSelect statement = Built(query);
            statement.NeedsLowering.Should().BeTrue();
            statement.NeedsLowering = false;

            Action compile = () => Generator(connection).Compile(statement);
            compile.Should().Throw<InvalidOperationException>().WithMessage("*'color'*not lowered*");
        }

        [Fact]
        public void AQuery_WithoutAProperty_IsNotMarked()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.Property(nameof(QmdpOwner.Name)).Eq("a");
            Built(query).NeedsLowering.Should().BeFalse();
        }

        [Fact]
        public void TheLowering_DoesNotChangeTheStatement_AndCompilesTheSameTextTwice()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            query.Where.DynamicPropertyOf<QmdpOwner>("size").Gt(1);
            query.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "c");
            query.AddDynamicPropertyToOrderBy<QmdpOwner>("weight", Vt.Real);

            SqlSelect statement = Built(query);
            int from = statement.From.Count;
            SqlExpr where = statement.Where;
            SqlResultColumn[] columns = statement.Columns.ToArray();
            int references = Count<SqlDynamicPropertyRef>(statement);

            // every lowering makes sources of its own; their placeholders resolve to the same names
            string first = QueryNames.Resolve(Generator(connection).Compile(statement).Text);
            string second = QueryNames.Resolve(Generator(connection).Compile(statement).Text);

            second.Should().Be(first);
            statement.From.Count.Should().Be(from);
            statement.Where.Should().BeSameAs(where);
            statement.Columns.Should().Equal(columns);
            Count<SqlDynamicPropertyRef>(statement).Should().Be(references);

            query.PrepareQuery();
            string prepared = query.Query.CommandText;
            query.PrepareQuery();
            query.Query.CommandText.Should().Be(prepared);
        }

        [Fact]
        public void APropertyOnlyComparedInTheWhere_IsASubquery_AndOneReadElsewhere_IsJoinedOnce()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            // compared only: a subquery
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            // compared and ordered by: one join, the comparison reads the joined column
            query.Where.DynamicPropertyOf<QmdpOwner>("size").Gt(1);
            query.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);
            query.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.Integer, "s");

            SqlSelect statement = Built(query);
            var lowered = (SqlSelect)DynamicPropertyLowering.Lower(statement);

            Count<SqlDynamicPropertyRef>(lowered).Should().Be(0);
            lowered.From.Should().HaveCount(statement.From.Count + 1);
            lowered.From.Last().JoinType.Should().Be(TableJoinType.Left);
            SqlWalk.Expressions(lowered.Where).OfType<SqlIn>().Should().ContainSingle();
            lowered.From.Take(statement.From.Count).Should().Equal(statement.From);
        }

        [Fact]
        public void TwoTypesOfOneProperty_AreTwoJoins()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.Integer, "i");
            query.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.String, "s");
            query.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);

            SqlSelect statement = Built(query);
            var lowered = (SqlSelect)DynamicPropertyLowering.Lower(statement);
            lowered.From.Should().HaveCount(statement.From.Count + 2);
        }

        [Fact]
        public void AResultColumn_ThatReadsAProperty_IsACopyLinkedToTheBuilderColumn()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "c");

            SqlSelect statement = Built(query);
            var lowered = (SqlSelect)DynamicPropertyLowering.Lower(statement);

            lowered.Columns[0].Should().BeSameAs(statement.Columns[0]);
            lowered.Columns[1].Should().NotBeSameAs(statement.Columns[1]);
            lowered.Columns[1].Root.Should().BeSameAs(statement.Columns[1]);
            lowered.Columns[1].Decoder.Should().BeSameAs(statement.Columns[1].Decoder);
        }

        [Fact]
        public void TheValue_IsOneNode_InTheLoweredComparison()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");

            SqlSelect statement = Built(query);
            SqlValue value = SqlWalk.Expressions(statement.Where).OfType<SqlValue>().Single();
            var reference = SqlWalk.Expressions(statement.Where).OfType<SqlDynamicPropertyRef>().Single();

            var first = (SqlSelect)DynamicPropertyLowering.Lower(statement);
            var second = (SqlSelect)DynamicPropertyLowering.Lower(statement);
            foreach (SqlSelect lowered in new[] { first, second })
            {
                var inner = (SqlSelect)SqlWalk.Expressions(lowered.Where).OfType<SqlSubquery>().Single().Query;
                SqlValue[] values = SqlWalk.Expressions(inner.Where).OfType<SqlValue>().ToArray();
                values.Should().Contain(v => ReferenceEquals(v, value));
                values.Should().Contain(v => ReferenceEquals(v, reference.NameValue));
            }
        }

        [Fact]
        public void TheAbsenceCheck_IsAPlainCondition_ThatNeedsNoLowering()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.DynamicPropertyOf<QmdpOwner>("color").IsNull();
            query.Where.AndNot().DynamicPropertyOf<QmdpOwner>("size").NotNull();

            SqlSelect statement = Built(query);
            statement.NeedsLowering.Should().BeFalse();
            Count<SqlDynamicPropertyRef>(statement).Should().Be(0);
            SqlIn[] checks = SqlWalk.Expressions(statement.Where).OfType<SqlIn>().ToArray();
            checks.Select(c => c.Negated).Should().Equal(true, false);
            Generator(connection).Compile(statement).Text.Should().Contain("NOT IN (SELECT");
        }

        [Fact]
        public void AConditionReadAlone_IsItsSubqueries()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "c");
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");

            // the text of the condition alone does not know the join of the statement
            query.Where.ToString().Should().Contain("IN (SELECT");
        }

        [Fact]
        public void AHavingReadAlone_ReadsThePropertyAsAScalarSubquery()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.HavingDynamicPropertyOf<QmdpOwner>("size", Vt.Integer).Sum().Gt(1);

            query.Having.ToString().Should().MatchRegex(@"^SUM\(\(SELECT .+\)\) > ");
        }

        [Fact]
        public void InAnUpdateOrADelete_APropertyOutsideAComparison_Throws()
        {
            using var connection = new DummySqlConnection();
            using var select = Owners(connection);
            select.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);
            SqlExpr reference = Built(select).OrderBy[0].Expression;
            reference.Should().BeOfType<SqlDynamicPropertyRef>();

            var target = new SqlTableSource(AllEntities.Get(typeof(QmdpOwner)).TableDescriptor);
            var delete = new SqlDelete(target) { Where = new SqlIsNull(reference), NeedsLowering = true };
            Action lower = () => DynamicPropertyLowering.Lower(delete);
            lower.Should().Throw<InvalidOperationException>().WithMessage("*DELETE*");

            var update = new SqlUpdate(target) { Where = new SqlIsNull(reference), NeedsLowering = true };
            lower = () => DynamicPropertyLowering.Lower(update);
            lower.Should().Throw<InvalidOperationException>().WithMessage("*UPDATE*");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void AMarkedSelect_AsTheSourceOfAnInsert_IsLowered(string dialect)
        {
            // Oracle adds the sequence to a copy of the source before the source is rendered
            using var connection = Dialect(dialect);
            using var select = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            select.AddToResultset(nameof(QmdpOwner.Name));
            select.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            using var insert = connection.GetInsertSelectEntityQuery<QmdpItem>(select, false, new[] { nameof(QmdpItem.Title) });
            insert.PrepareQuery();
            insert.Query.CommandText.Should().Contain("qmdp_owner_props");
        }

        [Theory]
        [MemberData(nameof(Dialects))]
        public void MarkedSelects_AsThePartsOfAUnion_AreLowered(string dialect)
        {
            using var connection = Dialect(dialect);
            // a union names its columns by the aliases of its first part
            using var first = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            first.AddToResultset(nameof(QmdpOwner.Id), "id");
            first.AddToResultset(nameof(QmdpOwner.Name), "v");
            first.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            using var second = connection.GetSelectEntitiesQueryBase<QmdpOwner>();
            second.AddToResultset(nameof(QmdpOwner.Id), "id");
            second.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "v");
            Built(first);
            Built(second);

            UnionQueryBuilder union = connection.GetUnionQueryBuilder(first.SelectBuilder);
            union.AddQuery(second.SelectBuilder, false);
            union.PrepareQuery();
            union.Query.Should().Contain("IN (SELECT").And.Contain("LEFT JOIN");

            SqlStatement compiled = SqlCloner.Clone(union.EmbeddedStatement());
            Action clone = () => Generator(connection).Compile(compiled);
            clone.Should().NotThrow();
        }

        [Fact]
        public void AClonedStatement_IsLowered_AsTheOriginal()
        {
            using var connection = new DummySqlConnection();
            using var query = Owners(connection);
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            query.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);

            SqlSelect statement = Built(query);
            SqlSelect clone = SqlCloner.Clone(statement);
            clone.NeedsLowering.Should().BeTrue();
            QueryNames.Resolve(Generator(connection).Compile(clone).Text)
                .Should().Be(QueryNames.Resolve(Generator(connection).Compile(statement).Text));
        }

        [Fact]
        public void APropertyInAMultiDelete_IsASubqueryOnTheTarget()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetMultiDeleteEntityQuery<QmdpOwner>();
            query.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
            query.PrepareQuery();
            query.Builder.NeedsLowering.Should().BeTrue();
            query.Query.CommandText.Should().Contain("IN (SELECT");
        }
    }
}
