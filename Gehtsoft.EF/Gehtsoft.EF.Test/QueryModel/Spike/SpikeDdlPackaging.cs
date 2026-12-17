using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.QueryModel.Schema;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Spike
{
    [Entity(Scope = "qm_spike_ddl", Table = "qmsp_ddl")]
    public class SpikeDdl
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, DefaultValue = "abc")]
        public string Name { get; set; }

        [EntityProperty(Sorted = true)]
        public int Code { get; set; }
    }

    [Entity(Scope = "qm_spike_ddl_json", Table = "qmsp_ddl_json")]
    public class SpikeDdlJson
    {
        [AutoId]
        public int Id { get; set; }

        [EntityProperty(Size = 32, DefaultValue = "abc")]
        public string Name { get; set; }

        [JsonEntityProperty(Field = "data", Nullable = true)]
        [JsonIndex("$.age", System.Data.DbType.Int32)]
        public QmsJsonPayload Data { get; set; }
    }

    /// <summary>
    /// Spike C of Phase 0 (throw-away): a DDL statement is rendered once; packaging alone adapts it to the
    /// context it is placed in.
    /// </summary>
    /// <remarks>
    /// Today Oracle renders every literal with doubled quotes because the statement will sit inside
    /// EXECUTE IMMEDIATE '...', and the ALTER path undoes that with Replace("''", "'"). The question: if
    /// statements are rendered with normal quotes and packaging doubles them once (Oracle) or just joins or
    /// splits them (MySQL), is the result the same table as today's builder creates?
    /// The statements below are written by hand, the way a DDL generator would render them; the old builder's
    /// text is printed to the test output for comparison.
    /// </remarks>
    public sealed class SpikeDdlPackaging : IClassFixture<SqlConnectionFixtureBase>
    {
        private readonly SqlConnectionFixtureBase mFixture;
        private readonly ITestOutputHelper mOutput;

        public SpikeDdlPackaging(SqlConnectionFixtureBase fixture, ITestOutputHelper output)
        {
            mFixture = fixture;
            mOutput = output;
        }

        public static TheoryData<string> Connections() => SqlConnectionSources.SqlConnectionNames("+oracle,+mysql");

        // The statements as a generator renders them: normal quoting, no terminator, no block.
        private static List<string> Rendered(string driver, Type entity) => (driver, entity.Name) switch
        {
            ("oracle", nameof(SpikeDdl)) => new List<string>
            {
                "CREATE TABLE qmsp_ddl (id number(11) PRIMARY KEY NOT NULL,name nvarchar2(32) DEFAULT 'abc',code number(11) NOT NULL)",
                "CREATE SEQUENCE qmsp_ddl_id START WITH 1 INCREMENT BY 1 MINVALUE 1",
                "CREATE INDEX qmsp_ddl_code ON qmsp_ddl(code)",
            },
            ("mysql", nameof(SpikeDdl)) => new List<string>
            {
                "CREATE TABLE qmsp_ddl (id int PRIMARY KEY AUTO_INCREMENT NOT NULL,name varchar(32) NOT NULL DEFAULT 'abc',code int NOT NULL)",
                "CREATE INDEX qmsp_ddl_code ON qmsp_ddl(code)",
            },
            ("oracle", nameof(SpikeDdlJson)) => new List<string>
            {
                "CREATE TABLE qmsp_ddl_json (id number(11) PRIMARY KEY NOT NULL,name nvarchar2(32) DEFAULT 'abc',data clob)",
                "CREATE SEQUENCE qmsp_ddl_json_id START WITH 1 INCREMENT BY 1 MINVALUE 1",
                "CREATE INDEX qmsp_ddl_json_data_age_i32 ON qmsp_ddl_json(JSON_VALUE(data, '$.age' RETURNING NUMBER))",
            },
            _ => throw new NotImplementedException($"write the statements for {driver} / {entity.Name} from the printed builder text"),
        };

        // Oracle: one PL/SQL block; each statement inside EXECUTE IMMEDIATE '...', its quotes doubled here, once.
        private static IEnumerable<string> PackageOracle(List<string> statements)
        {
            var block = new StringBuilder("BEGIN\r\n");
            foreach (string statement in statements)
                block.Append("EXECUTE IMMEDIATE '").Append(statement.Replace("'", "''")).Append("';\r\n");
            block.Append("END;");
            yield return block.ToString();
        }

        // MySQL: all statements in one command, or one command each.
        private static IEnumerable<string> PackageMysqlOneCommand(List<string> statements)
        {
            yield return string.Join(";\r\n", statements) + ";";
        }

        private static IEnumerable<string> PackageMysqlSeparately(List<string> statements) => statements;

        [Theory]
        [MemberData(nameof(Connections))]
        public void RenderedOncePackagedPerContext(string connectionName)
        {
            SqlDbConnection connection = mFixture.GetInstance(connectionName);
            string driver = AppConfiguration.Instance.GetSqlConnection(connectionName).Driver;
            var entities = new List<Type> { typeof(SpikeDdl) };
            if (connection.GetLanguageSpecifics().SupportsJson)
                entities.Add(typeof(SpikeDdlJson));

            foreach (Type entity in entities)
            {
                string table = AllEntities.Inst[entity].TableDescriptor.Name;
                Drop(connection, entity, table);

                // today's builder: its text, and the table it creates
                var builder = connection.GetCreateEntityQueryBuilder(entity);
                builder.PrepareQuery();
                mOutput.WriteLine($"---- {driver} / {entity.Name}: today's builder text\n{builder.Query}");
                using (var create = connection.GetCreateEntityQuery(entity))
                    create.Execute();
                TableSnapshot expected = SchemaReader.Read(connection, driver, table);
                Drop(connection, entity, table);

                List<string> statements = Rendered(driver, entity);
                var packagings = driver == "oracle"
                    ? new (string Name, IEnumerable<string> Commands)[] { ("one block", PackageOracle(statements)) }
                    : new (string Name, IEnumerable<string> Commands)[] { ("one command", PackageMysqlOneCommand(statements)), ("separately", PackageMysqlSeparately(statements)) };

                foreach (var (name, commands) in packagings)
                {
                    try
                    {
                        foreach (string command in commands)
                        {
                            mOutput.WriteLine($"---- {driver} / {entity.Name} / {name}\n{command}");
                            using (var query = connection.GetQuery(command, true))
                                query.ExecuteNoData();
                        }
                        TableSnapshot actual = SchemaReader.Read(connection, driver, table);
                        JsonOf(actual).Should().Be(JsonOf(expected), $"{entity.Name} packaged {name} creates the same table");
                    }
                    finally
                    {
                        Drop(connection, entity, table);
                    }
                }
            }
        }

        private static string JsonOf(TableSnapshot snapshot) => System.Text.Json.JsonSerializer.Serialize(snapshot);

        private static void Drop(SqlDbConnection connection, Type entity, string table)
        {
            if (connection.DoesObjectExist(table, null, "table"))
                using (var drop = connection.GetDropEntityQuery(entity))
                    drop.Execute();
        }
    }
}
