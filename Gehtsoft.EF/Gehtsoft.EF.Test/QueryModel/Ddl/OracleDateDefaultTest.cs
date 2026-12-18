using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Ddl
{
    /// <summary>
    /// Phase 3 plan §2.1, item 2: on Oracle a <c>DateTime</c> default inside a create command. The old builder wrote
    /// <c>DATE '…'</c> with single quotes into <c>EXECUTE IMMEDIATE '…'</c> (ORA-06550 / PLS-00103, seen on
    /// oracle18@25 on 2026-12-17); the generator's packaging doubles them. The builder test is skipped until step 2
    /// makes the builder a facade over the generator.
    /// </summary>
    public class OracleDateDefaultTest : IClassFixture<OracleDateDefaultTest.Fixture>
    {
        public class Fixture : SqlConnectionFixtureBase
        {
        }

        private readonly Fixture mFixture;

        public OracleDateDefaultTest(Fixture fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> Oracle() => SqlConnectionSources.SqlConnectionNames("+oracle");

        private static readonly TableDescriptor gTable = new TableDescriptor("ddl_datedef", new[]
        {
            new TableDescriptor.ColumnInfo { Name = "id", DbType = DbType.Int32, PrimaryKey = true },
            new TableDescriptor.ColumnInfo { Name = "since", DbType = DbType.Date, DefaultValue = new DateTime(2020, 1, 2) },
        });

        private static void Exec(SqlDbConnection connection, AQueryBuilder builder)
        {
            using (var query = connection.GetQuery(builder))
                query.ExecuteNoData();
        }

        [Theory(Skip = "Phase 3 step 2: the create builder becomes a facade over the generator")]
        [MemberData(nameof(Oracle))]
        public void DateDefault_IsCreatedAndApplied(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            CreateAndCheck(connection, () => Exec(connection, connection.GetCreateTableBuilder(gTable)));
        }

        [Theory]
        [MemberData(nameof(Oracle))]
        public void DateDefault_GeneratorScript_IsCreatedAndApplied(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            string script = connection.GetLanguageSpecifics().Generator
                .CompileDdl(new SqlCreateTable(gTable), SqlScriptPackaging.OneCommand).Commands[0].Text;
            CreateAndCheck(connection, () =>
            {
                using (var query = connection.GetQuery(script, true))
                    query.ExecuteNoData();
            });
        }

        private static void CreateAndCheck(SqlDbConnection connection, Action create)
        {
            Exec(connection, connection.GetDropTableBuilder(gTable));
            try
            {
                create();

                using (var insert = connection.GetQuery("INSERT INTO ddl_datedef (id) VALUES (1)"))
                    insert.ExecuteNoData();
                using (var select = connection.GetQuery("SELECT since FROM ddl_datedef WHERE id = 1"))
                {
                    select.ExecuteReader();
                    select.ReadNext().Should().BeTrue();
                    select.GetValue<DateTime>(0).Date.Should().Be(new DateTime(2020, 1, 2));
                }
            }
            finally
            {
                Exec(connection, connection.GetDropTableBuilder(gTable));
            }
        }
    }
}
