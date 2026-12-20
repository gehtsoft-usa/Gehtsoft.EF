using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityGenericAccessor;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.OData;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.FTS;
using Gehtsoft.EF.Northwind;
using Gehtsoft.EF.Test.Legacy;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Consumers
{
    /// <summary>
    /// The safety net of Phase 7 step 0 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md): what OData, FTS, the instance lock and
    /// the generic accessor send, per dialect: every command with its parameters (type and value), as the public API of
    /// the consumer sends it. The connection records the commands instead of executing them and returns no rows, so a
    /// consumer that needs a row goes on as it does for an empty table or stops with the exception it raises then
    /// (recorded after the commands).
    ///
    /// Recorded into <c>consumer-text.golden.txt</c> next to this file (<c>EF_CONSUMER_GOLDEN=record</c>). When the text
    /// changes on purpose, the old and the new blocks are compared by the equivalence tool before the new file is
    /// recorded.
    /// </summary>
    public partial class ConsumerTextGoldenTests
    {
        private static readonly Lazy<EdmModelBuilder> gModel = new(() => Model(0));
        private static readonly Lazy<EdmModelBuilder> gPagedModel = new(() => Model(5));

        private static EdmModelBuilder Model(int productPaging)
        {
            EntityFinder.EntityTypeInfo[] entities = EntityFinder.FindEntities(new Assembly[] { typeof(Order).Assembly }, "northwind", false);
            var builder = new EdmModelBuilder();
            builder.Build(entities, "northwind");
            if (productPaging > 0)
                builder.SetEntityPagingLimitByName("Product_Type", productPaging);
            return builder;
        }

        private static Action<SqlDbConnection> OData(params string[] uris) => OData(gModel, uris);

        private static Action<SqlDbConnection> PagedOData(params string[] uris) => OData(gPagedModel, uris);

        private static Action<SqlDbConnection> OData(Lazy<EdmModelBuilder> model, string[] uris) => c =>
        {
            var processor = new ODataProcessor(new ExistingConnectionFactory(c), model.Value, "");
            foreach (string uri in uris)
            {
                // the processor returns an error instead of throwing it
                if (processor.SelectData(new Uri(uri, UriKind.Relative)) is IDictionary<string, object> result &&
                    result.TryGetValue("odata.error", out object error) && error is IDictionary<string, object> details &&
                    details["message"] is IDictionary<string, object> message)
                    Log(c).Note($"!error {details["code"]}: {message["value"]}");
            }
        };

        private static CommandLog Log(SqlDbConnection connection) => ((RecordingConnection)connection).Log;

        private static ODataProcessor Processor(SqlDbConnection connection) => new ODataProcessor(new ExistingConnectionFactory(connection), gModel.Value, "");

        private static Action<SqlDbConnection> FtsSearch<T>(FtsQueryExtension.QueryType type) => c =>
        {
            using var query = c.GetSelectEntitiesQuery<T>();
            query.Where.AddFtsSearch("alpha beta", type, "t1");
            query.Execute();
        };

        private static IEnumerable<(string Name, Action<SqlDbConnection> Run)> Cases()
        {
            // ---- OData: the path ----
            yield return ("odata-key-int", OData("/Product(5)"));
            yield return ("odata-key-string", OData("/Customer('ALFKI')"));
            yield return ("odata-navigation-single", OData("/Product(5)/Category"));
            yield return ("odata-navigation-collection", OData("/Category(1)/Product"));
            yield return ("odata-count-segment", OData("/Product/$count", "/Product/$count?$filter=UnitPrice gt 5"));
            yield return ("odata-property", OData("/Product(5)/ProductName"));
            yield return ("odata-expand", OData("/Product?$expand=Category,Supplier", "/Category(1)?$expand=Product"));
            yield return ("odata-select-paging", PagedOData("/Product?$select=ProductName,UnitPrice", "/Product?$select=ProductID,ProductName"));

            // ---- OData: $filter ----
            yield return ("odata-filter-comparisons", OData("/Product?$filter=ProductID eq 1 or ProductID ne 2 or ProductID gt 3 or ProductID lt 4 or UnitPrice ge 5.5 or UnitPrice le 6"));
            yield return ("odata-filter-logic", OData("/Product?$filter=(ProductID gt 1 and ProductID lt 5) or not (ProductName eq 'x')"));
            yield return ("odata-filter-arithmetic", OData("/Product?$filter=UnitPrice add 1 gt UnitsInStock mul 2 sub UnitsOnOrder div 3", "/Product?$filter=-UnitPrice lt 0"));
            yield return ("odata-filter-functions", OData("/Product?$filter=toupper(ProductName) eq 'A' and tolower(ProductName) eq 'a' and trim(ProductName) eq 'a' and concat(ProductName, QuantityPerUnit) eq 'ab' and round(UnitPrice) eq 2"));
            yield return ("odata-filter-date-functions", OData("/Order?$filter=year(OrderDate) eq 2020 and month(OrderDate) eq 1 and day(OrderDate) eq 2 and hour(OrderDate) eq 3 and minute(OrderDate) eq 4 and second(OrderDate) eq 5"));
            yield return ("odata-filter-date-constant", OData("/Order?$filter=OrderDate gt 2020-01-02T03:04:05Z"));
            yield return ("odata-filter-like-constant", OData("/Product?$filter=contains(ProductName, 'a')", "/Product?$filter=startswith(ProductName, 'a')", "/Product?$filter=endswith(ProductName, 'a')"));
            yield return ("odata-filter-like-field", OData("/Product?$filter=contains(QuantityPerUnit, ProductName)", "/Product?$filter=startswith(QuantityPerUnit, ProductName)", "/Product?$filter=endswith(QuantityPerUnit, ProductName)"));
            yield return ("odata-filter-in", OData("/Product?$filter=ProductID in (1,2,3)", "/Product?$filter=ProductName in ('a','b''c')", "/Order?$filter=OrderDate in (2020-01-02,2021-03-04)"));
            yield return ("odata-filter-bool", OData("/Product?$filter=Discontinued", "/Product?$filter=not Discontinued", "/Product?$filter=Discontinued eq true"));
            yield return ("odata-filter-null", OData("/Product?$filter=ProductName eq null", "/Product?$filter=ProductName ne null"));
            yield return ("odata-filter-navigation", OData("/Product?$filter=Category/CategoryID eq 1"));

            // ---- OData: order, paging, count ----
            yield return ("odata-orderby", OData("/Product?$orderby=ProductName desc,ProductID", "/Product?$orderby=Category/CategoryName"));
            yield return ("odata-top-skip", OData("/Product?$top=10&$skip=5&$orderby=ProductID"));
            yield return ("odata-count-true", OData("/Product?$top=10&$skip=5&$orderby=ProductID&$count=true&$filter=UnitPrice gt 5"));
            yield return ("odata-skiptoken", PagedOData("/Product?$orderby=ProductID&$skiptoken=5", "/Product?$orderby=ProductName&$skiptoken=ProductName:abc,ProductID:5"));

            // ---- OData: modification ----
            yield return ("odata-remove", c => Log(c).Note("!result " + Processor(c).RemoveRecord("Product", 5)));
            yield return ("odata-update", c => Log(c).Note("!result " + Processor(c).UpdateRecord("Category", "{\"CategoryName\":\"x\"}", 5, out bool error) + (error ? " (error)" : "")));
            yield return ("odata-add", c => Log(c).Note("!result " + Processor(c).AddNewRecord("Category", "{\"CategoryName\":\"x\"}", out bool error) + (error ? " (error)" : "")));

            // ---- FTS ----
            yield return ("fts-set-text", c => c.FtsSetObjectText("t1", "o1", "alpha beta"));
            yield return ("fts-set-text-sorter", c => c.FtsSetObjectText("t1", "o1", "s", "alpha"));
            yield return ("fts-delete-object", c => c.FtsDeleteObject("t1", "o1"));
            yield return ("fts-cleanup", c => c.FtsCleanupWords());
            yield return ("fts-count", c =>
            {
                c.FtsCountObjects("alpha beta", false, null);
                c.FtsCountObjects("alpha beta", true, new[] { "t1" });
                c.FtsCountObjects("alp% beta", false, new[] { "t1", "t2" });
            });
            yield return ("fts-get-objects", c => c.FtsGetObjects("alpha", false, new[] { "t1" }, 10, 5));
            yield return ("fts-get-words", c => c.FtsGetWords("al%", 10, 0));
            yield return ("fts-query-types", c =>
            {
                foreach (FtsSelectQueryBuilder.QueryType type in Enum.GetValues<FtsSelectQueryBuilder.QueryType>())
                {
                    FtsSelectQueryBuilder builder = c.FtsBuildQuery(type, "alpha", false, false, new[] { "t1" }, 10, 0);
                    using var query = c.GetQuery(builder);
                    query.ExecuteReader();
                }
            });
            foreach (FtsQueryExtension.QueryType type in Enum.GetValues<FtsQueryExtension.QueryType>())
            {
                yield return ($"fts-search-int-key-{type}", FtsSearch<Product>(type));
                yield return ($"fts-search-string-key-{type}", FtsSearch<Customer>(type));
            }

            // ---- the instance lock ----
            yield return ("instance-lock", c =>
            {
                using (c.AcquireInstanceLock("the-lock", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30)))
                {
                    // acquired and released
                }
            });

            // ---- the generic accessor ----
            yield return ("accessor-delete-multiple", c =>
            {
                var accessor = new GenericEntityAccessorWithAggregates<AggregatesTests.AggregatingEntity, int>(c, new[] { typeof(AggregatesTests.AggregatedEntity1), typeof(AggregatesTests.AggregatedEntity2) });
                accessor.DeleteMultiple(new AggregatesTests.AggregatingEntityFilter() { NotName = "agg1" });
                accessor.DeleteMultiple(new AggregatesTests.AggregatingEntityFilter() { Name = "agg2", NotName = "agg3" });
            });
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        internal static string Record()
        {
            var output = new StringBuilder();
            foreach (var (dialect, type, create) in RecordingConnection.Dialects)
            {
                foreach (var (name, run) in Cases())
                {
                    output.Append("### ").Append(name).Append(" / ").Append(dialect).Append('\n');
                    using var connection = new RecordingConnection(type, create());
                    string prefix = connection.GetLanguageSpecifics().Generator.ParameterPrefix;
                    string failure = null;
                    try
                    {
                        run(connection);
                    }
                    catch (Exception e)
                    {
                        while (e is TargetInvocationException or AggregateException && e.InnerException != null)
                            e = e.InnerException;
                        failure = "!throws " + e.GetType().Name + ": " + Whitespace().Replace(e.Message, " ") + "\n";
                    }
                    output.Append(connection.Log.Format(prefix)).Append(failure);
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
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Test", "QueryModel", "Consumers", "consumer-text.golden.txt");
        }

        internal static Dictionary<string, string> Blocks(string text)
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
        public void ConsumerTexts_AreAsRecorded()
        {
            string current = Record();
            string file = GoldenFile();
            if (Environment.GetEnvironmentVariable("EF_CONSUMER_GOLDEN") == "record")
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
