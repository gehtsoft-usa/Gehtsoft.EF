using System;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Test.QueryModel.PublicApi;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Entity
{
    /// <summary>
    /// Phase 4 gate (CLAUDE/QUERY_MODEL/PHASE_4/PHASE_4_PLAN.md): the edge cases of an entity condition no longer go
    /// through the string API. A parameter without a name, or a list without one, throws where it is given (its text
    /// was SQL no server runs); a builder of text is embedded as its text.
    /// </summary>
    public class EntityConditionEdgeTests
    {
        // each case on a query of its own: a condition left half-written would be pushed by the next one
        private static Action OnNewQuery(Action<SelectEntitiesQuery> write) => () =>
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            write(query);
        };

        [Fact]
        public void AParameterWithoutAName_Throws()
        {
            OnNewQuery(q => q.Where.Property(nameof(QmxaRow.Name)).Eq().Parameter("")).Should().Throw<ArgumentException>();
            OnNewQuery(q => q.Where.Property(nameof(QmxaRow.Id)).In().Parameters(null)).Should().Throw<ArgumentNullException>();
            OnNewQuery(q => q.Where.Property(nameof(QmxaRow.Id)).In().Parameters(Array.Empty<string>())).Should().Throw<ArgumentException>();
            OnNewQuery(q => q.Where.Property(nameof(QmxaRow.Id)).In().Parameters(new[] { "a", "" })).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void ABuilderOfText_IsEmbeddedAsItsText()
        {
            using var connection = new DummySqlConnection();
            using var query = connection.GetSelectEntitiesQuery<QmxaRow>();
            RawSqlQueryBuilder raw = connection.GetRawSqlQueryBuilder("SELECT id FROM qmxa_other");

            query.Where.Property(nameof(QmxaRow.Id)).In().Query(raw);
            query.PrepareQuery();

            query.Query.CommandText.Should().Contain(".id IN (SELECT id FROM qmxa_other)");
        }
    }
}
