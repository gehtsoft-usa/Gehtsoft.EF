using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.MssqlDb;
using Gehtsoft.EF.Db.MysqlDb;
using Gehtsoft.EF.Db.OracleDb;
using Gehtsoft.EF.Db.PostgresDb;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqliteDb;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.QueryModel.Facades
{
    /// <summary>
    /// Phase 2, step 5: the insert builders build SqlInsert, and each dialect's generator packages the generated key and
    /// the explicit identity the way its insert builders did (the expected texts are those builders' texts).
    /// </summary>
    public class InsertFacadeTests
    {
        private static readonly TableDescriptor gTable = CreateTable();

        private static TableDescriptor CreateTable()
        {
            var table = new TableDescriptor { Name = "qm_ins" };
            table.Add(new TableDescriptor.ColumnInfo { Name = "id", PrimaryKey = true, Autoincrement = true, DbType = DbType.Int32 });
            table.Add(new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String });
            return table;
        }

        private static string Insert(SqlDbLanguageSpecifics specifics, bool ignoreAutoIncrement = false, bool returnKey = true)
        {
            var builder = new InsertQueryBuilder(specifics, gTable, ignoreAutoIncrement) { ReturnAutoincrement = returnKey };
            builder.PrepareQuery();
            return builder.Query;
        }

        private static (string Text, SelectQueryBuilder Select) InsertSelect(SqlDbLanguageSpecifics specifics, bool ignoreAutoIncrement = false)
        {
            var select = new SelectQueryBuilder(specifics, gTable);
            if (ignoreAutoIncrement)
                select.AddToResultset(gTable["id"]);
            select.AddToResultset(gTable["name"]);
            var builder = new InsertSelectQueryBuilder(specifics, gTable, select, ignoreAutoIncrement);
            builder.PrepareQuery();
            return (builder.Query, select);
        }

        [Fact]
        public void Standard_NoReadBack()
        {
            using var connection = new DummySqlConnection();
            InsertQueryBuilder builder = connection.GetInsertQueryBuilder(gTable);
            builder.PrepareQuery();
            builder.Query.Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ");
        }

        [Fact]
        public void Sqlite()
        {
            Insert(new SqliteDbLanguageSpecifics()).Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ; select last_insert_rowid();");
            Insert(new SqliteDbLanguageSpecifics(), returnKey: false).Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ");
            Insert(new SqliteDbLanguageSpecifics(), true).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (@id, @name ) ");
            InsertSelect(new SqliteDbLanguageSpecifics()).Text.Should().EndWith("; select last_insert_rowid();").And.StartWith("INSERT INTO qm_ins ( name) SELECT ");
        }

        [Fact]
        public void Mssql()
        {
            var specifics = new MssqlDbLanguageSpecifics();
            Insert(specifics).Should().Be("INSERT INTO qm_ins ( name) OUTPUT INSERTED.id VALUES (@name ) ");
            Insert(specifics, returnKey: false).Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ");
            string nl = Environment.NewLine;
            Insert(specifics, true).Should().Be($"SET IDENTITY_INSERT qm_ins ON;{nl}INSERT INTO qm_ins ( id, name) VALUES (@id, @name ) ;{nl}SET IDENTITY_INSERT qm_ins OFF;{nl}");
            InsertSelect(specifics).Text.Should().StartWith("INSERT INTO qm_ins ( name) OUTPUT INSERTED.id SELECT ");
            InsertSelect(specifics, true).Text.Should().StartWith($"SET IDENTITY_INSERT qm_ins ON;{nl}INSERT INTO qm_ins ( id, name) SELECT ");
        }

        [Fact]
        public void Mysql()
        {
            var specifics = new MariaDbLanguageSpecifics();
            Insert(specifics).Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ; SELECT LAST_INSERT_ID();");
            Insert(specifics, true).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (@id, @name ) ");
            InsertSelect(specifics).Text.Should().EndWith("; SELECT MAX(id) FROM qm_ins;");
            InsertSelect(specifics, true).Text.Should().EndWith("; SET @max = (SELECT MAX(id)+1 FROM qm_ins); SET @query = CONCAT('ALTER TABLE qm_ins AUTO_INCREMENT = ', @max); PREPARE stmt FROM @query; EXECUTE stmt; DEALLOCATE PREPARE stmt;");

            var onlyKey = new TableDescriptor { Name = "qm_key" };
            onlyKey.Add(new TableDescriptor.ColumnInfo { Name = "id", PrimaryKey = true, Autoincrement = true, DbType = DbType.Int32 });
            var empty = new InsertQueryBuilder(specifics, onlyKey) { ReturnAutoincrement = false };
            empty.PrepareQuery();
            empty.Query.Should().Be("INSERT INTO qm_key () VALUES ()");
        }

        [Fact]
        public void Postgres()
        {
            var specifics = new PostgresDbLanguageSpecifics();
            Insert(specifics).Should().Be("INSERT INTO qm_ins ( name) VALUES (@name ) ; SELECT last_value from qm_ins_id_seq;");
            Insert(specifics, true).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (@id, @name ) ; SELECT pg_catalog.setval(pg_get_serial_sequence('qm_ins', 'id'), (SELECT MAX(id) FROM qm_ins));");
            InsertSelect(specifics).Text.Should().EndWith("; SELECT last_value from qm_ins_id_seq;");
        }

        [Fact]
        public void Oracle_TheSequenceFillsTheKey()
        {
            var specifics = new OracleDbLanguageSpecifics();
            Insert(specifics).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (qm_ins_id.nextval, :name )  RETURNING id INTO :id");
            Insert(specifics, returnKey: false).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (qm_ins_id.nextval, :name ) ");
            Insert(specifics, true).Should().Be("INSERT INTO qm_ins ( id, name) VALUES (:id, :name ) ");

            var (text, select) = InsertSelect(specifics);
            text.Should().StartWith("BEGIN \r\nINSERT INTO qm_ins ( name, id) SELECT ")
                .And.Contain(", qm_ins_id.nextval")
                .And.EndWith(";\r\nSELECT qm_ins_id.currval INTO :id FROM dual;\r\nEND; \r\n");
            select.Resultset.Count.Should().Be(1, "the caller's select is not changed (Phase 2 plan, §2.1, item 2)");
        }

        [Fact]
        public void ParameterNames_AndValueExpressions()
        {
            var table = new TableDescriptor { Name = "qm_geo" };
            table.Add(new TableDescriptor.ColumnInfo { Name = "name", DbType = DbType.String });
            table.Add(new TableDescriptor.ColumnInfo { Name = "code", DbType = DbType.String });
            var builder = new InsertQueryBuilder(new SqliteDbLanguageSpecifics(), table);
            builder.SetParameterNames(("name", "n"));
            builder.SetColumnValueExpressions(("code", "UPPER(" + InsertQueryBuilder.ParameterToken + ")"));
            builder.PrepareQuery();
            builder.Query.Should().Be("INSERT INTO qm_geo ( name, code) VALUES (@n, UPPER(@code) ) ");
        }
    }
}
