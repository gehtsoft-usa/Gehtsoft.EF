using System;
using System.Collections.Generic;
using System.Data;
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
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Schema;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>
    /// The safety net of Phase 4 step 0 (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the text the entity layer sends,
    /// per dialect, for the shapes existing tests depend on (parentheses of WHERE and ON, function wraps, IN lists,
    /// subqueries, JSON and geometry sides, aggregates, modify queries). Aliases and parameter names are normalised in
    /// order of first appearance; everything else, parentheses included, must stay as recorded.
    ///
    /// The texts are recorded once into <c>entity-text.golden.txt</c> next to this file
    /// (<c>EF_ENTITY_GOLDEN=record</c>). A step that changes a text on purpose records again, and the difference is
    /// reviewed in the commit.
    /// </summary>
    public partial class EntityTextGoldenTests
    {
        private sealed class DialectConnection : DummySqlConnection
        {
            private readonly SqlDbLanguageSpecifics mSpecifics;

            public DialectConnection(SqlDbLanguageSpecifics specifics) => mSpecifics = specifics;

            public override SqlDbLanguageSpecifics GetLanguageSpecifics() => mSpecifics ?? base.GetLanguageSpecifics();

            public override HierarchicalSelectQueryBuilder GetHierarchicalSelectQueryBuilder(TableDescriptor descriptor, TableDescriptor.ColumnInfo parentReferenceColumn, string rootParameter = null)
                => new HierarchicalSelectQueryBuilder(GetLanguageSpecifics(), descriptor, parentReferenceColumn, rootParameter);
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

        private static readonly byte[] gPoint = { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 240, 63, 0, 0, 0, 0, 0, 0, 0, 64 };

        private static string Sent(EntityQuery query)
        {
            query.PrepareQuery();
            return query.Query.CommandText.ToString();
        }

        // case name -> the texts of the case, in order
        private static IEnumerable<(string Name, Func<SqlDbConnection, IEnumerable<string>> Texts)> Cases()
        {
            yield return ("where-eq-value", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.IntValue)).Eq(5);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-and-or", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.IntValue)).Gt(1);
                q.Where.Or().Property(nameof(QmsMain.Text)).Like("a%");
                q.Where.And().Property(nameof(QmsMain.Flag)).Eq(true);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-group-not", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.AddGroup(LogOp.And, g =>
                {
                    g.Property(nameof(QmsMain.IntValue)).Eq(1);
                    g.Or().Property(nameof(QmsMain.IntValue)).Eq(2);
                });
                q.Where.Add(LogOp.And | LogOp.Not).Property(nameof(QmsMain.Text)).IsNull();
                q.Where.And().Property(nameof(QmsMain.OptionalDate)).NotNull();
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-in-values", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.IntValue)).In().Values(1, 2, 3);
                q.Where.Property(nameof(QmsMain.Text)).NotIn().Values("a", "b");
                return new[] { Sent(q) };
            });
            yield return ("where-parameter", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.IntValue)).Eq().Parameter("user_value");
                q.Where.Property(nameof(QmsMain.IntValue)).In().Parameters(new[] { "v1", "v2" });
                return new[] { Sent(q) };
            });
            yield return ("where-functions", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.Text)).ToUpper().Eq().Value("ABC");
                q.Where.Property(nameof(QmsMain.Text)).Length().Gt(3);
                q.Where.Property(nameof(QmsMain.RealValue)).Round(2).Le(1.5);
                q.Where.Property(nameof(QmsMain.Text)).Left(2).Eq().Value("ab").ToUpper();
                return new[] { Sent(q) };
            });
            yield return ("where-joined-path", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property($"{nameof(QmsMain.Dict)}.{nameof(QmsDict.Code)}").Eq("x");
                q.Where.Property(nameof(QmsMain.Dict)).Eq(1);
                return new[] { Sent(q) };
            });
            yield return ("where-in-entity-subquery", c =>
            {
                using var sub = c.GetSelectEntitiesQueryBase(typeof(QmsDict));
                sub.AddToResultset(nameof(QmsDict.Id));
                sub.Where.Property(nameof(QmsDict.Code)).Eq("x");
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.Dict)).In(sub);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-exists-correlated", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                using var sub = c.GetSelectEntitiesQueryBase(typeof(QmsDict));
                sub.AddToResultset(nameof(QmsDict.Id));
                sub.Where.Property(nameof(QmsDict.Id)).Eq().Reference(q.GetReference(nameof(QmsMain.OptionalDict)));
                sub.Where.Property(nameof(QmsDict.Name)).Like("n%");
                q.Where.Exists(sub);
                q.Where.NotExists(c.GetSelectEntitiesQueryBase(typeof(QmsDict)).SelectBuilder);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("where-builder-subquery", c =>
            {
                var builder = new SelectQueryBuilder(c.GetLanguageSpecifics(), AllEntities.Get<QmsDict>().TableDescriptor);
                builder.AddToResultset(AllEntities.Get<QmsDict>().TableDescriptor[nameof(QmsDict.Id)]);
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.Dict)).In(builder);
                return new[] { Sent(q) };
            });
            yield return ("join-auto", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsMain));
                return new[] { Sent(q) };
            });
            yield return ("join-add-entity", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase(typeof(QmsMain));
                q.AddToResultset(nameof(QmsMain.Id));
                q.AddEntity(typeof(QmsDict), nameof(QmsMain.OptionalDict), true);
                q.AddToResultset(typeof(QmsDict), nameof(QmsDict.Code), "code");
                q.AddEntity(typeof(QmsDict), TableJoinType.Left, typeof(QmsMain), 0, nameof(QmsMain.Dict), CmpOp.Eq, typeof(QmsDict), 1, nameof(QmsDict.Id));
                return new[] { Sent(q) };
            });
            yield return ("aggregates-group-having-order", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase(typeof(QmsMain));
                q.AddToResultset(nameof(QmsMain.Text));
                q.AddToResultset(AggFn.Count, null, "n");
                q.AddToResultset(AggFn.Sum, nameof(QmsMain.IntValue), "total");
                q.AddGroupBy(nameof(QmsMain.Text));
                q.Having.Property(nameof(QmsMain.IntValue)).Sum().Gt(10);
                q.AddOrderBy(nameof(QmsMain.Text), SortDir.Desc);
                q.Where.Property(nameof(QmsMain.Flag)).Eq(true);
                return new[] { Sent(q) };
            });
            yield return ("paging", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsDict));
                q.AddOrderBy(nameof(QmsDict.Code));
                q.Skip = 10;
                q.Limit = 5;
                return new[] { Sent(q) };
            });
            yield return ("count", c =>
            {
                using var q = c.GetSelectEntitiesCountQuery(typeof(QmsMain));
                q.Where.Property(nameof(QmsMain.IntValue)).Ge(2);
                return new[] { Sent(q) };
            });
            yield return ("resultset-subquery", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase(typeof(QmsMain));
                q.AddToResultset(nameof(QmsMain.Id));
                using var sub = c.GetSelectEntitiesQueryBase(typeof(QmsDict));
                sub.AddToResultset(AggFn.Count, null);
                sub.Where.Property(nameof(QmsDict.Code)).Eq("x");
                q.AddToResultset(sub, typeof(int), "cnt");
                return new[] { Sent(q) };
            });
            yield return ("json-resultset-order", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase(typeof(QmsJson));
                q.AddToResultset(nameof(QmsJson.Id));
                q.AddJsonValueToResultset<QmsJson>(nameof(QmsJson.Data), "$.city", DbType.String, "city");
                q.AddJsonValueToOrderBy<QmsJson>(nameof(QmsJson.Data), "$.age", DbType.Int32);
                return new[] { Sent(q) };
            });
            yield return ("json-where", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsJson));
                q.Where.JsonProperty(nameof(QmsJson.Data), "$.age", DbType.Int32).Gt(18);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("json-where-in", c =>
            {
                using var q = c.GetSelectEntitiesQuery(typeof(QmsJson));
                q.Where.JsonProperty(nameof(QmsJson.Data), "$.city", DbType.String).In().Values("a", "b");
                return new[] { Sent(q) };
            });
            yield return ("geo", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase(typeof(QmsGeo));
                q.AddToResultset(nameof(QmsGeo.Id));
                q.AddGeometryScalarToResultset<QmsGeo>(SqlGeoFunctionId.Area, nameof(QmsGeo.Shape), DbType.Double, "area");
                q.Where.GeoPredicateOf<QmsGeo>(nameof(QmsGeo.Shape), SqlGeoPredicateId.Intersects, gPoint);
                q.Where.GeoScalarOf<QmsGeo>(nameof(QmsGeo.Shape), SqlGeoFunctionId.Distance, gPoint).Le(100);
                return new[] { q.Where.ToString(), Sent(q) };
            });
            yield return ("insert-update-delete", c =>
            {
                using var insert = c.GetInsertEntityQuery(typeof(QmsMain));
                using var update = c.GetUpdateEntityQuery(typeof(QmsMain));
                using var delete = c.GetDeleteEntityQuery(typeof(QmsMain));
                return new[] { Sent(insert), Sent(update), Sent(delete) };
            });
            yield return ("multi-update-delete", c =>
            {
                using var update = c.GetMultiUpdateEntityQuery(typeof(QmsDict));
                update.AddUpdateColumn(nameof(QmsDict.Name), "n");
                update.Where.Property(nameof(QmsDict.Code)).Eq("x");
                using var delete = c.GetMultiDeleteEntityQuery(typeof(QmsDict));
                delete.Where.Property(nameof(QmsDict.Code)).Like("x%");
                return new[] { Sent(update), Sent(delete) };
            });
            yield return ("insert-select", c =>
            {
                using var select = c.GetSelectEntitiesQueryBase(typeof(QmsDict));
                select.AddToResultset(nameof(QmsDict.Code));
                select.AddToResultset(nameof(QmsDict.Name));
                select.Where.Property(nameof(QmsDict.Code)).Eq("x");
                using var q = c.GetInsertSelectEntityQuery(typeof(QmsDict), select);
                return new[] { Sent(q) };
            });
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        internal static string Normalize(string text, string parameterPrefix)
        {
            text = QueryNames.Resolve(text);
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var parameter = new Regex($@"(?<![\w{Regex.Escape(parameterPrefix)}]){Regex.Escape(parameterPrefix)}(\w+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            text = parameter.Replace(text, m =>
            {
                if (!names.TryGetValue(m.Groups[1].Value, out string name))
                    names[m.Groups[1].Value] = name = "p" + (names.Count + 1);
                return parameterPrefix + name;
            });
            return Whitespace().Replace(text, " ").Trim();
        }

        private static string Record()
        {
            var output = new StringBuilder();
            foreach (var (dialect, create) in gDialects)
            {
                foreach (var (name, texts) in Cases())
                {
                    output.Append("### ").Append(name).Append(" / ").Append(dialect).Append('\n');
                    using var connection = new DialectConnection(create());
                    string prefix = connection.GetLanguageSpecifics().ParameterInQueryPrefix;
                    try
                    {
                        foreach (string text in texts(connection).ToArray())
                            output.Append(Normalize(text, prefix)).Append('\n');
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
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Test", "QueryModel", "Entity", "entity-text.golden.txt");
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
        public void EntityTexts_AreAsRecorded()
        {
            string current = Record();
            string file = GoldenFile();
            if (Environment.GetEnvironmentVariable("EF_ENTITY_GOLDEN") == "record")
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

        [Fact]
        public void Normalize_RenamesAliasesAndParametersInOrder()
        {
            string e = QueryNames.Placeholder("entity");
            string a = QueryNames.Placeholder("auto");
            Normalize($"SELECT {e}.x FROM t AS {e} WHERE {e}.y = @{a}_1 AND {e}.z  IN (@{a}_2, @{a}_1)", "@")
                .Should().Be("SELECT entity0.x FROM t AS entity0 WHERE entity0.y = @p1 AND entity0.z IN (@p2, @p1)");
        }
    }
}
