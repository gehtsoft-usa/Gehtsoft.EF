using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Spike
{
    /// <summary>
    /// Spike B of Phase 0 (throw-away): boolean normalisation by one rule.
    /// </summary>
    /// <remarks>
    /// The question: can a single rule, driven by one capability ("a boolean is a value"), render a bool
    /// column used as a condition and a condition used as a value correctly on every engine? Bool columns are
    /// stored differently (SQLite INTEGER, SQL Server int, Oracle VARCHAR2 'true'/'false'), so the rule binds the
    /// bool constants as parameters and lets the driver encode them, as the LINQ compiler does today.
    /// The rule:
    /// - a bool value where a condition is expected: (value = @true);
    /// - a condition where a value is expected: the condition itself if a boolean is a value, otherwise
    ///   CASE WHEN condition THEN @true ELSE @false END.
    /// </remarks>
    public sealed class SpikeBooleanNormalisation : IClassFixture<SqlConnectionFixtureBase>
    {
        // ---- a minimal expression model ------------------------------------------------------------------

        private abstract class Expr
        {
            public abstract bool IsCondition { get; }
            public abstract object Evaluate(SpikeItem row);
        }

        private sealed class Col : Expr
        {
            public string Name { get; init; }
            public Func<SpikeItem, object> Value { get; init; }
            public override bool IsCondition => false;
            public override object Evaluate(SpikeItem row) => Value(row);
        }

        private sealed class Num : Expr
        {
            public double Value { get; init; }
            public override bool IsCondition => false;
            public override object Evaluate(SpikeItem row) => Value;
        }

        private sealed class Cmp : Expr
        {
            public string Op { get; init; }
            public Expr Left { get; init; }
            public Expr Right { get; init; }
            public override bool IsCondition => true;

            public override object Evaluate(SpikeItem row)
            {
                object l = Left.Evaluate(row), r = Right.Evaluate(row);
                if (l is bool lb && r is bool rb)
                    return Op == "=" ? lb == rb : throw new NotSupportedException(Op);
                double a = Convert.ToDouble(l), b = Convert.ToDouble(r);
                return Op switch { ">" => a > b, "<" => a < b, "=" => a == b, _ => throw new NotSupportedException(Op) };
            }
        }

        private sealed class Not : Expr
        {
            public Expr Operand { get; init; }
            public override bool IsCondition => true;
            public override object Evaluate(SpikeItem row) => !(bool)Operand.Evaluate(row);
        }

        private sealed class And : Expr
        {
            public Expr Left { get; init; }
            public Expr Right { get; init; }
            public override bool IsCondition => true;
            public override object Evaluate(SpikeItem row) => (bool)Left.Evaluate(row) && (bool)Right.Evaluate(row);
        }

        private sealed class Case : Expr
        {
            public Expr When { get; init; }
            public Expr Then { get; init; }
            public Expr Else { get; init; }
            public override bool IsCondition => false;
            public override object Evaluate(SpikeItem row) => (bool)When.Evaluate(row) ? Then.Evaluate(row) : Else.Evaluate(row);
        }

        // ---- the rule ------------------------------------------------------------------------------------

        private sealed class Renderer
        {
            private readonly bool mBooleanIsValue;
            private readonly string mPrefix;
            public bool UsesTrue { get; private set; }
            public bool UsesFalse { get; private set; }

            public Renderer(bool booleanIsValue, SqlDbLanguageSpecifics specifics)
            {
                mBooleanIsValue = booleanIsValue;
                mPrefix = specifics.ParameterInQueryPrefix;
            }

            private string True { get { UsesTrue = true; return mPrefix + "btrue"; } }
            private string False { get { UsesFalse = true; return mPrefix + "bfalse"; } }

            public string Condition(Expr e)
            {
                if (!e.IsCondition)
                    return $"({Value(e)} = {True})";
                return e switch
                {
                    Cmp c => $"({Value(c.Left)} {c.Op} {Value(c.Right)})",
                    Not n => $"(NOT {Condition(n.Operand)})",
                    And a => $"({Condition(a.Left)} AND {Condition(a.Right)})",
                    _ => throw new NotSupportedException(e.GetType().Name),
                };
            }

            public string Value(Expr e)
            {
                if (e.IsCondition)
                    return mBooleanIsValue ? Condition(e) : $"(CASE WHEN {Condition(e)} THEN {True} ELSE {False} END)";
                return e switch
                {
                    Col c => c.Name,
                    Num n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Case c => $"(CASE WHEN {Condition(c.When)} THEN {Value(c.Then)} ELSE {Value(c.Else)} END)",
                    _ => throw new NotSupportedException(e.GetType().Name),
                };
            }

            public void Bind(SqlDbQuery query)
            {
                if (UsesTrue)
                    query.BindParam<bool>("btrue", true);   // the driver encodes it (Oracle: 'true')
                if (UsesFalse)
                    query.BindParam<bool>("bfalse", false);
            }
        }

        // ---- the cases -----------------------------------------------------------------------------------

        private static readonly Col Flag = new Col { Name = "flag", Value = r => r.Flag };
        private static readonly Col Qty = new Col { Name = "qty", Value = r => r.Qty };
        private static readonly Col Price = new Col { Name = "price", Value = r => r.Price };
        private static readonly Cmp QtyOver3 = new Cmp { Op = ">", Left = Qty, Right = new Num { Value = 3 } };

        // where: rows selected by the condition
        private static readonly (string Name, Expr Where)[] gWhere =
        {
            ("bool column", Flag),
            ("NOT bool column", new Not { Operand = Flag }),
            ("bool column = comparison", new Cmp { Op = "=", Left = Flag, Right = QtyOver3 }),
            ("NOT comparison", new Not { Operand = QtyOver3 }),
            ("bool column AND NOT comparison", new And { Left = Flag, Right = new Not { Operand = new Cmp { Op = ">", Left = Price, Right = new Num { Value = 5 } } } }),
        };

        // select: one projected value per row
        private static readonly (string Name, Expr Value, Type Type)[] gSelect =
        {
            ("comparison as a value", QtyOver3, typeof(bool)),
            ("CASE with a bool column as the condition", new Case { When = Flag, Then = Qty, Else = new Num { Value = 0 } }, typeof(int)),
            ("CASE with NOT comparison as the condition", new Case { When = new Not { Operand = QtyOver3 }, Then = new Num { Value = 1 }, Else = new Num { Value = 2 } }, typeof(int)),
        };

        private readonly SqlConnectionFixtureBase mFixture;

        public SpikeBooleanNormalisation(SqlConnectionFixtureBase fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string, bool> Connections()
        {
            var data = new TheoryData<string, bool>();
            foreach (string name in SqlConnectionSources.SqlConnectionNames("+sqlite,+mssql,+oracle"))
            {
                bool booleanIsValue = AppConfiguration.Instance.GetSqlConnection(name).Driver == "sqlite";
                data.Add(name, booleanIsValue);
                if (booleanIsValue)
                    data.Add(name, false);   // the general form must work on a "boolean is a value" engine too
            }
            return data;
        }

        [Theory]
        [MemberData(nameof(Connections))]
        public void OneRuleOnEveryEngine(string connectionName, bool booleanIsValue)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            SpikeSupport.Seed(connection);
            try
            {
                SqlDbLanguageSpecifics specifics = connection.GetLanguageSpecifics();
                TableDescriptor items = AllEntities.Get<SpikeItem>().TableDescriptor;
                var rows = SpikeSupport.Items.Select(i => new SpikeItem { Name = i.Name, Qty = i.Qty, Price = i.Price, Flag = i.Flag }).ToList();
                var failures = new List<string>();

                foreach (var (name, where) in gWhere)
                {
                    var renderer = new Renderer(booleanIsValue, specifics);
                    string sql = $"SELECT name FROM {items.Name} WHERE {renderer.Condition(where)} ORDER BY id";
                    try
                    {
                        var actual = SpikeSupport.ReadAll(connection, sql, renderer.Bind).Select(r => (string)r[0]).ToList();
                        var expected = rows.Where(r => (bool)where.Evaluate(r)).Select(r => r.Name).ToList();
                        if (!actual.SequenceEqual(expected))
                            failures.Add($"{name}: [{string.Join(",", actual)}] expected [{string.Join(",", expected)}]; {sql}");
                    }
                    catch (Exception e) when (e is not Xunit.Sdk.XunitException)
                    {
                        failures.Add($"{name}: {e.GetType().Name}: {e.Message}; {sql}");
                    }
                }

                foreach (var (name, value, type) in gSelect)
                {
                    var renderer = new Renderer(booleanIsValue, specifics);
                    string sql = $"SELECT {renderer.Value(value)} AS v FROM {items.Name} ORDER BY id";
                    try
                    {
                        var actual = new List<object>();
                        using (SqlDbQuery query = connection.GetQuery(sql, true))
                        {
                            renderer.Bind(query);
                            query.ExecuteReader();
                            while (query.ReadNext())
                                actual.Add(query.GetValue(0, type));
                        }
                        var expected = rows.Select(r => Convert.ChangeType(value.Evaluate(r), type, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                        if (!actual.SequenceEqual(expected))
                            failures.Add($"{name}: [{string.Join(",", actual)}] expected [{string.Join(",", expected)}]; {sql}");
                    }
                    catch (Exception e) when (e is not Xunit.Sdk.XunitException)
                    {
                        failures.Add($"{name}: {e.GetType().Name}: {e.Message}; {sql}");
                    }
                }

                failures.Should().BeEmpty();
            }
            finally
            {
                SpikeSupport.Drop(connection);
            }
        }
    }
}
