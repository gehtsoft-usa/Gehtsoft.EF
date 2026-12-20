using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Xunit;

namespace Gehtsoft.EF.Db.SqlDb.Sql.Test.QueryModel.Golden
{
    /// <summary>
    /// The safety net of Phase 7 step 0 (CLAUDE/QUERY_MODEL/PHASE_7/PHASE_7_PLAN.md): what the runners of the SQL parser
    /// send, per dialect: every command with its parameters (type and value). The connection records the commands
    /// instead of executing them and returns no rows; a statement that fails is recorded with its exception after the
    /// commands it sent.
    ///
    /// Recorded into <c>parser-text.golden.txt</c> next to this file (<c>EF_PARSER_GOLDEN=record</c>). When the text
    /// changes on purpose, the old and the new blocks are compared by the equivalence tool before the new file is
    /// recorded.
    /// </summary>
    public partial class ParserTextGoldenTests
    {
        private static readonly Lazy<SqlCodeDomBuilder> gDomBuilder = new(() =>
        {
            EntityFinder.EntityTypeInfo[] entities = EntityFinder.FindEntities(new Assembly[] { typeof(Snapshot).Assembly }, "northwind", false);
            var builder = new SqlCodeDomBuilder();
            builder.Build(entities, "entities");
            return builder;
        });

        private static (string Name, string Program, Dictionary<string, object> Parameters) Case(string name, string program, Dictionary<string, object> parameters = null) =>
            (name, program, parameters);

        private static IEnumerable<(string Name, string Program, Dictionary<string, object> Parameters)> Cases()
        {
            // ---- FROM ----
            yield return Case("select-all", "SELECT * FROM Category");
            yield return Case("select-list-alias", "SELECT CategoryID AS Id, CategoryName, Description AS D FROM Category");
            yield return Case("select-qualified", "SELECT Category.CategoryName FROM Category");
            yield return Case("select-correlation", "SELECT c.CategoryName FROM Category AS c WHERE c.CategoryID > 1");
            yield return Case("join-inner", "SELECT OrderDetail.Quantity, Order.OrderDate FROM OrderDetail INNER JOIN Order ON OrderDetail.Order = Order.OrderID");
            yield return Case("join-left", "SELECT Order.OrderID, Customer.CompanyName FROM Order LEFT JOIN Customer ON Order.Customer = Customer.CustomerID");
            yield return Case("join-plain", "SELECT OrderDetail.Quantity FROM OrderDetail JOIN Order ON OrderDetail.Order = Order.OrderID LIMIT 3");
            yield return Case("join-auto", "SELECT OrderDetail.Quantity, Customer.CompanyName FROM OrderDetail AUTO JOIN Order AUTO JOIN Customer");
            yield return Case("join-correlated", "SELECT d.Quantity, o.OrderDate FROM OrderDetail AS d INNER JOIN Order AS o ON d.Order = o.OrderID WHERE o.Freight > 10");
            yield return Case("join-self", "SELECT e.LastName, m.LastName AS Manager FROM Employee AS e INNER JOIN Employee AS m ON e.ReportsTo = m.EmployeeID WHERE m.Country = 'USA'");
            yield return Case("join-qualified-then-auto", "SELECT OrderDetail.Quantity FROM OrderDetail INNER JOIN Order ON OrderDetail.Order = Order.OrderID AUTO JOIN Customer LIMIT 3");

            // ---- WHERE ----
            yield return Case("where-comparisons", "SELECT * FROM Order WHERE Freight = 1.5 OR Freight <> 2 OR Freight > 3 OR Freight < 4 OR Freight >= 5 OR Freight <= 6");
            yield return Case("where-logic", "SELECT * FROM Customer WHERE (Country = 'USA' OR Country = 'UK') AND NOT (City = 'London')");
            yield return Case("where-null", "SELECT * FROM Customer WHERE Region IS NULL OR Fax IS NOT NULL");
            yield return Case("where-arithmetic", "SELECT * FROM Order WHERE Freight + 1.0 > Freight * 2.0 - Freight / 3.0 AND -Freight < 0");
            yield return Case("where-concat", "SELECT * FROM Customer WHERE CompanyName || ' ' || ContactName = 'a b'");
            yield return Case("where-like", "SELECT * FROM Customer WHERE CompanyName LIKE 'A%' AND ContactName NOT LIKE 'B%'");
            yield return Case("where-like-functions", "SELECT * FROM Customer WHERE STARTSWITH(Country, 'U') OR ENDSWITH(Country, 'A') OR CONTAINS(Country, 'S')");
            yield return Case("where-like-functions-field", "SELECT * FROM Customer WHERE STARTSWITH(CompanyName, Country) OR ENDSWITH(CompanyName, Country) OR CONTAINS(CompanyName, Country)");
            yield return Case("where-in-list", "SELECT * FROM Customer WHERE Country IN ('USA', 'UK') AND City NOT IN ('London')");
            yield return Case("where-in-select", "SELECT * FROM Customer WHERE Country IN (SELECT Country FROM Supplier WHERE City = 'Paris')");
            yield return Case("where-not-in-select", "SELECT COUNT(*) AS Total FROM Customer WHERE Country NOT IN (SELECT Country FROM Supplier)");
            yield return Case("where-functions", "SELECT * FROM Customer WHERE UPPER(Country) = 'USA' AND LOWER(City) = 'a' AND TRIM(Region) = 'b' AND LTRIM(Fax) = 'c' AND RTRIM(Phone) = 'd'");
            yield return Case("where-conversions", "SELECT * FROM Order WHERE TOSTRING(Freight) = '1' AND TOINT(ShipPostalCode) = 2 AND TODOUBLE(ShipPostalCode) > 1.5 AND ABS(Freight) > 1");
            yield return Case("where-dates", "SELECT TODATE('2020-01-02') AS D, TOTIMESTAMP('2020-01-02 03:04:05') AS T FROM Order");
            yield return Case("where-global-parameter",
                "IMPORT country AS STRING, freight AS DOUBLE, since AS DATETIME " +
                "SELECT * FROM Order WHERE ShipCountry = ?country AND Freight > ?freight AND OrderDate > ?since",
                new Dictionary<string, object> { ["country"] = "USA", ["freight"] = 1.5, ["since"] = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Unspecified) });
            yield return Case("where-declared-variable", "DECLARE country AS STRING SET country = 'USA' SELECT COUNT(*) AS Total FROM Customer WHERE Country = ?country");
            yield return Case("where-scalar-subquery", "SELECT * FROM Order WHERE Freight > (SELECT AVG(Freight) FROM Order)");
            yield return Case("where-alias-of-select-list", "SELECT Freight * 2.0 AS Twice FROM Order WHERE Twice > 10.0 ORDER BY Twice");

            // ---- aggregates, grouping, order, paging ----
            yield return Case("aggregates", "SELECT COUNT(*) AS Cnt, MIN(Freight) AS MinF, MAX(Freight) AS MaxF, AVG(Freight) AS AvgF, SUM(Freight) AS SumF, COUNT(ShipRegion) AS Regions FROM Order");
            yield return Case("group-order", "SELECT ShipCountry, SUM(Freight) AS Total FROM Order GROUP BY ShipCountry ORDER BY SUM(Freight) DESC, ShipCountry");
            yield return Case("group-by-reference", "SELECT Category, COUNT(*) AS Cnt FROM Product GROUP BY Category ORDER BY COUNT(*) DESC LIMIT 3");
            yield return Case("distinct-limit-offset", "SELECT DISTINCT Country FROM Customer ORDER BY Country LIMIT 5 OFFSET 10");
            yield return Case("alias-with-value-in-where", "SELECT UnitPrice + 7 AS Q FROM Product WHERE Q > 50.0 ORDER BY UnitPrice");
            yield return Case("select-expressions", "SELECT Freight - 1.0 AS Minus, Freight / 2.0 AS Div, -Freight AS Neg, +Freight AS Pos, TOINT('123') AS Val, ShipName || '!' AS Bang FROM Order");

            // ---- booleans (decision 2: a bare boolean is = true, a condition as a value a CASE where there is no boolean value) ----
            yield return Case("where-bool-bare", "SELECT ProductName FROM Product WHERE Discontinued");
            yield return Case("where-bool-not", "SELECT ProductName FROM Product WHERE NOT Discontinued AND ProductID > 0");
            yield return Case("condition-as-value", "SELECT UnitPrice > 10.0 AS Expensive FROM Product WHERE Discontinued = (UnitPrice > 10.0) OR (UnitPrice > 10.0) = TRUE");

            // ---- modification ----
            yield return Case("insert-values", "INSERT INTO Supplier (CompanyName, ContactName, ContactTitle, Address, City, Region, PostalCode, Country) VALUES ('Gehtsoft', 'Just Gehtsoft', 'Wow', '1-st street 1', 'Omsk', NULL, '644000', 'Russia')");
            yield return Case("insert-select", "INSERT INTO Supplier (CompanyName, ContactName, ContactTitle, Address, City, Region, PostalCode, Country) SELECT CompanyName || ' Copy', ContactName, ContactTitle, Address, City, Region, PostalCode, Country FROM Supplier WHERE Country = 'USA'");
            yield return Case("insert-select-condition-as-value", "INSERT INTO Supplier (CompanyName, ContactName, ContactTitle, Address, City, Region, PostalCode, Country) SELECT CompanyName, ContactName, ContactTitle, Address, City, Region, PostalCode, Country FROM Supplier WHERE (SupplierID > 3) = TRUE");
            yield return Case("update-values", "UPDATE Supplier SET City = 'Town', Region = NULL WHERE SupplierID = 5");
            yield return Case("update-expression", "UPDATE OrderDetail SET Quantity = Quantity + 1, Discount = UnitPrice * 0.1 WHERE Quantity > 100.0");
            yield return Case("update-subquery", "UPDATE Product SET UnitPrice = (SELECT MAX(UnitPrice) FROM OrderDetail) WHERE ProductID = 1");
            yield return Case("delete", "DELETE FROM Supplier WHERE CompanyName LIKE 'TestDel%' AND Country = 'TestCountry'");
            yield return Case("delete-in-select", "DELETE FROM OrderDetail WHERE Order IN (SELECT OrderID FROM Order WHERE Freight > 100.0)");
        }

        [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Whitespace();

        internal static string Record()
        {
            var output = new StringBuilder();
            foreach (var (dialect, type, create) in RecordingConnection.Dialects)
            {
                foreach (var (name, program, parameters) in Cases())
                {
                    output.Append("### ").Append(name).Append(" / ").Append(dialect).Append('\n');
                    using var connection = new RecordingConnection(type, create());
                    string prefix = connection.GetLanguageSpecifics().Generator.ParameterPrefix;
                    string failure = null;
                    try
                    {
                        var run = gDomBuilder.Value.NewEnvironment(connection).Parse("test", program);
                        run(parameters);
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
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Db.SqlDb.Sql.Test", "QueryModel", "Golden", "parser-text.golden.txt");
        }

        private static Dictionary<string, string> Blocks(string text)
        {
            var blocks = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string block in text.Replace("\r\n", "\n").Split("### ", StringSplitOptions.RemoveEmptyEntries))
            {
                int end = block.IndexOf('\n');
                blocks[block.Substring(0, end)] = block.Substring(end + 1);
            }
            return blocks;
        }

        [Fact]
        public void ParserTexts_AreAsRecorded()
        {
            string current = Record();
            string file = GoldenFile();
            if (Environment.GetEnvironmentVariable("EF_PARSER_GOLDEN") == "record")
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
