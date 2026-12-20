using System.Linq;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.EntityQueries.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Entity.Linq;
using Gehtsoft.EF.Test.Entity.Tools;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;
using static Gehtsoft.EF.Test.QueryModel.Generator.GeneratorTestSupport;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 8 step 2 (CLAUDE/QUERY_MODEL/PHASE_8/PHASE_8_PLAN.md, decision 2): the internal
    /// <c>QueryWithWhereBuilder.SourceName</c>, which the <c>@n</c> of <see cref="StringAssertionsExtension"/> reads, is the
    /// name the generator writes for the n-th source: in a statement and in a fragment rendered alone, for the sources of
    /// the entity queries of <c>LinqUnit</c>.
    /// </summary>
    public class SourceNameTests
    {
        [Fact]
        public void TheNameOfEachSource_IsTheOneTheStatementWrites()
        {
            var specifics = new SqliteDbLanguageSpecifics();
            var source = new SelectQueryBuilder(specifics, Products);
            source.AddToResultset(ProductCategory, "category");
            source.AddGroupBy(ProductCategory);

            var select = new SelectQueryBuilder(specifics, Products);
            var categories = select.AddTable(Categories);
            var derived = select.AddTable(source, TableJoinType.Inner);
            derived.On.Property(derived.Table["category"], derived).Eq().Property(CategoryId, categories);
            select.AddToResultset(ProductName);
            select.PrepareQuery();

            select.Entities.Should().HaveCount(3);
            for (int i = 0; i < select.Entities.Count; i++)
                select.Query.Should().Contain($" AS {select.SourceName(i)}");
            select.Entities.Select((_, i) => select.SourceName(i)).Distinct().Should().HaveCount(3);
        }

        [Fact]
        public void TheNameOfEachSource_IsTheOneAFragmentWrites_ForTheSourcesOfAnEntityQuery()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<LinqUnit.Entity>();

            var compiler = new ExpressionCompiler(query);
            var concat = compiler.Value<LinqUnit.Entity, string>(e => e.StringValue + e.Reference.Name);
            string text = connection.GetLanguageSpecifics().Generator.ExpressionText(concat);

            text.Should().Be($"{query.SelectBuilder.SourceName(0)}.stringvalue || {query.SelectBuilder.SourceName(1)}.name");
            text.Should().MatchPattern(query, "@1.stringvalue || @2.name");
        }
    }
}
