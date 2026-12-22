using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Model
{
    /// <summary>
    /// The contracts between the layers (CLAUDE/QUERY_MODEL/REVIEW.md, section 2): the marks of a statement travel as a
    /// whole, a logical node brings its own pass, a reference says its expression, and the parts of one command are
    /// compiled with the options given to them.
    /// </summary>
    public class LayeringTests
    {
        // a logical node of a layer the library knows nothing about: it stands for a price
        private sealed class Marker : SqlLoweredExpr, ISqlLowering
        {
            private readonly SqlExpr mActual;

            public Marker(SqlExpr actual) => mActual = actual;

            internal override ISqlLowering Lowering => this;
            internal override string Description => "marker";
            internal override DbType? DbType => mActual.DbType;
            internal override IEnumerable<SqlExpr> Children => Array.Empty<SqlExpr>();
            internal override SqlExpr MapChildren(Func<SqlExpr, SqlExpr> map) => this;
            private protected override bool EqualsNode(SqlExpr other) => ReferenceEquals(this, other);
            private protected override int HashNode() => 1;

            public SqlStatement Lower(SqlStatement statement) => SqlRewrites.MapExpressions(statement, (e, _) => LowerCondition(e));

            public SqlExpr LowerCondition(SqlExpr condition) => condition is Marker m ? m.mActual : condition.MapChildren(LowerCondition);
        }

        private static SelectQueryBuilder SelectWithMarker(DummySqlConnection connection)
        {
            SelectQueryBuilder select = connection.GetSelectQueryBuilder(Products);
            select.AddToResultset(ProductName);
            select.Where.Expression(new Marker(select.Column(Price))).Gt().Parameter("min");
            return select;
        }

        [Fact]
        public void ALogicalNode_IsLoweredByThePassItNames()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder select = SelectWithMarker(connection);
            select.NeedsLowering = true;
            select.PrepareQuery();
            select.Query.Should().Contain($"WHERE entity0.{Price.Name} > @min");
        }

        [Fact]
        public void ALogicalNode_OfAStatementNotMarked_IsAnError()
        {
            using var connection = new DummySqlConnection();
            SelectQueryBuilder select = SelectWithMarker(connection);
            ((Action)select.PrepareQuery).Should().Throw<InvalidOperationException>().WithMessage("*marker*not lowered*");
        }

        [Fact]
        public void ALogicalNode_OfAConditionReadAlone_IsLowered()
        {
            using var connection = new DummySqlConnection();
            SelectWithMarker(connection).Where.ToString().Should().Be($"entity0.{Price.Name} > @min");
        }

        // an owner table described by hand: no entity, no AllEntities
        private static TableDescriptor OwnerTable() => new TableDescriptor("plain_owner", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo { Name = "title", DbType = DbType.String, Size = 32 },
        });

        private static SqlDynamicPropertyRef Color(QueryWithWhereBuilder builder, TableDescriptor owner, TableDescriptor side)
        {
            builder.NeedsLowering = true;
            return new SqlDynamicPropertyRef(builder.Column(owner.PrimaryKey), side, "color", DynamicPropertyValueType.String,
                                             side[DynamicPropertiesTableBuilder.StringValueColumnId]);
        }

        [Fact]
        public void ADynamicProperty_NeedsNoEntity_InASelect()
        {
            using var connection = new DummySqlConnection();
            TableDescriptor owner = OwnerTable();
            TableDescriptor side = DynamicPropertiesTableBuilder.Build(owner, null);

            SelectQueryBuilder filtered = connection.GetSelectQueryBuilder(owner);
            filtered.AddToResultset(owner["title"]);
            filtered.Where.Expression(Color(filtered, owner, side)).Eq().Value("red", DbType.String);
            filtered.PrepareQuery();
            filtered.Query.Should().Contain($"IN (SELECT entity1.{DynamicPropertiesTableBuilder.OwnerColumn} FROM {side.Name} AS entity1");
            filtered.Compiled.Parameters.Select(p => p.Value).Should().BeEquivalentTo(new object[] { "color", "red" });

            SelectQueryBuilder read = connection.GetSelectQueryBuilder(owner);
            read.AddNodeToResultset(Color(read, owner, side), DbType.String, false, "color");
            read.PrepareQuery();
            read.Query.Should().Contain($"LEFT JOIN {side.Name} AS entity1");
        }

        [Fact]
        public void ADynamicProperty_NeedsNoEntity_InAnUpdateAndADelete()
        {
            using var connection = new DummySqlConnection();
            TableDescriptor owner = OwnerTable();
            TableDescriptor side = DynamicPropertiesTableBuilder.Build(owner, null);

            UpdateQueryBuilder update = connection.GetUpdateQueryBuilder(owner);
            update.AddUpdateColumn(owner["title"]);
            DeleteQueryBuilder delete = connection.GetDeleteQueryBuilder(owner);
            foreach (SingleTableQueryWithWhereBuilder builder in new SingleTableQueryWithWhereBuilder[] { update, delete })
            {
                builder.Where.Expression(Color(builder, owner, side)).Eq().Value("red", DbType.String);
                builder.PrepareQuery();
                builder.Query.Should().Contain($" FROM {side.Name} AS ");
                builder.Where.ToString().Should().Contain($" FROM {side.Name} AS ");
            }
        }

        public static TheoryData<string> Marks()
        {
            var data = new TheoryData<string>();
            foreach (PropertyInfo mark in typeof(SqlStatementMarks).GetProperties())
                data.Add(mark.Name);
            return data;
        }

        [Theory]
        [MemberData(nameof(Marks))]
        public void EveryMark_IsCarried_ByEveryCopyOfAStatement(string name)
        {
            PropertyInfo mark = typeof(SqlStatementMarks).GetProperty(name);
            object boxed = new SqlStatementMarks();
            mark.SetValue(boxed, true);
            var marks = (SqlStatementMarks)boxed;

            var source = new SqlTableSource(Products);
            SqlExpr condition = new SqlBinary(SqlBinaryOp.Gt, new SqlColumnRef(source, Price), new SqlValue(1.0, DbType.Double));
            var select = new SqlSelect(source) { Where = condition, Marks = marks };
            select.Columns.Add(new SqlResultColumn(new SqlColumnRef(source, Price)));
            var update = new SqlUpdate(source) { Where = condition, Marks = marks };
            var delete = new SqlDelete(source) { Where = condition, Marks = marks };

            foreach (SqlStatement statement in new SqlStatement[] { select, update, delete })
            {
                SqlStatement mapped = SqlRewrites.MapExpressions(statement, (e, isCondition) => isCondition ? new SqlNot(e) : e);
                mapped.Should().NotBeSameAs(statement);
                mark.GetValue(mapped.Marks).Should().Be(true, $"{statement.GetType().Name} rewritten");
                mark.GetValue(new SqlCloner().CloneStatement(statement).Marks).Should().Be(true, $"{statement.GetType().Name} cloned");
            }
            mark.GetValue(SqlRewrites.CopySelect(select).Marks).Should().Be(true);
        }

        [Fact]
        public void EveryPartOfOneCommand_NamesItsValuesApart_AndKeepsItsOwnOptions()
        {
            using var connection = new DummySqlConnection();

            SelectQueryBuilder Select(string value)
            {
                SelectQueryBuilder select = connection.GetSelectQueryBuilder(Categories);
                select.AddToResultset(CategoryName, "name");
                select.Where.Property(CategoryName).Eq().Value(value, DbType.String);
                return select;
            }

            UpdateQueryBuilder update = connection.GetUpdateQueryBuilder(Categories);
            update.AddUpdateColumn(CategoryName);
            update.Where.Property(CategoryName).Eq().Value("update", DbType.String);
            DeleteQueryBuilder delete = connection.GetDeleteQueryBuilder(Categories);
            delete.Where.Property(CategoryName).Eq().Value("delete", DbType.String);
            InsertQueryBuilder insert = connection.GetInsertQueryBuilder(Categories);
            insert.SetColumnValue(CategoryName.Name, new SqlValue("insert", DbType.String));
            InsertSelectQueryBuilder insertSelect = connection.GetInsertSelectQueryBuilder(Categories, Select("insert-select"));
            UnionQueryBuilder union = connection.GetUnionQueryBuilder(Select("union-1"));
            union.AddQuery(Select("union-2"), true);

            var parts = new AQueryBuilder[] { Select("select"), update, delete, insert, insertSelect, union };
            SqlCompileOptions[] before = parts.Select(p => p.CompileOptions).ToArray();
            var multi = new MultiSqlQueryBuilder(connection.GetLanguageSpecifics());
            foreach (AQueryBuilder part in parts)
                multi.Add(part);
            multi.PrepareQuery();

            multi.Compiled.Parameters.Select(p => p.Value).Should()
                .BeEquivalentTo(new object[] { "select", "update", "delete", "insert", "insert-select", "union-1", "union-2" });
            multi.Compiled.Parameters.Select(p => p.Name).Should().OnlyHaveUniqueItems();
            parts.Select(p => p.CompileOptions).Should().Equal(before);
        }

        [Fact]
        public void TheNamesOfTheSources_AreOfTheCommand_NotOfTheModel()
        {
            var generator = new Sql92LanguageSpecifics().Generator;
            TableDescriptor table = OwnerTable();

            SqlSelect Select(SqlTableSource from)
            {
                var select = new SqlSelect(from);
                select.Columns.Add(new SqlResultColumn(new SqlColumnRef(from, table["title"])));
                return select;
            }

            var shared = new SqlTableSource(table, "entity0");
            SqlSelect inner = Select(shared);
            var outerSource = new SqlTableSource(table, "entity0");
            SqlSelect outer = Select(outerSource);
            outer.Where = new SqlIn(new SqlColumnRef(outerSource, table["title"]), new SqlSubquery(inner));

            CompiledCommand alone = generator.Compile(inner);
            CompiledCommand embedding = generator.Compile(outer);

            alone.NameOf(shared).Should().Be("entity0", "another compile of the same node does not change this command");
            embedding.NameOf(shared).Should().Be("entity1");
            embedding.NameOf(outerSource).Should().Be("entity0");
            alone.NameOf(outerSource).Should().BeNull("the source is not in the command");
            generator.Compile(inner).Text.Should().Be(alone.Text);
        }

        private static DeleteQueryBuilder DeleteByTitle(SqlDbLanguageSpecifics specifics, TableDescriptor table, SqlValue title)
        {
            var delete = new DeleteQueryBuilder(specifics, table);
            delete.Where.Property(table["title"]).Eq().Expression(title);
            return delete;
        }

        public static TheoryData<string> Dialects() => new TheoryData<string> { "standard", "oracle", "mssql", "postgres" };

        private static SqlDbLanguageSpecifics Dialect(string name) => name switch
        {
            "oracle" => new OracleDbLanguageSpecifics(),
            "mssql" => new MssqlDbLanguageSpecifics(),
            "postgres" => new PostgresDbLanguageSpecifics(),
            _ => new Sql92LanguageSpecifics(),
        };

        [Theory]
        [MemberData(nameof(Dialects))]
        public void OneCommandInAnother_IsTheSameAsAllItsPartsInOne(string dialect)
        {
            SqlDbLanguageSpecifics specifics = Dialect(dialect);
            TableDescriptor table = OwnerTable();
            SqlValue Title(string title) => new SqlValue(title, DbType.String);
            SqlValue first = Title("first"), second = Title("second"), third = Title("third");

            MultiSqlQueryBuilder Multi(params AQueryBuilder[] parts)
            {
                var multi = new MultiSqlQueryBuilder(specifics);
                foreach (AQueryBuilder part in parts)
                    multi.Add(part);
                return multi;
            }

            AQueryBuilder Delete(SqlValue title) => DeleteByTitle(specifics, table, title);

            // the first value is written again inside the nested command: still one parameter
            MultiSqlQueryBuilder nested = Multi(Delete(second), Multi(Delete(third), Delete(first)));
            nested.PrepareQuery();      // prepared alone before it is nested: its own names must not be kept
            MultiSqlQueryBuilder outer = Multi(Delete(first), nested);
            outer.PrepareQuery();
            MultiSqlQueryBuilder flat = Multi(Delete(first), Delete(second), Delete(third), Delete(first));
            flat.PrepareQuery();

            outer.Query.Should().Be(flat.Query);
            outer.Compiled.Parameters.Select(p => (p.Name, p.Value)).Should()
                .Equal(("qmp0", (object)"first"), ("qmp1", "second"), ("qmp2", "third"));
        }
    }
}
