using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Entity;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Linq
{
    /// <summary>
    /// The safety net of Phase 6 step 0 (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md): the text LINQ makes, per dialect,
    /// for every shape it translates: through the adapters of the entity queries (resultset, ORDER BY, GROUP BY, the
    /// join condition, the condition, the update column) and through the provider (<c>CompileToQuery</c>). A shape that
    /// throws today is recorded as the throw. Aliases and parameter names are normalised in order of first appearance,
    /// as in <see cref="EntityTextGoldenTests"/>.
    ///
    /// Recorded into <c>linq-text.golden.txt</c> next to this file (<c>EF_LINQ_GOLDEN=record</c>). When the text changes on
    /// purpose (step 2: the generator's parentheses), the old and the new file are compared by the equivalence check of
    /// step 1 before the new one is recorded.
    /// </summary>
    public partial class LinqTextGoldenTests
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

        private static readonly byte[] gWkb = { 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 240, 63, 0, 0, 0, 0, 0, 0, 0, 64 };

        private static string Sent(EntityQuery query)
        {
            query.PrepareQuery();
            return query.Query.CommandText.ToString();
        }

        private static SelectEntitiesQueryBase Items(SqlDbConnection c)
        {
            var q = c.GetSelectEntitiesQueryBase<QmlItem>();
            q.AddToResultset(nameof(QmlItem.Id));
            return q;
        }

        private static string[] Where(SqlDbConnection c, Expression<Func<QmlItem, bool>> condition)
        {
            using var q = Items(c);
            q.Where.Expression(condition);
            return new[] { Sent(q) };
        }

        private static string[] Owners(SqlDbConnection c, Action<SelectEntitiesQueryBase> build)
        {
            using var q = c.GetSelectEntitiesQueryBase<QmlOwner>();
            q.AddToResultset(nameof(QmlOwner.Id));
            build(q);
            return new[] { Sent(q) };
        }

        private static string[] Provider<T>(SqlDbConnection c, Expression<Action<QueryableEntity<T>>> expression)
        {
            var provider = new QueryableEntityProvider(new ExistingConnectionFactory(c));
            using var compiled = provider.CompileToQuery(c, expression);
            return new[] { Sent(compiled.Query) };
        }

        // case name -> the texts of the case, in order
#pragma warning disable CA1862, CA1866, CA1847, CA1310 // expression trees translated to SQL: the plain string overloads are required
        private static IEnumerable<(string Name, Func<SqlDbConnection, IEnumerable<string>> Texts)> Cases()
        {
            // ---- conditions through the adapter (Where.Expression) ----
            yield return ("where-comparisons", c => Where(c, e => e.Amount > 5 && e.Price <= 2.5 || e.Name != "x"));
            yield return ("where-comparisons-all", c => Where(c, e => e.Amount == 1 || e.Amount != 2 || e.Amount < 3 || e.Amount >= 4 || e.Price > 0.5));
            yield return ("where-arithmetic", c => Where(c, e => e.Amount + 1 > e.Price * 2 - e.Amount / 3 && -e.Amount < 0));
            yield return ("where-nested-logic", c => Where(c, e => (e.Amount > 1 || e.Price > 1) && !(e.Name == "a" || e.Name == "b")));
            yield return ("where-not", c => Where(c, e => !(e.Amount > 5) && !e.Active));
            yield return ("where-bool-column", c => Where(c, e => e.Active));
            yield return ("where-bool-compared", c => Where(c, e => e.Active == false || e.Active != true));
            yield return ("where-null-checks", c => Where(c, e => e.Score == null || e.Name != null || null == e.Name));
            yield return ("where-captured-null", c =>
            {
                string name = null;
                int? score = null;
                return Where(c, e => e.Name == name && e.Score != score);
            });
            yield return ("where-nullable-value", c => Where(c, e => e.Score.Value > 3 && e.Score > 2));
            yield return ("where-enum", c => Where(c, e => e.Kind == QmlKind.Second));
            yield return ("where-captured", c =>
            {
                int x = 3;
                var when = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Unspecified);
                return Where(c, e => e.Amount == x && e.Created < when && e.Price > Math.Pow(x, 2));
            });
            yield return ("where-static-member", c => Where(c, e => e.Created < DateTime.MaxValue));
            yield return ("where-captured-condition", c =>
            {
                bool yes = true, no = false;
                var texts = new List<string>();
                texts.AddRange(Where(c, e => yes));
                texts.AddRange(Where(c, e => no));
                texts.AddRange(Where(c, e => yes && e.Amount > 1));
                texts.AddRange(Where(c, e => no || e.Amount > 1));
                return texts;
            });
            yield return ("where-navigation", c =>
            {
                using var q = Items(c);
                q.AddEntity<QmlCategory>();
                q.Where.Expression<QmlItem>(e => e.Category.Name == "x" && e.Category.Id > 1);
                return new[] { Sent(q) };
            });
            yield return ("where-whole-entity", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlCategory>();
                q.AddEntity<QmlItem, QmlCategory>(typeof(QmlItem), TableJoinType.Inner, (i, cat) => i.Category == cat);
                q.AddToResultset(nameof(QmlCategory.Id));
                q.Where.Expression<QmlItem, QmlCategory>((i, cat) => i.Name == cat.Name);
                return new[] { Sent(q) };
            });
            yield return ("where-single-condition", c =>
            {
                using var q = Items(c);
                q.Where.Property(nameof(QmlItem.Name)).Eq("a");
                q.Where.And().Expression<QmlItem>(e => e.Amount > 1);
                q.Where.Or().Expression<QmlItem>(e => e.Price < 1);
                return new[] { Sent(q) };
            });
            yield return ("where-logop", c =>
            {
                using var q = Items(c);
                q.Where.Expression<QmlItem>(e => e.Amount > 1);
                q.Where.Expression<QmlItem>(LogOp.Or, e => e.Amount < 0);
                return new[] { Sent(q) };
            });

            // ---- functions ----
            yield return ("functions-string", c => Where(c, e =>
                e.Name.ToUpper() == "A" && e.Name.ToLower().Trim() == "a" && e.Name.Length > 2 &&
                e.Name.StartsWith("a") && e.Name.TrimStart() == e.Name.TrimEnd() && e.Name + "!" == "a!"));
            yield return ("functions-sql-string", c => Where(c, e =>
                SqlFunction.Like(e.Name, "a%") && SqlFunction.Left(e.Name, 2) == "ab" && SqlFunction.Upper(e.Name) == SqlFunction.Lower(e.Name) &&
                SqlFunction.Trim(e.Name) == SqlFunction.TrimLeft(SqlFunction.TrimRight(e.Name)) && SqlFunction.Length(e.Name) > 1 &&
                SqlFunction.Concat(e.Name, "-", e.Name) == "a-a"));
            yield return ("functions-math", c => Where(c, e =>
                Math.Abs(e.Price) > 1 && Math.Round(e.Price) == 2 && Math.Round(e.Price, 1) == 2.5 &&
                SqlFunction.Abs(e.Amount) > 1 && SqlFunction.Round(e.Price, 2) > 1 && SqlFunction.Abs(e.Price) > 0));
            yield return ("functions-date", c => Where(c, e =>
                e.Created.Year == 2020 && e.Created.Month == 1 && e.Created.Day == 2 && e.Created.Hour == 3 && e.Created.Minute == 4 &&
                e.Created.Second == 5 && SqlFunction.Year(e.Created) == 2020 && SqlFunction.Second(e.Created) == 5));
            yield return ("conversions", c => Where(c, e =>
                (double)e.Amount > 1 && (int)e.Price == 2 && (long)e.Amount > 1 && e.Amount.ToString() == "5" &&
                SqlFunction.ToString(e.Price) == "1" && SqlFunction.ToInteger(e.Name) == 1 && SqlFunction.ToDouble(e.Name) > 1 &&
                (int)e.Kind == 1 && e.Created.ToString() != "x"));
            yield return ("conversions-dates", c => Where(c, e => SqlFunction.ToDate(e.Name) > e.Created && SqlFunction.ToTimestamp(e.Name) > e.Created));

            // ---- ternary ----
            yield return ("ternary-value", c =>
            {
                using var q = Items(c);
                q.AddToResultset<QmlItem, int>(e => e.Amount > 5 ? 1 : 0, "t");
                q.AddToResultset<QmlItem, string>(e => e.Name == null ? "none" : e.Name, "n");
                return new[] { Sent(q) };
            });
            yield return ("ternary-condition", c => Where(c, e => e.Score > 5 ? e.Active : !e.Active));
            yield return ("ternary-captured", c =>
            {
                bool flag = true;
                var texts = new List<string>();
                texts.AddRange(Where(c, e => (flag ? e.Amount : e.Score.Value) > 3));
                texts.AddRange(Where(c, e => flag ? e.Amount > 3 : e.Price > 3));
                return texts;
            });
            yield return ("ternary-nested-test", c => Where(c, e => ((e.Amount > 1 ? e.Active : false) ? 1 : 2) == 1));

            // ---- resultset, order, group ----
            yield return ("resultset-expressions", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlItem>();
                q.AddEntity<QmlCategory>();
                q.AddToResultset<QmlItem, int>(e => e.Amount, "a");
                q.AddToResultset<QmlItem, int>(e => e.Amount * 2 + 1, null);
                q.AddToResultset<QmlItem, string>(e => e.Name + "!", "n");
                q.AddToResultset<QmlItem, QmlCategory, string>((e, cat) => e.Name + cat.Name, "nn");
                q.AddToResultset<QmlItem, int>(e => e.Name.Length, "len");
                return new[] { Sent(q) };
            });
            yield return ("resultset-condition-as-value", c =>
            {
                using var q = Items(c);
                q.AddToResultset<QmlItem, bool>(e => e.Amount > 5, "big");
                q.AddToResultset<QmlItem, bool>(e => e.Active, "act");
                return new[] { Sent(q) };
            });
            yield return ("resultset-aggregates", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlItem>();
                q.AddToResultset<QmlItem, int>(e => SqlFunction.Count(), "cnt");
                q.AddToResultset<QmlItem, int>(e => SqlFunction.Sum(e.Amount), "sm");
                q.AddToResultset<QmlItem, double>(e => SqlFunction.Avg(e.Price), "av");
                q.AddToResultset<QmlItem, int>(e => SqlFunction.Min(e.Amount + 1), "mn");
                q.AddToResultset<QmlItem, string>(e => SqlFunction.Max(e.Name), "mx");
                return new[] { Sent(q) };
            });
            yield return ("order-group-having", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlItem>();
                q.AddToResultset<QmlItem, QmlKind>(e => e.Kind, "k");
                q.AddToResultset<QmlItem, int>(e => SqlFunction.Sum(e.Amount), "s");
                q.AddGroupBy<QmlItem>(e => e.Kind);
                q.AddGroupBy<QmlItem>(e => e.Name.ToUpper());
                q.AddOrderBy<QmlItem>(e => e.Name, SortDir.Desc);
                q.AddOrderBy<QmlItem>(e => e.Amount * 2);
                return new[] { Sent(q) };
            });

            // ---- joins, update, delete ----
            yield return ("join-expression", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlCategory>();
                q.AddEntity<QmlItem, QmlCategory>(typeof(QmlItem), TableJoinType.Left, (i, cat) => i.Category == cat && i.Amount > 1);
                q.AddToResultset(nameof(QmlCategory.Name));
                return new[] { Sent(q) };
            });
            yield return ("join-occurrences", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlCategory>();
                q.AddEntity<QmlCategory, QmlItem[]>(typeof(QmlItem), TableJoinType.Inner, (cat, i) => i[0].Category == cat && i[0].Amount == 1);
                q.AddEntity<QmlCategory, QmlItem[]>(typeof(QmlItem), TableJoinType.Inner, (cat, i) => i[1].Category == cat && i[1].Amount == 2);
                q.AddToResultset<QmlItem[], int>(i => i[1].Amount, "a1");
                return new[] { Sent(q) };
            });
            yield return ("update-column", c =>
            {
                using var q = c.GetMultiUpdateEntityQuery<QmlItem>();
                q.AddUpdateColumn<QmlItem, int>(nameof(QmlItem.Amount), e => e.Amount + 1);
                q.AddUpdateColumn<QmlItem, string>(nameof(QmlItem.Name), e => e.Name.ToUpper());
                q.Where.Expression<QmlItem>(e => e.Id > 3 && e.Active);
                return new[] { Sent(q) };
            });
            yield return ("multi-delete", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmlItem>();
                q.Where.Expression<QmlItem>(e => e.Amount < 0 || e.Name == null);
                return new[] { Sent(q) };
            });
            yield return ("multi-delete-owner-of-properties", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmlOwner>();
                q.Where.Expression<QmlOwner>(o => o.Name == "a");
                return new[] { Sent(q) };
            });
            yield return ("multi-update-owner-of-properties", c =>
            {
                using var q = c.GetMultiUpdateEntityQuery<QmlOwner>();
                q.AddUpdateColumn(nameof(QmlOwner.Name), "z");
                q.Where.Expression<QmlOwner>(o => o.Name == "a");
                return new[] { Sent(q) };
            });

            // ---- subqueries ----
            yield return ("subquery-in", c =>
            {
                using var tags = c.GetSelectEntitiesQueryBase<QmlTag>();
                tags.AddToResultset(nameof(QmlTag.Owner));
                tags.Where.Expression<QmlTag>(t => t.Title == "x");
                var texts = new List<string>();
                texts.AddRange(Owners(c, q => q.Where.Expression<QmlOwner>(o => SqlFunction.In(o.Id, tags))));
                texts.AddRange(Owners(c, q => q.Where.Expression<QmlOwner>(o => SqlFunction.NotIn(o, tags))));
                texts.AddRange(Owners(c, q => q.Where.Expression<QmlOwner>(o => SqlFunction.In(o.Id, tags.SelectBuilder))));
                texts.AddRange(Owners(c, q => q.Where.Expression<QmlOwner>(o => SqlFunction.NotIn(o.Id, tags.SelectBuilder))));
                return texts;
            });
            yield return ("subquery-exists-correlated", c =>
            {
                var texts = new List<string>();
                using (var q = c.GetSelectEntitiesQueryBase<QmlOwner>())
                using (var tags = c.GetSelectEntitiesQueryBase<QmlTag>())
                {
                    q.AddToResultset(nameof(QmlOwner.Id));
                    tags.AddEntity<QmlOwner>();
                    tags.AddToResultset(nameof(QmlTag.Id));
                    var owner = q.GetReference(nameof(QmlOwner.Id));
                    tags.Where.Expression<QmlTag>(t => t.Owner.Id == SqlFunction.Value<int>(owner) && t.Title != "y");
                    q.Where.Expression<QmlOwner>(o => SqlFunction.Exists(tags));
                    texts.Add(Sent(q));
                }
                using (var q = c.GetSelectEntitiesQueryBase<QmlOwner>())
                using (var tags = c.GetSelectEntitiesQueryBase<QmlTag>())
                {
                    q.AddToResultset(nameof(QmlOwner.Id));
                    tags.AddToResultset(nameof(QmlTag.Id));
                    tags.Where.Property(nameof(QmlTag.Owner)).Eq().Reference(q.GetReference(nameof(QmlOwner.Id)));
                    q.Where.Expression<QmlOwner>(o => SqlFunction.NotExists(tags) || SqlFunction.Exists(tags.SelectBuilder) || SqlFunction.NotExists(tags.SelectBuilder));
                    texts.Add(Sent(q));
                }
                return texts;
            });
            yield return ("subquery-value", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlOwner>();
                using var tags = c.GetSelectEntitiesQueryBase<QmlTag>();
                q.AddToResultset(nameof(QmlOwner.Id));
                tags.AddToResultset<QmlTag, int>(t => SqlFunction.Count(), "cnt");
                tags.Where.Property(nameof(QmlTag.Owner)).Eq().Reference(q.GetReference(nameof(QmlOwner.Id)));
                q.Where.Expression<QmlOwner>(o => SqlFunction.Value<int>(tags) > 1);
                q.AddToResultset<QmlOwner, int>(o => SqlFunction.Value<int>(tags), "tc");
                return new[] { Sent(q) };
            });

            // ---- JSON ----
            yield return ("json", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlJson>();
                q.AddToResultset(nameof(QmlJson.Id));
                var since = new DateTime(2021, 1, 1);
                q.Where.Expression<QmlJson>(e => e.Profile.Age > 30 && e.Profile.Active == true && e.Profile.Since >= since && e.Profile.Scores[0] > 1);
                q.AddToResultset<QmlJson, bool>(e => e.Profile.Active, "act");
                q.AddToResultset<QmlJson, DateTime>(e => e.Profile.Since, "since");
                q.AddToResultset<QmlJson, int>(e => e.Profile.Scores[1], "s1");
                q.AddOrderBy<QmlJson>(e => e.Profile.Age);
                return new[] { Sent(q) };
            });
            yield return ("json-bool-condition-group", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlJson>();
                q.AddToResultset<QmlJson, int>(e => e.Profile.Age, "age");
                q.AddToResultset<QmlJson, int>(e => SqlFunction.Max(e.Profile.Age), "mx");
                q.Where.Expression<QmlJson>(e => e.Profile.Active);
                q.AddGroupBy<QmlJson>(e => e.Profile.Age);
                return new[] { Sent(q) };
            });

            // ---- geometry ----
            yield return ("geometry", c =>
            {
                byte[] wkb = gWkb;
                using var q = c.GetSelectEntitiesQueryBase<QmlGeo>();
                q.AddToResultset(nameof(QmlGeo.Id));
                q.Where.Expression<QmlGeo>(e => SqlSpatial.Intersects(e.Shape, wkb) && !SqlSpatial.Disjoint(e.Shape, wkb) && SqlSpatial.DWithin(e.Shape, wkb, 100.0));
                q.AddToResultset<QmlGeo, double>(e => SqlSpatial.Area(e.Shape), "area");
                q.AddToResultset<QmlGeo, double>(e => SqlSpatial.Distance(e.Shape, wkb), "dist");
                q.AddOrderBy<QmlGeo>(e => SqlSpatial.Distance(e.Shape, wkb));
                return new[] { Sent(q) };
            });
            yield return ("geometry-predicates", c =>
            {
                byte[] wkb = gWkb;
                using var q = c.GetSelectEntitiesQueryBase<QmlGeo>();
                q.AddToResultset(nameof(QmlGeo.Id));
                q.Where.Expression<QmlGeo>(e => SqlSpatial.Contains(e.Shape, wkb) || SqlSpatial.Within(e.Shape, wkb) || SqlSpatial.Touches(e.Shape, wkb) ||
                                                SqlSpatial.Overlaps(e.Shape, wkb) || SqlSpatial.Crosses(e.Shape, wkb) || SqlSpatial.SpatialEquals(e.Shape, wkb));
                q.AddToResultset<QmlGeo, double>(e => SqlSpatial.X(e.Shape) + SqlSpatial.Y(e.Shape) + SqlSpatial.Length(e.Shape), "xy");
                return new[] { Sent(q) };
            });

            // ---- dynamic properties ----
            yield return ("dynamic-where", c => Owners(c, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == "red")));
            yield return ("dynamic-where-types", c => Owners(c, q =>
            {
                var when = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc);
                q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<int>("size") >= 5 && o.DynamicProperties.Get<double>("weight") < 1.5 &&
                                                  o.DynamicProperties.Get<bool>("active") == true && o.DynamicProperties.Get<DateTime>("born") <= when &&
                                                  o.DynamicProperties.Get<long>("big") > 5_000_000_000L);
            }));
            yield return ("dynamic-where-not", c => Owners(c, q => q.Where.Expression<QmlOwner>(o => !(o.DynamicProperties.Get<string>("color") == "red"))));
            yield return ("dynamic-where-null", c => Owners(c, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == null || o.DynamicProperties.Get<int?>("size") != null)));
            yield return ("dynamic-where-bool-bare", c => Owners(c, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<bool>("active"))));
            yield return ("dynamic-where-in-expression", c => Owners(c, q => q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<int>("size") + 1 > 5 || o.DynamicProperties.Get<string>("color").ToUpper() == "RED")));
            yield return ("dynamic-projection", c => Owners(c, q =>
            {
                q.AddToResultset<QmlOwner, string>(o => o.DynamicProperties.Get<string>("color"), "color");
                q.AddToResultset<QmlOwner, bool>(o => o.DynamicProperties.Get<bool>("active"), "active");
                q.AddToResultset<QmlOwner, DateTime>(o => o.DynamicProperties.Get<DateTime>("born"), "born");
                q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
            }));
            yield return ("dynamic-aggregate-order-group", c =>
            {
                using var q = c.GetSelectEntitiesQueryBase<QmlOwner>();
                q.AddToResultset<QmlOwner, string>(o => o.DynamicProperties.Get<string>("color"), "color");
                q.AddToResultset<QmlOwner, DateTime>(o => SqlFunction.Max(o.DynamicProperties.Get<DateTime>("born")), "last");
                q.AddToResultset<QmlOwner, int>(o => SqlFunction.Sum(o.DynamicProperties.Get<int>("size")), "total");
                q.AddGroupBy<QmlOwner>(o => o.DynamicProperties.Get<string>("color"));
                q.AddOrderBy<QmlOwner>(o => o.DynamicProperties.Get<string>("color"));
                return new[] { Sent(q) };
            });
            yield return ("dynamic-with-fluent", c => Owners(c, q =>
            {
                q.Where.DynamicPropertyOf<QmlOwner>("color").Eq("red");
                q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") != "blue");
            }));
            yield return ("dynamic-multi-delete", c =>
            {
                using var q = c.GetMultiDeleteEntityQuery<QmlOwner>();
                q.Where.Expression<QmlOwner>(o => o.DynamicProperties.Get<string>("color") == "red");
                return new[] { Sent(q) };
            });

            // ---- the provider ----
            yield return ("provider-where-order-page", c => Provider<QmlItem>(c, e => e.Where(i => i.Amount > 1).Where(i => i.Name != "x").OrderBy(i => i.Name).ThenByDescending(i => i.Id).Skip(2).Take(3)));
            yield return ("provider-take-0", c => Provider<QmlItem>(c, e => e.Where(i => i.Amount > 1).Take(0)));
            yield return ("provider-first", c => Provider<QmlItem>(c, e => e.Where(i => i.Amount > 1).FirstOrDefault()));
            yield return ("provider-count", c => Provider<QmlItem>(c, e => e.Count(i => i.Amount > 1)));
            yield return ("provider-select-new", c => Provider<QmlItem>(c, e => e.Select(i => new { i.Id, i.Name, Twice = i.Amount * 2, Cat = i.Category.Name })));
            yield return ("provider-select-value", c => Provider<QmlItem>(c, e => e.Where(i => i.Active).Select(i => i.Name)));
            yield return ("provider-select-condition", c => Provider<QmlItem>(c, e => e.Select(i => new { i.Id, Big = i.Amount > 5 })));
            yield return ("provider-group", c => Provider<QmlItem>(c, e => e.GroupBy(i => i.Kind).Select(g => new
            {
                Kind = g.Key,
                Count = g.Count(),
                Sum = g.Sum(i => i.Amount),
                Min = g.Min(i => i.Price),
                Max = g.Max(i => i.Name),
                Avg = g.Average(i => i.Price),
                Active = g.Count(i => i.Active),
            })));
            yield return ("provider-group-composite", c => Provider<QmlItem>(c, e => e.GroupBy(i => new { CatId = i.Category.Id, i.Kind }).Select(g => new { g.Key.CatId, g.Key.Kind, Count = g.Count() })));
            yield return ("provider-dynamic", c => Provider<QmlOwner>(c, e => e.Where(o => o.DynamicProperties.Get<int>("size") > 5).Select(o => new { o.Id, Size = o.DynamicProperties.Get<int>("size") })));
            yield return ("provider-dynamic-where", c => Provider<QmlOwner>(c, e => e.Where(o => o.DynamicProperties.Get<string>("color") == "red" && !(o.DynamicProperties.Get<int>("size") > 5))));
        }
#pragma warning restore CA1862, CA1866, CA1847, CA1310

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
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Test", "QueryModel", "Linq", "linq-text.golden.txt");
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
        public void LinqTexts_AreAsRecorded()
        {
            string current = Record();
            string file = GoldenFile();
            if (Environment.GetEnvironmentVariable("EF_LINQ_GOLDEN") == "record")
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
