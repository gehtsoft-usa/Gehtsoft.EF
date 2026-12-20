using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Entity;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

using Vt = Gehtsoft.EF.Db.SqlDb.EntityQueries.DynamicPropertyValueType;

namespace Gehtsoft.EF.Test.QueryModel.DynamicProps
{
    /// <summary>
    /// The safety net of Phase 5 step 0 (CLAUDE/QUERY_MODEL/PHASE_5/PHASE_5_PLAN.md): the text the fluent
    /// dynamic-property API makes, per dialect, for every shape it has today: a condition as a subquery or on a projected
    /// key, the resultset (plain, aggregated, count), ORDER BY, GROUP BY and HAVING, two types of one property, the
    /// condition inside an entity subquery, a count, a page, the owner statements of multi-delete and multi-update.
    /// A shape that throws today is recorded as the throw. Aliases and parameter names are normalised in order of first
    /// appearance, as in <see cref="EntityTextGoldenTests"/>.
    ///
    /// Recorded into <c>dynamic-property-text.golden.txt</c> next to this file (<c>EF_DPROP_GOLDEN=record</c>). A step
    /// that changes a text on purpose records again, and the difference is reviewed in the commit.
    /// </summary>
    public partial class DynamicPropertyTextGoldenTests
    {
        private sealed class DialectConnection : DummySqlConnection
        {
            private readonly SqlDbLanguageSpecifics mSpecifics;

            public DialectConnection(SqlDbLanguageSpecifics specifics) => mSpecifics = specifics;

            public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mSpecifics ?? base.GetLanguageSpecifics();
        }

        private static readonly (string Name, Func<SqlDbLanguageSpecifics> Create)[] gDialects =
        {
            ("standard", () => null),
            ("mssql", () => new MssqlDbLanguageSpecifics()),
            ("oracle", () => new OracleDbLanguageSpecifics()),
            ("pgsql", () => new PostgresDbLanguageSpecifics()),
            ("sqlite", () => new SqliteDbLanguageSpecifics()),
            ("mysql8", () => new MySql8LanguageSpecifics()),
            ("mariadb", () => new MariaDbLanguageSpecifics()),
        };

        private static string Sent(EntityQuery query)
        {
            query.PrepareQuery();
            return query.Query.CommandText.ToString();
        }

        private static SelectEntitiesQueryBase Owners(SqlDbConnection c)
        {
            var q = c.GetSelectEntitiesQueryBase<QmdpOwner>();
            q.AddToResultset(nameof(QmdpOwner.Id));
            return q;
        }

        // case name -> the texts of the case, in order
        private static IEnumerable<(string Name, Func<SqlDbConnection, IEnumerable<string>> Texts)> Cases()
        {
            yield return ("where-subquery", c =>
            {
                using var q = Owners(c);
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                return new[] { Sent(q) };
            });
            yield return ("where-operators-and-types", c =>
            {
                using var q = Owners(c);
                q.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(5);
                q.Where.DynamicPropertyOf<QmdpOwner>("weight").Ls(1.5);
                q.Where.DynamicPropertyOf<QmdpOwner>("active").Eq(true);
                q.Where.DynamicPropertyOf<QmdpOwner>("born").Le(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Like("r%");
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Neq("blue");
                q.Where.DynamicPropertyOf<QmdpOwner>("big").Gt(5_000_000_000L);
                return new[] { Sent(q) };
            });
            yield return ("where-with-regular-and-groups", c =>
            {
                using var q = Owners(c);
                q.Where.Property(nameof(QmdpOwner.Name)).Like("a%");
                q.Where.AddGroup(LogOp.Or, g =>
                {
                    g.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                    g.Or().DynamicPropertyOf<QmdpOwner>("size").Gt(3);
                });
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-not", c =>
            {
                using var q = Owners(c);
                q.Where.AndNot().DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                q.Where.OrNot().DynamicPropertyOf<QmdpOwner>("size").Eq(5);
                return new[] { Sent(q) };
            });
            yield return ("where-projected-first", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                q.Where.AndNot().DynamicPropertyOf<QmdpOwner>("color").Eq("blue");
                return new[] { Sent(q) };
            });
            yield return ("where-projected-after", c =>
            {
                using var q = Owners(c);
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                q.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                return new[] { Sent(q) };
            });
            yield return ("where-projected-other-type", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.String, "size");
                q.Where.DynamicPropertyOf<QmdpOwner>("size").Eq(10);
                return new[] { Sent(q) };
            });
            yield return ("resultset-every-type", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("s", Vt.String, "s");
                q.AddDynamicPropertyToResultset<QmdpOwner>("i", Vt.Integer, "i");
                q.AddDynamicPropertyToResultset<QmdpOwner>("l", Vt.Long, "l");
                q.AddDynamicPropertyToResultset<QmdpOwner>("r", Vt.Real, "r");
                q.AddDynamicPropertyToResultset<QmdpOwner>("b", Vt.Boolean, "b");
                q.AddDynamicPropertyToResultset<QmdpOwner>("d", Vt.DateTime, "d");
                q.AddDynamicPropertyToResultset<QmdpOwner>("noalias", Vt.String);
                return new[] { Sent(q) };
            });
            yield return ("resultset-aggregates", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmdpOwner>();
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Min, "size", Vt.Integer, "mn");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Max, "size", Vt.Integer, "mx");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Sum, "weight", Vt.Real, "sm");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Avg, "weight", Vt.Real, "av");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Count, "color", Vt.String, "cnt");
                return new[] { Sent(q) };
            });
            yield return ("two-types-of-one-property", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("p", Vt.String, "s");
                q.AddDynamicPropertyToResultset<QmdpOwner>("p", Vt.Integer, "i");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Max, "p", Vt.String, "m");
                return new[] { Sent(q) };
            });
            yield return ("order-group-having-after-projection", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmdpOwner>();
                q.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                q.AddDynamicPropertyToResultset<QmdpOwner>(AggFn.Sum, "size", Vt.Integer, "total");
                q.AddDynamicPropertyToGroupBy<QmdpOwner>("color", Vt.String);
                q.HavingDynamicPropertyOf<QmdpOwner>("size", Vt.Integer).Sum().Gt(10);
                q.AddDynamicPropertyToOrderBy<QmdpOwner>("color", Vt.String, SortDir.Desc);
                return new[] { Sent(q) };
            });
            yield return ("order-not-projected", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToOrderBy<QmdpOwner>("size", Vt.Integer);
                return new[] { Sent(q) };
            });
            yield return ("group-not-projected", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmdpOwner>();
                q.AddToResultset(AggFn.Count, nameof(QmdpOwner.Id), "cnt");
                q.AddDynamicPropertyToGroupBy<QmdpOwner>("color", Vt.String);
                return new[] { Sent(q) };
            });
            yield return ("having-not-projected", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmdpOwner>();
                q.AddToResultset(AggFn.Count, nameof(QmdpOwner.Id), "cnt");
                q.HavingDynamicPropertyOf<QmdpOwner>("size", Vt.Integer).Sum().Gt(10);
                return new[] { Sent(q) };
            });
            yield return ("in-entity-subquery", c =>
            {
                using var owners = Owners(c);
                owners.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                using var q = c.GetSelectEntitiesQuery<QmdpItem>();
                q.Where.Property(nameof(QmdpItem.Owner)).In().Query(owners);
                return new[] { Sent(q) };
            });
            yield return ("exists-entity-subquery", c =>
            {
                using var owners = c.GetSelectEntitiesQueryBase<QmdpOwner>();
                owners.AddToResultset(nameof(QmdpOwner.Id));
                owners.Where.DynamicPropertyOf<QmdpOwner>("size").Gt(3);
                using var q = c.GetSelectEntitiesQuery<QmdpItem>();
                q.Where.Exists(owners);
                return new[] { Sent(q) };
            });
            yield return ("count", c =>
            {
                using var q = c.GetSelectEntitiesCountQuery<QmdpOwner>();
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                return new[] { Sent(q) };
            });
            yield return ("page", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("size", Vt.Integer, "size");
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                q.AddOrderBy(nameof(QmdpOwner.Name));
                q.Skip = 2;
                q.Limit = 3;
                return new[] { Sent(q) };
            });
            yield return ("multi-delete-owner-statement", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmdpOwner>();
                q.Where.DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                q.Where.Property(nameof(QmdpOwner.Name)).Eq("a");
                return new[] { Sent(q) };
            });
            yield return ("multi-update-owner-statement", c =>
            {
                using var q = c.GetMultiUpdateEntityQuery<QmdpOwner>();
                q.AddUpdateColumn(nameof(QmdpOwner.Name), "x");
                q.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(5);
                return new[] { Sent(q) };
            });
            // Phase 5 step 2: the absence check, the same form in every position
            yield return ("is-null-not-null", c =>
            {
                using var q = Owners(c);
                q.Where.DynamicPropertyOf<QmdpOwner>("color").IsNull();
                q.Where.Or().DynamicPropertyOf<QmdpOwner>("size").NotNull();
                q.Where.AndNot().DynamicPropertyOf<QmdpOwner>("weight").IsNull();
                return new[] { Sent(q) };
            });
            yield return ("is-null-with-a-projection", c =>
            {
                using var q = Owners(c);
                q.AddDynamicPropertyToResultset<QmdpOwner>("color", Vt.String, "color");
                q.Where.DynamicPropertyOf<QmdpOwner>("color").IsNull();
                return new[] { Sent(q) };
            });
            // Phase 5 step 3: NOT over a comparison in an UPDATE / DELETE is pushed down into the subqueries
            yield return ("not-multi-delete-owner-statement", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmdpOwner>();
                q.Where.AndNot().DynamicPropertyOf<QmdpOwner>("color").Eq("red");
                return new[] { Sent(q) };
            });
            yield return ("not-group-multi-update-owner-statement", c =>
            {
                using var q = c.GetMultiUpdateEntityQuery<QmdpOwner>();
                q.AddUpdateColumn(nameof(QmdpOwner.Name), "x");
                using (q.Where.AddGroup(LogOp.Not))
                {
                    q.Where.DynamicPropertyOf<QmdpOwner>("size").Ge(5);
                    q.Where.Or().Property(nameof(QmdpOwner.Name)).Eq("a");
                    q.Where.Or().DynamicPropertyOf<QmdpOwner>("color").IsNull();
                }
                return new[] { Sent(q) };
            });
            yield return ("is-null-multi-delete-owner-statement", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmdpOwner>();
                q.Where.DynamicPropertyOf<QmdpOwner>("color").NotNull();
                return new[] { Sent(q) };
            });
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        private static string Record()
        {
            var output = new StringBuilder();
            foreach (var (dialect, create) in gDialects)
            {
                foreach (var (name, texts) in Cases())
                {
                    output.Append("### ").Append(name).Append(" / ").Append(dialect).Append('\n');
                    using var connection = new DialectConnection(create());
                    string prefix = connection.GetLanguageSpecifics().Generator.ParameterPrefix;
                    try
                    {
                        foreach (string text in texts(connection).ToArray())
                            output.Append(EntityTextGoldenTests.Normalize(text, prefix)).Append('\n');
                    }
                    catch (Exception e)
                    {
                        output.Append("!throws ").Append(e.GetType().Name).Append(": ").Append(Whitespace().Replace(e.Message, " ")).Append('\n');
                    }
                }
            }
            return output.ToString();
        }

        private static string GoldenFile()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Test", "QueryModel", "DynamicProps", "dynamic-property-text.golden.txt");
        }

        private static Dictionary<string, string> Blocks(string text)
        {
            var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string block in text.Replace("\r\n", "\n").Split(new[] { "### " }, StringSplitOptions.RemoveEmptyEntries))
            {
                int end = block.IndexOf('\n');
                blocks[block.Substring(0, end)] = block.Substring(end + 1);
            }
            return blocks;
        }

        [Fact]
        public void DynamicPropertyTexts_AreAsRecorded()
        {
            string current = Record();
            string file = GoldenFile();
            if (Environment.GetEnvironmentVariable("EF_DPROP_GOLDEN") == "record")
            {
                File.WriteAllText(file, current);
                return;
            }

            var expected = Blocks(File.ReadAllText(file));
            var actual = Blocks(current);
            var differences = new List<string>();
            foreach (var (key, text) in actual)
            {
                if (!expected.TryGetValue(key, out string recorded))
                    differences.Add($"{key}: not recorded");
                else if (recorded != text)
                    differences.Add($"{key}:\n  recorded: {recorded.Replace("\n", "\n            ")}\n  now:      {text.Replace("\n", "\n            ")}");
            }
            differences.AddRange(expected.Keys.Where(k => !actual.ContainsKey(k)).Select(k => $"{k}: no longer produced"));
            differences.Should().BeEmpty(string.Join("\n", differences));
        }
    }
}
