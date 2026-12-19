using System;
using System.Linq.Expressions;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Entity.Tools;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.Entity.Linq
{
    // The LINQ compiler builds nodes of the query model (Phase 6 step 2): each test checks the node, its text as the
    // generator renders it, and the values taken when the expression is compiled.
    public class LinqUnit
    {
        [Entity(Scope = "linq1")]
        public class Dict
        {
            [AutoId]
            public int ID { get; set; }

            [EntityProperty]
            public string Name { get; set; }
        };

        public enum SampleEnum
        {
            ValueA = 0,
            ValueB = 1,
        }

        [Entity(Scope = "linq1")]
        public class Entity
        {
            [AutoId]
            public int ID { get; set; }

            [ForeignKey]
            public Dict Reference { get; set; }

            [EntityProperty]
            public string StringValue { get; set; }

            [EntityProperty]
            public int IntValue { get; set; }

            [EntityProperty]
            public double RealValue { get; set; }

            [EntityProperty]
            public decimal DecimalValue { get; set; }

            [EntityProperty]
            public bool BooleanValue { get; set; }

            [EntityProperty]
            public DateTime DateTimeValue { get; set; }

            [EntityProperty]
            public Guid GuidValue { get; set; }

            [EntityProperty]
            public int? NullableIntValue { get; set; }

            [EntityProperty]
            public DateTime? NullableDataTime { get; set; }

            [EntityProperty]
            public SampleEnum EnumValue { get; set; }
        }

        private static string Text(DummySqlConnection connection, SqlExpr node)
            => connection.GetLanguageSpecifics().Generator.ExpressionText(node);

        private static object[] Values(SqlExpr node)
            => SqlWalk.Expressions(node).OfType<SqlValue>().Select(v => v.Value).ToArray();

        [Theory]
        [InlineData(typeof(string), "abcd")]
        [InlineData(typeof(int), 123)]
        [InlineData(typeof(int?), null)]
        [InlineData(typeof(bool), true)]
        [InlineData(typeof(bool), false)]
        public void Constant(Type type, object value)
        {
            value = TestValue.Translate(type, value);

            var ex = Expression.Constant(value);
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetGenericSelectEntityQuery<Dict>();
            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            r.Should().BeOfType<SqlValue>().Which.Value.Should().Be(value);
            Text(dummyConnection, r).Should().MatchPattern("@p");
        }

        [Fact]
        public void Field_OneEntityQuery()
        {
            var parameter = Expression.Parameter(typeof(Dict));
            var ex = Expression.PropertyOrField(parameter, nameof(Dict.Name));

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetGenericSelectEntityQuery<Dict>();
            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            r.Should().BeOfType<SqlColumnRef>();
            Text(dummyConnection, r).Should().Be(query.GetReference(nameof(Dict.Name)).Alias);
        }

        [Fact]
        public void Field_DictionaryOfMainEntity()
        {
            var parameter = Expression.Parameter(typeof(Entity));
            var ex = Expression.PropertyOrField(Expression.PropertyOrField(parameter, nameof(Entity.Reference)), nameof(Dict.Name));

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Entity>();
            query.AddEntity<Dict>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().Be(query.GetReference(typeof(Dict), nameof(Dict.Name)).Alias);
        }

        [Fact]
        public void Field_ConnectedEntity()
        {
            var parameter = Expression.Parameter(typeof(Entity));
            var ex = Expression.PropertyOrField(parameter, nameof(Entity.IntValue));

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().Be(query.GetReference(typeof(Entity), nameof(Entity.IntValue)).Alias);
        }

        [Fact]
        public void Field_SecondOccurrenceOfEntity()
        {
            var parameter = Expression.Parameter(typeof(Entity[]));
            var ex = Expression.PropertyOrField(
                Expression.ArrayIndex(parameter, new[] { Expression.Constant(1) }),
                nameof(Entity.IntValue));

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().Be(query.GetReference(typeof(Entity), 1, nameof(Entity.IntValue)).Alias);
        }

        [Fact]
        public void Functions_Concat()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity, string>(e => e.StringValue + e.Reference.Name);

            r.Should().BeOfType<SqlCall>().Which.Function.Should().Be(SqlFunctionId.Concat);
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.stringvalue || @2.name");
        }

        [Fact]
        public void Field_NullableFieldValue_NotNull()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, bool>(e => e.NullableIntValue != null);
            r.Should().BeOfType<SqlIsNull>().Which.Negated.Should().BeTrue();
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.nullableintvalue˽IS˽NOT˽NULL");
        }

        [Fact]
        public void Field_NullableFieldValue_IsNull()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, bool>(e => e.NullableIntValue == null);
            r.Should().BeOfType<SqlIsNull>().Which.Negated.Should().BeFalse();
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.nullableintvalue˽IS˽NULL");
        }

        [Fact]
        public void Field_NullableFieldValue_Value()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, bool>(e => e.NullableIntValue != null && e.NullableIntValue > 5);
            r.Should().BeOfType<SqlLogical>().Which.Op.Should().Be(SqlLogicalOp.And);
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.nullableintvalue˽IS˽NOT˽NULL˽AND˽@1.nullableintvalue > @p");
            Values(r).Should().Equal(5);
        }

        [Fact]
        public void Functions_ImplicitConversion()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, double>(e => Math.Abs((double)e.IntValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "ABS(TOREAL(@1.intvalue))");

            r = ec.Value<Entity, int>(e => (int)e.RealValue + 1);
            Text(dummyConnection, r).Should().MatchPattern(query, "TOINT(@1.realvalue) + @p");

            r = ec.Value<Entity, string>(e => e.IntValue.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.intvalue)");

            r = ec.Value<Entity, string>(e => e.RealValue.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.realvalue)");

            r = ec.Value<Entity, string>(e => e.BooleanValue.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.booleanvalue)");

            r = ec.Value<Entity, string>(e => e.NullableIntValue.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.nullableintvalue)");

            r = ec.Value<Entity, string>(e => e.DateTimeValue.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.datetimevalue)");

            r = ec.Value<Entity, string>(e => e.NullableDataTime.ToString());
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.nullabledatatime)");
        }

        [Fact]
        public void Convert_SameType_Elided()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            var ec = new ExpressionCompiler(query);
            var parameter = Expression.Parameter(typeof(Entity));

            var r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.IntValue)), typeof(int)),
                Expression.Constant(5, typeof(int))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.intvalue = @p");

            r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.RealValue)), typeof(double)),
                Expression.Constant(1.5, typeof(double))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.realvalue = @p");

            r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.BooleanValue)), typeof(bool)),
                Expression.Constant(true, typeof(bool))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.booleanvalue = @p");

            r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.DateTimeValue)), typeof(DateTime)),
                Expression.Constant(new DateTime(2020, 1, 2), typeof(DateTime))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.datetimevalue = @p");

            r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.NullableIntValue)), typeof(int)),
                Expression.Constant(5, typeof(int))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.nullableintvalue = @p");

            r = ec.Value(Expression.Equal(
                Expression.Convert(Expression.PropertyOrField(parameter, nameof(Entity.EnumValue)), typeof(int)),
                Expression.Constant(1, typeof(int))));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.enumvalue = @p");
        }

        [Fact]
        public void Functions_Aggregate()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, int>(e => SqlFunction.Count());
            Text(dummyConnection, r).Should().MatchPattern(query, "COUNT(*)");
            r.HasAggregate.Should().BeTrue();

            r = ec.Value<Entity, double>(e => SqlFunction.Sum<double>(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "SUM(@1.realvalue)");
            r.HasAggregate.Should().BeTrue();

            r = ec.Value<Entity, double>(e => SqlFunction.Min<double>(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "MIN(@1.realvalue)");
            r.HasAggregate.Should().BeTrue();

            r = ec.Value<Entity, double>(e => SqlFunction.Max<double>(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "MAX(@1.realvalue)");
            r.HasAggregate.Should().BeTrue();

            r = ec.Value<Entity, double>(e => SqlFunction.Avg<double>(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "AVG(@1.realvalue)");
            r.HasAggregate.Should().BeTrue();
        }

        [Fact]
        public void Functions_Numeric()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, double>(e => Math.Abs(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "ABS(@1.realvalue)");

            r = ec.Value<Entity, double>(e => Math.Round(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "ROUND(@1.realvalue, 0)");

            r = ec.Value<Entity, double>(e => Math.Round(e.RealValue, 2));
            Text(dummyConnection, r).Should().MatchPattern(query, "ROUND(@1.realvalue, @p)");
            Values(r).Should().Equal(2);
        }

        [Fact]
        public void Functions_SqlFunctions()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, double>(e => SqlFunction.Abs(e.RealValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "ABS(@1.realvalue)");

            r = ec.Value<Entity, double>(e => SqlFunction.Round(e.RealValue, 0));
            Text(dummyConnection, r).Should().MatchPattern(query, "ROUND(@1.realvalue, @p)");
            Values(r).Should().Equal(0);

            r = ec.Value<Entity, double>(e => SqlFunction.Round(e.RealValue, 2));
            Text(dummyConnection, r).Should().MatchPattern(query, "ROUND(@1.realvalue, @p)");
            Values(r).Should().Equal(2);

            r = ec.Value<Entity, double>(e => SqlFunction.Round(1.2345, 2));
            Text(dummyConnection, r).Should().MatchPattern(query, "ROUND(@p, @p)");
            Values(r).Should().Equal(1.2345, 2);

            r = ec.Value<Entity, string>(e => SqlFunction.Trim(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.TrimLeft(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "LTRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.TrimRight(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "RTRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.Upper(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "UPPER(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.Lower(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "LOWER(@1.stringvalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Length(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "LENGTH(@1.stringvalue)");

            r = ec.Value<Entity, int>(e => e.StringValue.Length);
            Text(dummyConnection, r).Should().MatchPattern(query, "LENGTH(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.Lower("abc"));
            Text(dummyConnection, r).Should().MatchPattern(query, "LOWER(@p)");
            Values(r).Should().Equal("abc");

            r = ec.Value<Entity, string>(e => SqlFunction.Left(e.StringValue, 5));
            Text(dummyConnection, r).Should().MatchPattern(query, "LEFT(@1.stringvalue, @p)");
            Values(r).Should().Equal(5);

            r = ec.Value<Entity, bool>(e => SqlFunction.Like(e.StringValue, "abc%"));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.stringvalue LIKE @p");
            Values(r).Should().Equal("abc%");

            r = ec.Value<Entity, string>(e => SqlFunction.ToString(e.IntValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TOSTRING(@1.intvalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.ToInteger(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TOINT(@1.stringvalue)");

            r = ec.Value<Entity, double>(e => SqlFunction.ToDouble(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TOREAL(@1.stringvalue)");

            r = ec.Value<Entity, DateTime>(e => SqlFunction.ToDate(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TODATE(@1.stringvalue)");

            r = ec.Value<Entity, DateTime>(e => SqlFunction.ToTimestamp(e.StringValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "TODATETIME(@1.stringvalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Year(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "YEAR(@1.datetimevalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Month(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "MONTH(@1.datetimevalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Day(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "DAY(@1.datetimevalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Hour(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "HOUR(@1.datetimevalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Minute(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "MINUTE(@1.datetimevalue)");

            r = ec.Value<Entity, int>(e => SqlFunction.Second(e.DateTimeValue));
            Text(dummyConnection, r).Should().MatchPattern(query, "SECOND(@1.datetimevalue)");

            r = ec.Value<Entity, string>(e => SqlFunction.Concat(e.StringValue, e.Reference.Name));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.stringvalue || @2.name");
        }

        [Fact]
        public void Functions_SqlFunctions_In()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            using var subquery = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            subquery.AddToResultset(nameof(Dict.ID));
            subquery.Where.Property(nameof(Dict.Name)).Eq().Reference(query.GetReference(typeof(Dict), nameof(Dict.Name)));

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Dict, bool>(d => SqlFunction.In(d, subquery));
            r.Should().BeOfType<SqlIn>().Which.Negated.Should().BeFalse();
            Text(dummyConnection, r).Should().MatchPattern(query, "@2.id IN (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");

            r = ec.Value<Dict, bool>(d => SqlFunction.In(d, subquery.SelectBuilder));
            Text(dummyConnection, r).Should().MatchPattern(query, "@2.id IN (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");
        }

        [Fact]
        public void Functions_SqlFunctions_NotIn()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            using var subquery = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            subquery.AddToResultset(nameof(Dict.ID));
            subquery.Where.Property(nameof(Dict.Name)).Eq().Reference(query.GetReference(typeof(Dict), nameof(Dict.Name)));

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Dict, bool>(d => SqlFunction.NotIn(d, subquery));
            r.Should().BeOfType<SqlIn>().Which.Negated.Should().BeTrue();
            Text(dummyConnection, r).Should().MatchPattern(query, "@2.id NOT IN (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");

            r = ec.Value<Dict, bool>(d => SqlFunction.NotIn(d, subquery.SelectBuilder));
            Text(dummyConnection, r).Should().MatchPattern(query, "@2.id NOT IN (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");
        }

        [Fact]
        public void Functions_SqlFunctions_Exist()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            using var subquery = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            subquery.AddToResultset(nameof(Dict.ID));
            subquery.Where.Property(nameof(Dict.Name)).Eq().Reference(query.GetReference(typeof(Dict), nameof(Dict.Name)));

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Dict, bool>(d => SqlFunction.Exists(subquery));
            r.Should().BeOfType<SqlExists>().Which.Negated.Should().BeFalse();
            Text(dummyConnection, r).Should().MatchPattern(query, "EXISTS (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");

            r = ec.Value<Dict, bool>(d => SqlFunction.Exists(subquery.SelectBuilder));
            Text(dummyConnection, r).Should().MatchPattern(query, "EXISTS (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");
        }

        [Fact]
        public void Functions_SqlFunctions_QueryValue()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            using var subquery = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            subquery.AddToResultset(nameof(Dict.ID));
            subquery.Where.Property(nameof(Dict.Name)).Eq().Reference(query.GetReference(typeof(Dict), nameof(Dict.Name)));

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Dict, bool>(d => SqlFunction.Value<int>(subquery) > 5);
            r.Should().BeOfType<SqlBinary>().Which.Left.Should().BeOfType<SqlSubquery>();
            Text(dummyConnection, r).Should().MatchPattern(query, "(SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name) > @p");
            Values(r).Should().Equal(5);
        }

        [Fact]
        public void Functions_SqlFunctions_NotExist()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();
            using var subquery = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            subquery.AddToResultset(nameof(Dict.ID));
            subquery.Where.Property(nameof(Dict.Name)).Eq().Reference(query.GetReference(typeof(Dict), nameof(Dict.Name)));

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Dict, bool>(d => SqlFunction.NotExists(subquery));
            r.Should().BeOfType<SqlExists>().Which.Negated.Should().BeTrue();
            Text(dummyConnection, r).Should().MatchPattern(query, "NOT EXISTS (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");

            r = ec.Value<Dict, bool>(d => SqlFunction.NotExists(subquery.SelectBuilder));
            Text(dummyConnection, r).Should().MatchPattern(query, "NOT EXISTS (SELECT @a.id FROM Dict AS @a WHERE @a.name = @2.name)");
        }

        [Fact]
        public void Functions_String()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQuery<Entity>();

            var ec = new ExpressionCompiler(query);

            var r = ec.Value<Entity, string>(e => e.StringValue.Trim());
            Text(dummyConnection, r).Should().MatchPattern(query, "TRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => e.StringValue.TrimStart());
            Text(dummyConnection, r).Should().MatchPattern(query, "LTRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => e.StringValue.TrimEnd());
            Text(dummyConnection, r).Should().MatchPattern(query, "RTRIM(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => e.StringValue.ToUpper());
            Text(dummyConnection, r).Should().MatchPattern(query, "UPPER(@1.stringvalue)");

            r = ec.Value<Entity, string>(e => e.StringValue.ToLower());
            Text(dummyConnection, r).Should().MatchPattern(query, "LOWER(@1.stringvalue)");

            r = ec.Value<Entity, bool>(e => e.StringValue.StartsWith("abc"));
            Text(dummyConnection, r).Should().MatchPattern(query, "@1.stringvalue LIKE (@p || '%')");
            Values(r).Should().Equal("abc");
        }

        [Fact]
        public void Field_SecondOccurrenceOfEntity_2()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity[], int>(e => e[1].IntValue);

            Text(dummyConnection, r).Should().Be(query.GetReference(typeof(Entity), 1, nameof(Entity.IntValue)).Alias);
        }

        [Fact]
        public void Field_PrimaryKey()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity, Entity>(e => e);

            Text(dummyConnection, r).Should().MatchPattern(query, "@2.id");
        }

        [Fact]
        public void Field_ByReference()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var reference = query.GetReference(typeof(Entity), 1, nameof(Entity.RealValue));

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity, bool>(e => SqlFunction.Value<double>(reference) > 5);

            Text(dummyConnection, r).Should().MatchPattern(query, "@3.realvalue > @p");
        }

        [Fact]
        public void Variable()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var x = 4;

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity[], int>(e => x);

            // the value is taken when the expression is compiled (Phase 6, rule 2): a later change is not seen
            x++;
            r.Should().BeOfType<SqlValue>().Which.Value.Should().Be(4);
            x.Should().Be(5);
            Text(dummyConnection, r).Should().MatchPattern("@p");
        }

        [Fact]
        public void LocalExpression()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Dict>();
            query.AddEntity<Entity>();
            query.AddEntity<Entity>();

            var x = 3;

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity, int>(e => (int)(Math.Pow(x, 2) - 1));

            // the whole expression is one value, computed when the expression is compiled (Phase 6, rule 2)
            x = 5;
            r.Should().BeOfType<SqlValue>().Which.Value.Should().Be(8);
            x.Should().Be(5);
            Text(dummyConnection, r).Should().MatchPattern("@p");
        }

        [Theory]
        [InlineData(nameof(Expression.Add), nameof(Entity.IntValue), 5, "@a.intvalue + @p")]
        [InlineData(nameof(Expression.Subtract), nameof(Entity.IntValue), 5, "@a.intvalue - @p")]
        [InlineData(nameof(Expression.Multiply), nameof(Entity.IntValue), 5, "@a.intvalue * @p")]
        [InlineData(nameof(Expression.Divide), nameof(Entity.IntValue), 5, "@a.intvalue / @p")]
        [InlineData(nameof(Expression.GreaterThan), nameof(Entity.IntValue), 5, "@a.intvalue > @p")]
        [InlineData(nameof(Expression.GreaterThanOrEqual), nameof(Entity.IntValue), 5, "@a.intvalue >= @p")]
        [InlineData(nameof(Expression.LessThan), nameof(Entity.IntValue), 5, "@a.intvalue < @p")]
        [InlineData(nameof(Expression.LessThanOrEqual), nameof(Entity.IntValue), 5, "@a.intvalue <= @p")]
        [InlineData(nameof(Expression.NotEqual), nameof(Entity.IntValue), 5, "@a.intvalue <> @p")]
        [InlineData(nameof(Expression.Equal), nameof(Entity.IntValue), 5, "@a.intvalue = @p")]
        [InlineData(nameof(Expression.AndAlso), nameof(Entity.BooleanValue), true, "@a.booleanvalue = @p˽AND˽(1 = 1)")]
        [InlineData(nameof(Expression.OrElse), nameof(Entity.BooleanValue), true, "@a.booleanvalue = @p˽OR˽(1 = 1)")]

        public void BinaryOperator(string operatorName, string propertyName, object constant, string result)
        {
            var parameter = Expression.Parameter(typeof(Entity));
            var m = typeof(Expression).GetMethod(operatorName, new Type[] { typeof(Expression), typeof(Expression) });

            var ex = m.Invoke(null, new Expression[] {
                Expression.PropertyOrField(parameter, propertyName),
                Expression.Constant(constant)
            }) as Expression;

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().MatchPattern(result);
        }

        [Fact]
        public void BinaryOperator_AddString()
        {
            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value<Entity, string>(e => e.StringValue + e.ID.ToString());

            Text(dummyConnection, r).Should().MatchPattern("@a.stringvalue || TOSTRING(@a.id)");
        }

        [Theory]
        [InlineData(nameof(DateTime.Year), nameof(Entity.DateTimeValue), "YEAR(@a.datetimevalue)")]
        [InlineData(nameof(DateTime.Month), nameof(Entity.DateTimeValue), "MONTH(@a.datetimevalue)")]
        [InlineData(nameof(DateTime.Day), nameof(Entity.DateTimeValue), "DAY(@a.datetimevalue)")]
        [InlineData(nameof(DateTime.Hour), nameof(Entity.DateTimeValue), "HOUR(@a.datetimevalue)")]
        [InlineData(nameof(DateTime.Minute), nameof(Entity.DateTimeValue), "MINUTE(@a.datetimevalue)")]
        [InlineData(nameof(DateTime.Second), nameof(Entity.DateTimeValue), "SECOND(@a.datetimevalue)")]
        public void Property(string property, string field, string result)
        {
            var parameter = Expression.Parameter(typeof(Entity));

            var ex = Expression.PropertyOrField(Expression.PropertyOrField(parameter, field), property);

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().MatchPattern(result);
        }

        [Theory]
        [InlineData(nameof(Expression.Negate), nameof(Entity.IntValue), "-@a.intvalue")]
        [InlineData(nameof(Expression.UnaryPlus), nameof(Entity.IntValue), "+@a.intvalue")]
        [InlineData(nameof(Expression.Not), nameof(Entity.BooleanValue), "NOT˽(@a.booleanvalue = @p)")]
        public void UnaryOperator(string operatorName, string propertyName, string result)
        {
            var parameter = Expression.Parameter(typeof(Entity));
            var m = typeof(Expression).GetMethod(operatorName, new Type[] { typeof(Expression) });

            var ex = m.Invoke(null, new Expression[] {
                Expression.PropertyOrField(parameter, propertyName),
            }) as Expression;

            using var dummyConnection = new DummySqlConnection();
            using var query = dummyConnection.GetSelectEntitiesQueryBase<Entity>();

            var ec = new ExpressionCompiler(query);
            var r = ec.Value(ex);

            Text(dummyConnection, r).Should().MatchPattern(result);
        }
    }
}
