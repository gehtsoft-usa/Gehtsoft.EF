using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.PublicApi
{
    /// <summary>
    /// Phase 4 step 6 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the public expression API. An expression is opaque,
    /// is made by <see cref="SqlExpr"/> or taken from the builder that owns the table, and is accepted next to the
    /// string inputs.
    /// </summary>
    public class ExpressionApiShapeTests
    {
        private static TableDescriptor Owner => AllEntities.Get<QmxaRow>().TableDescriptor;

        [Fact]
        public void AnExpression_IsOpaque()
        {
            Type type = typeof(SqlExpr);
            type.IsPublic.Should().BeTrue();
            type.IsAbstract.Should().BeTrue();
            type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Should().OnlyContain(c => c.IsFamilyAndAssembly, "only the library derives from it");

            static bool Visible(MemberInfo m) => m is MethodBase method ? method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly
                : m is PropertyInfo property ? property.GetAccessors(true).Any(a => a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly)
                : m is System.Reflection.FieldInfo field && (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly);

            var visible = type.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(Visible)
                .Select(m => m.Name)
                .Distinct()
                .ToList();
            // an instance shows what object gives every class, and nothing else
            visible.Should().BeEquivalentTo(new[] { "Equals", "GetHashCode", "ToString", "GetType", "MemberwiseClone", "Finalize" });

            // the static members are the factory: each one gives an expression
            var statics = type.GetMembers(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(Visible).ToList();
            statics.Should().NotBeEmpty();
            foreach (MemberInfo m in statics)
            {
                bool factory = (m is MethodInfo method && method.IsPublic && method.ReturnType == typeof(SqlExpr))
                               || (m is PropertyInfo property && property.GetMethod.IsPublic && property.PropertyType == typeof(SqlExpr));
                factory.Should().BeTrue("{0} is a static member of the expression, so it is a part of its public factory", m.Name);
            }
        }

        [Fact]
        public void NoPublicSignature_ShowsAnotherTypeOfTheModel()
        {
            Assembly assembly = typeof(SqlExpr).Assembly;
            var allowed = new HashSet<Type> { typeof(SqlExpr), typeof(SqlExpr) };
            var problems = new List<string>();

            foreach (Type type in assembly.GetExportedTypes())
            {
                if (type.Namespace == typeof(SqlExpr).Namespace && !allowed.Contains(type))
                    problems.Add($"{type.FullName} is public");
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (System.Reflection.FieldInfo field in type.GetFields(flags).Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
                    foreach (Type used in Element(field.FieldType))
                        if (used.Namespace == typeof(SqlExpr).Namespace && !allowed.Contains(used))
                            problems.Add($"{type.FullName}.{field.Name} uses {used.Name}");
                foreach (MethodBase method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
                {
                    if (!(method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly))
                        continue;
                    var types = method.GetParameters().Select(p => p.ParameterType).ToList();
                    if (method is MethodInfo info)
                        types.Add(info.ReturnType);
                    foreach (Type used in types.SelectMany(Element))
                        if (used.Namespace == typeof(SqlExpr).Namespace && !allowed.Contains(used))
                            problems.Add($"{type.FullName}.{method.Name} uses {used.Name}");
                }
            }
            problems.Should().BeEmpty();

            // the type and every type it is made of: element types and generic arguments
            static IEnumerable<Type> Element(Type t)
            {
                if (t.HasElementType)
                    return Element(t.GetElementType());
                if (t.IsGenericType)
                    return new[] { t }.Concat(t.GetGenericArguments().SelectMany(Element));
                return new[] { t };
            }
        }

        [Fact]
        public void TheFactory_BuildsWhatTheBuilderWrites()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
            SqlExpr name = select.Column(Owner[nameof(QmxaRow.Name)]);

            select.AddToResultset(SqlExpr.Add(id, SqlExpr.Number(10)), "idp");
            select.AddToResultset(SqlExpr.Case(SqlExpr.Eq(name, SqlExpr.Value("a", DbType.String)), SqlExpr.Number(1), SqlExpr.Number(0)), "isa");
            select.Where.Add(LogOp.And, SqlExpr.And(SqlExpr.NotNull(name), SqlExpr.In(id, SqlExpr.Number(1), SqlExpr.Parameter("p2"))));
            select.AddOrderBy(id, SortDir.Desc);
            select.PrepareQuery();

            string text = select.Query;
            text.Should().Contain(".id + 10 AS idp");
            text.Should().Contain("CASE WHEN ");
            text.Should().Contain(" THEN 1 ELSE 0 END AS isa");
            text.Should().Contain(".name IS NOT NULL");
            text.Should().Contain(".id IN (1, @p2)");
            text.Should().Contain(" DESC");
            select.Compiled.Parameters.Count(p => p.HasValue).Should().Be(1);
        }

        [Fact]
        public void AnExpression_IsNotAValue()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            SqlExpr name = query.GetReference(nameof(QmxaRow.Name)).Expression;

            Action asValue = () => query.Where.Property(nameof(QmxaRow.Name)).Eq(name);
            asValue.Should().Throw<ArgumentException>();
            Action asFactoryValue = () => SqlExpr.Value(name, DbType.String);
            asFactoryValue.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void TheChecks_RejectWhatCannotBeWritten()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);

            ((Action)(() => SqlExpr.Parameter("p; drop"))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.Not(id))).Should().Throw<ArgumentException>();
            ((Action)(() => select.Where.Add(LogOp.And, id))).Should().Throw<ArgumentException>();
            ((Action)(() => SqlExpr.In(id))).Should().Throw<ArgumentException>();

            var other = AllEntities.Get<QmxaOther>().TableDescriptor;
            ((Action)(() => select.Column(other[0]))).Should().Throw<Exception>();
        }

        [Fact]
        public void AHavingOnAnExpressionColumn_ComparesTheExpression()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            select.AddToResultset(SqlExpr.Count(), "cnt");
            select.AddGroupBy(select.Column(Owner[nameof(QmxaRow.Name)]));
            select.Having.Expression(select.ResultColumn(0).Node).Gt().Parameter("n");
            select.PrepareQuery();
            select.Query.Should().Contain("HAVING COUNT(*) > @n");
        }

        [Fact]
        public void AHavingOnAnExpressionColumn_WithoutAParameter_IsAUnaryComparison()
        {
            using var connection = new DummySqlConnection();
            var select = connection.GetSelectQueryBuilder(Owner);
            select.AddToResultset(SqlExpr.Function(SqlFunctionId.Upper, select.Column(Owner[nameof(QmxaRow.Name)])), "up");
            select.AddGroupBy(select.Column(Owner[nameof(QmxaRow.Name)]));
            select.Having.Expression(select.ResultColumn(0).Node).IsNull();
            select.PrepareQuery();
            select.Query.Should().Contain("HAVING UPPER(").And.Contain(") IS NULL");
        }

        [Fact]
        public void AnInsertValue_ForAnUnknownColumn_Throws()
        {
            using var connection = new DummySqlConnection();
            var insert = connection.GetInsertQueryBuilder(Owner);
            ((Action)(() => insert.SetColumnValue("nosuch", SqlExpr.Number(1)))).Should().Throw<ArgumentException>();
        }
    }

    [Entity(Table = "qmxa_row")]
    public class QmxaRow
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, Nullable = true)]
        public string Name { get; set; }
    }

    [Entity(Table = "qmxa_other")]
    public class QmxaOther
    {
        [EntityProperty(Field = "id", AutoId = true)]
        public int Id { get; set; }
    }

    /// <summary>Phase 4 step 6: the expression API runs on every connection.</summary>
    public sealed class ExpressionApiDbTests : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;

        public ExpressionApiDbTests(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames();

        private static TableDescriptor Owner => AllEntities.Get<QmxaRow>().TableDescriptor;

        private static void Recreate(SqlDbConnection connection, params string[] names)
        {
            using (var query = connection.GetDropEntityQuery<QmxaRow>())
                query.Execute();
            using (var query = connection.GetCreateEntityQuery<QmxaRow>())
                query.Execute();
            foreach (string name in names)
                using (var query = connection.GetInsertEntityQuery<QmxaRow>())
                    query.Execute(new QmxaRow { Name = name });
        }

        private static void Drop(SqlDbConnection connection)
        {
            using (var query = connection.GetDropEntityQuery<QmxaRow>())
                query.Execute();
        }

        private static List<string> Names(SqlDbConnection connection)
        {
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            query.AddOrderBy(nameof(QmxaRow.Id));
            return query.ReadAll<QmxaRow>().Select(o => o.Name).ToList();
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ALowLevelSelect(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "c");
            try
            {
                var select = connection.GetSelectQueryBuilder(Owner);
                SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
                SqlExpr name = select.Column(Owner[nameof(QmxaRow.Name)]);
                select.AddToResultset(SqlExpr.Function(SqlFunctionId.Upper, name), "up");
                select.AddToResultset(SqlExpr.Case(SqlExpr.Eq(name, SqlExpr.Value("a", DbType.String)), SqlExpr.Number(1), SqlExpr.Number(0)), "isa");
                select.AddToResultset(SqlExpr.Multiply(id, SqlExpr.Number(10)), "id10");
                select.Where.Add(LogOp.And, SqlExpr.In(name, SqlExpr.Value("a", DbType.String), SqlExpr.Value("c", DbType.String)));
                select.Where.And().Expression(id).Gt().Value(0, DbType.Int32);
                select.AddOrderBy(id);

                var rows = new List<(string, int, int)>();
                using (var query = connection.GetQuery(select))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        rows.Add((query.GetValue<string>("up"), query.GetValue<int>("isa"), query.GetValue<int>("id10")));
                }
                rows.Should().Equal(("A", 1, 10), ("C", 0, 30));
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ACorrelatedSubquery_ByTheColumnOfTheOuterBuilder(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "a");
            try
            {
                var outer = connection.GetSelectQueryBuilder(Owner);
                outer.AddToResultset(Owner[nameof(QmxaRow.Id)]);
                var inner = connection.GetSelectQueryBuilder(Owner);
                inner.AddToResultset(Owner[nameof(QmxaRow.Id)]);
                // another row with the same name
                inner.Where.Add(LogOp.And, SqlExpr.And(
                    SqlExpr.Eq(inner.Column(Owner[nameof(QmxaRow.Name)]), outer.Column(Owner[nameof(QmxaRow.Name)])),
                    SqlExpr.Neq(inner.Column(Owner[nameof(QmxaRow.Id)]), outer.Column(Owner[nameof(QmxaRow.Id)]))));
                outer.Where.Add(LogOp.And, SqlExpr.Exists(inner));
                outer.AddOrderBy(outer.Column(Owner[nameof(QmxaRow.Id)]));

                var ids = new List<int>();
                using (var query = connection.GetQuery(outer))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        ids.Add(query.GetValue<int>(0));
                }
                ids.Should().Equal(1, 3);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnExpressionOrder_WithAPage(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "c", "d");
            try
            {
                var select = connection.GetSelectQueryBuilder(Owner);
                SqlExpr id = select.Column(Owner[nameof(QmxaRow.Id)]);
                select.AddToResultset(SqlExpr.Multiply(id, SqlExpr.Number(10)), "id10");
                select.AddOrderBy(SqlExpr.Subtract(SqlExpr.Number(0), id));     // descending by id
                select.Skip = 1;
                select.Limit = 2;

                var values = new List<int>();
                using (var query = connection.GetQuery(select))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        values.Add(query.GetValue<int>("id10"));
                }
                values.Should().Equal(30, 20);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void ASelectOfExpressions_AsASubquery(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "c");
            try
            {
                var inner = connection.GetSelectQueryBuilder(Owner);
                SqlExpr innerId = inner.Column(Owner[nameof(QmxaRow.Id)]);
                inner.AddToResultset(SqlExpr.Add(innerId, SqlExpr.Number(1)), "next");
                inner.Where.Add(LogOp.And, SqlExpr.Gt(innerId, SqlExpr.Number(0)));

                var outer = connection.GetSelectQueryBuilder(Owner);
                outer.AddToResultset(Owner[nameof(QmxaRow.Id)]);
                outer.Where.Add(LogOp.And, SqlExpr.In(outer.Column(Owner[nameof(QmxaRow.Id)]), inner));
                outer.AddOrderBy(outer.Column(Owner[nameof(QmxaRow.Id)]));

                var ids = new List<int>();
                using (var query = connection.GetQuery(outer))
                {
                    query.ExecuteReader();
                    while (query.ReadNext())
                        ids.Add(query.GetValue<int>(0));
                }
                ids.Should().Equal(2, 3);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntitySubquery_CorrelatedByTheReferenceOfTheOuterQuery(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "a");
            try
            {
                using var outer = connection.GetSelectEntitiesQuery<QmxaRow>();
                using var inner = connection.GetSelectEntitiesQueryBase<QmxaRow>();
                inner.AddToResultset(nameof(QmxaRow.Id));
                // another row with the same name
                inner.Where.Add(LogOp.And, SqlExpr.And(
                    SqlExpr.Eq(inner.GetReference(nameof(QmxaRow.Name)).Expression, outer.GetReference(nameof(QmxaRow.Name)).Expression),
                    SqlExpr.Neq(inner.GetReference(nameof(QmxaRow.Id)).Expression, outer.GetReference(nameof(QmxaRow.Id)).Expression)));
                outer.Where.Exists(inner);
                outer.AddOrderBy(nameof(QmxaRow.Id));

                outer.ReadAll<QmxaRow>().Select(r => r.Id).Should().Equal(1, 3);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnEntitySelect(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b", "c");
            try
            {
                using var query = connection.GetSelectEntitiesQueryBase<QmxaRow>();
                SqlExpr name = query.GetReference(nameof(QmxaRow.Name)).Expression;
                SqlExpr id = query.GetReference(nameof(QmxaRow.Id)).Expression;
                query.AddToResultset(SqlExpr.Function(SqlFunctionId.Upper, name), typeof(string), "up");
                query.AddToResultset(SqlExpr.Add(id, SqlExpr.Number(100)), typeof(int), "idp");
                query.Where.Expression(SqlExpr.Function(SqlFunctionId.Upper, name)).Neq("B");
                query.Where.Add(LogOp.And, SqlExpr.Ge(id, SqlExpr.Value(1, DbType.Int32)));
                query.AddOrderBy(id, SortDir.Desc);

                var rows = query.ReadAllDynamic();
                rows.Select(r => (string)r.up).Should().Equal("C", "A");
                rows.Select(r => (object)r.idp).Should().AllBeOfType<int>();
                rows.Select(r => (int)r.idp).Should().Equal(103, 101);
            }
            finally
            {
                Drop(connection);
            }
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void AnUpdate_AnInsert_AndAMultiUpdate(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            Recreate(connection, "a", "b");
            try
            {
                var update = connection.GetUpdateQueryBuilder(Owner);
                update.AddUpdateColumn(Owner[nameof(QmxaRow.Name)], SqlExpr.Value("x", DbType.String));
                update.Where.Add(LogOp.And, SqlExpr.Eq(update.Column(Owner[nameof(QmxaRow.Id)]), SqlExpr.Number(1)));
                using (var query = connection.GetQuery(update))
                    query.ExecuteNoData().Should().Be(1);

                var insert = connection.GetInsertQueryBuilder(Owner);
                insert.ReturnAutoincrement = false;     // no key to read back here (Oracle returns it through an output parameter)
                insert.SetColumnValue(Owner[nameof(QmxaRow.Name)].Name, SqlExpr.Value("y", DbType.String));
                using (var query = connection.GetQuery(insert))
                    query.ExecuteNoData().Should().Be(1);

                using (var multi = connection.GetMultiUpdateEntityQuery<QmxaRow>())
                {
                    multi.AddUpdateColumn(nameof(QmxaRow.Name), SqlExpr.Value("z", DbType.String));
                    multi.Where.Property(nameof(QmxaRow.Id)).Eq(2);
                    multi.Execute().Should().Be(1);
                }

                Names(connection).Should().Equal("x", "z", "y");
            }
            finally
            {
                Drop(connection);
            }
        }
    }
}
