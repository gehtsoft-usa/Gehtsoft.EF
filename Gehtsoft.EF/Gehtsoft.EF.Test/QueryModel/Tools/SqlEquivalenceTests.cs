using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Gehtsoft.EF.QueryModel.Tools;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Tools
{
    /// <summary>
    /// The equivalence check of Phase 6 step 1 (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md): parentheses that do not
    /// change the tree do not count, the ones that do count; generated names are mapped, the names of a caller are not.
    /// </summary>
    public sealed partial class SqlEquivalenceTests
    {
        [Theory]
        // redundant parentheses around a comparison, a conjunction, a function argument, a CASE, a whole condition
        [InlineData("SELECT a FROM t WHERE (a = @p1)", "SELECT a FROM t WHERE a = @p1")]
        [InlineData("SELECT a FROM t WHERE ((a > @p1) AND (b < @p2)) OR (c <> @p3)", "SELECT a FROM t WHERE a > @p1 AND b < @p2 OR c <> @p3")]
        [InlineData("SELECT a FROM t WHERE (a = 1 AND b = 2) AND c = 3", "SELECT a FROM t WHERE a = 1 AND (b = 2 AND c = 3)")]
        [InlineData("SELECT ABS((TOREAL(x))) FROM t", "SELECT ABS(TOREAL(x)) FROM t")]
        [InlineData("SELECT (CASE WHEN (a > 1) THEN (b) ELSE c END) AS v FROM t", "SELECT CASE WHEN a > 1 THEN b ELSE c END AS v FROM t")]
        [InlineData("SELECT a FROM t WHERE (NOT ((a = 1)))", "SELECT a FROM t WHERE NOT a = 1")]
        [InlineData("SELECT a FROM t WHERE ((a + b) * c) > (d - (e * f))", "SELECT a FROM t WHERE (a + b) * c > d - e * f")]
        [InlineData("SELECT a FROM t WHERE (a - b) - c = 1", "SELECT a FROM t WHERE a - b - c = 1")]
        [InlineData("SELECT a FROM t WHERE (-(a)) < 1", "SELECT a FROM t WHERE -a < 1")]
        [InlineData("SELECT a FROM t WHERE ((a IS NULL) OR (b IS NOT NULL))", "SELECT a FROM t WHERE a IS NULL OR NOT b IS NULL")]
        [InlineData("SELECT a FROM t WHERE (a NOT IN (SELECT b FROM u WHERE (b > 1)))", "SELECT a FROM t WHERE NOT a IN (SELECT b FROM u WHERE b > 1)")]
        [InlineData("SELECT a FROM t WHERE ( NOT EXISTS (SELECT b FROM u))", "SELECT a FROM t WHERE NOT EXISTS (SELECT b FROM u)")]
        [InlineData("SELECT a FROM t WHERE (a || b) || c = 'x'", "SELECT a FROM t WHERE a || (b || c) = 'x'")]
        [InlineData("SELECT a FROM t WHERE (a LIKE @p1) AND (b BETWEEN 1 AND 2)", "SELECT a FROM t WHERE a LIKE @p1 AND b BETWEEN 1 AND 2")]
        [InlineData("select a from t where a=@p1", "SELECT  A\nFROM T WHERE A = @P1")]
        [InlineData("SELECT (((entity0.profile)::jsonb #>> '{Age}')::integer) AS x FROM t", "SELECT ((entity0.profile::jsonb #>> '{Age}')::integer) AS x FROM t")]
        // generated names mapped in order of first appearance, sources and parameters alike
        [InlineData("SELECT {__ef_entity3}.a FROM t AS {__ef_entity3} WHERE {__ef_entity3}.a = @{__ef_leq7}", "SELECT {__ef_entity9}.a FROM t AS {__ef_entity9} WHERE {__ef_entity9}.a = @{__ef_qmp2}")]
        [InlineData("SELECT a FROM t WHERE a = :qmp4 AND b = :qmp1", "SELECT a FROM t WHERE a = :{__ef_leq1} AND b = :{__ef_leq2}")]
        public void Equivalent(string a, string b)
        {
            SqlEquivalence.Canonical(a, out int unplacedA, out string firstA);
            SqlEquivalence.Canonical(b, out int unplacedB, out string firstB);
            unplacedA.Should().Be(0, firstA);
            unplacedB.Should().Be(0, firstB);
            SqlEquivalence.Equivalent(a, b).Should().BeTrue($"{SqlEquivalence.Canonical(a)}\n{SqlEquivalence.Canonical(b)}");
        }

        [Theory]
        // parentheses that change the tree
        [InlineData("SELECT a FROM t WHERE (a OR b) AND c", "SELECT a FROM t WHERE a OR b AND c")]
        [InlineData("SELECT a FROM t WHERE x = a - (b - c)", "SELECT a FROM t WHERE x = a - b - c")]
        [InlineData("SELECT a FROM t WHERE x = a / (b * c)", "SELECT a FROM t WHERE x = a / b * c")]
        [InlineData("SELECT a FROM t WHERE x = (a + b) * c", "SELECT a FROM t WHERE x = a + b * c")]
        [InlineData("SELECT a FROM t WHERE NOT (a AND b)", "SELECT a FROM t WHERE NOT a AND b")]
        [InlineData("SELECT a FROM t WHERE NOT (a = 1 OR b = 2)", "SELECT a FROM t WHERE NOT a = 1 OR b = 2")]
        [InlineData("SELECT a FROM t WHERE -(a + b) < 1", "SELECT a FROM t WHERE -a + b < 1")]
        [InlineData("SELECT (a + b)::int FROM t", "SELECT a + b::int FROM t")]
        // the dialects do not agree where || stands against the arithmetic: its parentheses are kept
        [InlineData("SELECT a || (b + c) FROM t", "SELECT a || b + c FROM t")]
        [InlineData("SELECT (a || b) + c FROM t", "SELECT a || b + c FROM t")]
        [InlineData("SELECT (a || b) * c FROM t", "SELECT a || b * c FROM t")]
        // the operands, the operators, the order
        [InlineData("SELECT a FROM t WHERE a = 1 AND b = 2", "SELECT a FROM t WHERE b = 2 AND a = 1")]
        [InlineData("SELECT a FROM t WHERE a > 1", "SELECT a FROM t WHERE a >= 1")]
        [InlineData("SELECT a FROM t WHERE a = 'x'", "SELECT a FROM t WHERE a = 'X'")]
        [InlineData("SELECT a FROM t WHERE a IS NULL", "SELECT a FROM t WHERE a IS NOT NULL")]
        [InlineData("SELECT a FROM t WHERE a = 1", "SELECT a FROM t WHERE a = 1 AND 1 = 1")]
        [InlineData("SELECT a FROM t WHERE x = SUBSTR(a, 1, 2)", "SELECT a FROM t WHERE x = SUBSTR(a, 2, 1)")]
        [InlineData("SELECT a, b FROM t", "SELECT b, a FROM t")]
        [InlineData("SELECT \"Name\" FROM t", "SELECT \"name\" FROM t")]
        // a swapped pair of parameters a caller named; a generated name against a caller's one; two sources against one
        [InlineData("SELECT a FROM t WHERE a = @x AND b = @y", "SELECT a FROM t WHERE a = @y AND b = @x")]
        [InlineData("SELECT a FROM t WHERE a = @x", "SELECT a FROM t WHERE a = @{__ef_leq1}")]
        [InlineData("SELECT a FROM t WHERE a = @{__ef_leq1} AND b = @{__ef_leq1}", "SELECT a FROM t WHERE a = @{__ef_leq1} AND b = @{__ef_leq2}")]
        [InlineData("SELECT {__ef_entity1}.a, {__ef_entity2}.b FROM t", "SELECT {__ef_entity1}.a, {__ef_entity1}.b FROM t")]
        // what the parser cannot place is compared token by token
        [InlineData("SELECT a FROM t WHERE (a = 1", "SELECT a FROM t WHERE a = 1")]
        [InlineData("SELECT a FROM t WHERE a = 1 ~ 2", "SELECT a FROM t WHERE (a = 1) ~ 2")]
        public void NotEquivalent(string a, string b)
        {
            SqlEquivalence.Equivalent(a, b).Should().BeFalse($"{SqlEquivalence.Canonical(a)}\n{SqlEquivalence.Canonical(b)}");
            SqlEquivalence.Equivalent(b, a).Should().BeFalse();
        }

        [Fact]
        public void TheGeneratedParameters_AreMappedAndTheOthersAreNot()
        {
            SqlEquivalence.Canonical("SELECT a FROM t WHERE a = @{__ef_leq5} AND b = @user AND c = @{__ef_auto2}_1")
                .Should().Be("SELECT A FROM T WHERE AND(=(A, ?0), =(B, @USER), =(C, ?1))");
        }

        [Fact]
        public void TheCountersOfTheConsumers_AreGeneratedParameters()
        {
            // Phase 7 step 0: the SQL parser, OData and the generic accessor name their values by counters of their own
            SqlEquivalence.Canonical("SELECT a FROM t WHERE a = @p_param_p_3 AND b = :const_param_0 AND c = @autoparamsq12 AND d = @p_param_x")
                .Should().Be("SELECT A FROM T WHERE AND(=(A, ?0), =(B, ?1), =(C, ?2), =(D, @P_PARAM_X))");
            SqlEquivalence.Equivalent("SELECT a FROM t WHERE a = @p_param_p_0 AND b = @const_param_1", "SELECT a FROM t WHERE a = @{__ef_qmp4} AND b = @{__ef_qmp5}")
                .Should().BeTrue();
            // FTS and the default prefix of the entity queries name theirs by a placeholder with a counter
            SqlEquivalence.Equivalent("SELECT a FROM t WHERE a = @{__ef_ftsparam3}_0 AND b = @{__ef_auto7}_2", "SELECT a FROM t WHERE a = @{__ef_qmp4} AND b = @{__ef_qmp5}")
                .Should().BeTrue();
            SqlEquivalence.Equivalent("SELECT a FROM t WHERE a = @{__ef_ftsparam3}_0 AND b = @{__ef_ftsparam3}_1", "SELECT a FROM t WHERE a = @{__ef_qmp4} AND b = @{__ef_qmp4}")
                .Should().BeFalse();

            var names = CorpusDiff.GeneratedParameters("SELECT a FROM t WHERE a = @p_param_p_3 AND b = :const_param_0 AND c = @autoparamsq12 AND d = @p_param_x AND e = @p_param_p_3");
            names.Should().BeEquivalentTo(new Dictionary<string, string>
            {
                ["p_param_p_3"] = "<gp0>",
                ["const_param_0"] = "<gp1>",
                ["autoparamsq12"] = "<gp2>",
            });
        }

        private static string GoldenFolder()
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Gehtsoft.EF.sln")))
                folder = folder.Parent;
            if (folder == null)
                throw new InvalidOperationException("The solution folder is not found above the test binaries");
            return Path.Combine(folder.FullName, "Gehtsoft.EF.Test", "QueryModel");
        }

        public static TheoryData<string> GoldenFiles() => new TheoryData<string>
        {
            "Entity/entity-text.golden.txt",
            "DynamicProps/dynamic-property-text.golden.txt",
            "Linq/linq-text.golden.txt",
            "Linq/linq-text.step0.golden.txt",
        };

        // every text of the goldens of 7 dialects is parsed with no token left unplaced, so the check compares them as
        // trees and not as tokens
        [Theory]
        [MemberData(nameof(GoldenFiles))]
        public void EveryTextOfAGolden_IsParsed(string file)
        {
            var unplaced = new List<string>();
            int texts = 0;
            string block = null;
            foreach (string line in File.ReadLines(Path.Combine(GoldenFolder(), file)))
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    block = line.Substring(4);
                    continue;
                }
                if (line.Length == 0 || line.StartsWith("!throws", StringComparison.Ordinal))
                    continue;
                texts++;
                SqlEquivalence.Canonical(line, out int count, out string first);
                if (count > 0)
                    unplaced.Add($"{block}: {count}, first '{first}': {line}");
            }
            texts.Should().BeGreaterThan(100);
            unplaced.Should().BeEmpty();
        }

        // a comparison of a column with a parameter in the parentheses LINQ writes today
        [GeneratedRegex(@"\((entity\d+\.\w+ ?(?:=|<>|>=|<=|>|<) ?[@:]p\d+)\)", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex ParenthesizedComparison();

        // what step 2 does to the LINQ golden: without the parentheses LINQ writes around a comparison every text is
        // equivalent, and with a comparison turned round none is. The golden of step 0 is kept as it was recorded
        // (linq-text.step0.golden.txt), the old side of the check at step 2.
        [Fact]
        public void TheLinqGolden_WithoutTheParenthesesOfLinq_IsEquivalent()
        {
            int changed = 0;
            foreach (string line in File.ReadLines(Path.Combine(GoldenFolder(), "Linq/linq-text.step0.golden.txt")))
            {
                if (line.StartsWith("###", StringComparison.Ordinal) || line.StartsWith("!throws", StringComparison.Ordinal) || line.Length == 0)
                    continue;
                string text = line, previous;
                do
                {
                    previous = text;
                    text = ParenthesizedComparison().Replace(text, "$1");
                }
                while (text != previous);
                if (text == line)
                    continue;
                changed++;
                SqlEquivalence.Equivalent(line, text).Should().BeTrue($"{line}\n{text}");
                string turned = text.Contains(">@", StringComparison.Ordinal) ? text.Replace(">@", "<@") : text.Replace(">:", "<:");
                if (turned != text)
                    SqlEquivalence.Equivalent(line, turned).Should().BeFalse(turned);
            }
            changed.Should().BeGreaterThan(200);
        }
    }
}
