using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.Legacy
{
    public class NestedTransactionTests : IClassFixture<NestedTransactionTests.Fixture>
    {
        public class Fixture : SqlConnectionFixtureBase
        {
        }

        private readonly Fixture mFixture;

        public NestedTransactionTests(Fixture fixture)
        {
            mFixture = fixture;
        }

        public static TheoryData<string> ConnectionNames(string flags = "")
            => SqlConnectionSources.SqlConnectionNames(flags);

        private static readonly TableDescriptor gTable = new TableDescriptor
        (
            "transactiontest",
            new TableDescriptor.ColumnInfo[]
            {
                new TableDescriptor.ColumnInfo { Name = "vint_pk", DbType = DbType.Int32, PrimaryKey = true, Autoincrement = true},
                new TableDescriptor.ColumnInfo { Name = "vstring", DbType = DbType.String, Size = 32},
            }
        );

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void NestedTransactions(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);

            connection.GetLanguageSpecifics().SupportsTransactions.Should().Be(SqlDbLanguageSpecifics.TransactionSupport.Nested);

            DropTableBuilder dbuilder = connection.GetDropTableBuilder(gTable);
            CreateTableBuilder cbuilder = connection.GetCreateTableBuilder(gTable);
            InsertQueryBuilder ibuilder = connection.GetInsertQueryBuilder(gTable);
            ibuilder.ReturnAutoincrement = false;    // Oracle would return the key into an output parameter

            SqlDbQuery query;

            using (query = connection.GetQuery(dbuilder))
                query.ExecuteNoData();
            TableDescriptor[] schema = connection.Schema();
            schema.Should().NotBeNull();
            schema.Contains(gTable.Name).Should().BeFalse();
            using (query = connection.GetQuery(cbuilder))
                query.ExecuteNoData();

            using (SqlDbTransaction t1 = connection.BeginTransaction())
            {
                using (query = connection.GetQuery(ibuilder))
                {
                    query.BindParam("vstring", "s1");
                    query.ExecuteNoData();
                }

                using (SqlDbTransaction t2 = connection.BeginTransaction())
                {
                    using (query = connection.GetQuery(ibuilder))
                    {
                        query.BindParam("vstring", "s2");
                        query.ExecuteNoData();
                    }
                    t2.Commit();
                }

                using (SqlDbTransaction t3 = connection.BeginTransaction())
                {
                    using (query = connection.GetQuery(ibuilder))
                    {
                        query.BindParam("vstring", "s3");
                        query.ExecuteNoData();
                    }
                    t3.Rollback();
                }

                using (query = connection.GetQuery(ibuilder))
                {
                    query.BindParam("vstring", "s4");
                    query.ExecuteNoData();
                }
                t1.Commit();
            }

            SelectQueryBuilder sbuilder = connection.GetSelectQueryBuilder(gTable);
            sbuilder.AddToResultset(AggFn.Count);
            sbuilder.Where.Property(gTable["vstring"]).Is(CmpOp.Eq).Parameter("vstring");

            using (query = connection.GetQuery(sbuilder))
            {
                query.BindParam("vstring", "s1");
                query.ExecuteReader();
                query.ReadNext();
                query.GetValue<int>(0).Should().Be(1);
            }

            using (query = connection.GetQuery(sbuilder))
            {
                query.BindParam("vstring", "s2");
                query.ExecuteReader();
                query.ReadNext();
                query.GetValue<int>(0).Should().Be(1);
            }

            using (query = connection.GetQuery(sbuilder))
            {
                query.BindParam("vstring", "s3");
                query.ExecuteReader();
                query.ReadNext();
                query.GetValue<int>(0).Should().Be(0);
            }

            using (query = connection.GetQuery(sbuilder))
            {
                query.BindParam("vstring", "s4");
                query.ExecuteReader();
                query.ReadNext();
                query.GetValue<int>(0).Should().Be(1);
            }
        }
        private static void RecreateTable(SqlDbConnection connection)
        {
            using (var query = connection.GetQuery(connection.GetDropTableBuilder(gTable)))
                query.ExecuteNoData();
            using (var query = connection.GetQuery(connection.GetCreateTableBuilder(gTable)))
                query.ExecuteNoData();
        }

        private static void Insert(SqlDbConnection connection, string value)
        {
            InsertQueryBuilder builder = connection.GetInsertQueryBuilder(gTable);
            builder.ReturnAutoincrement = false;     // Oracle would return the key into an output parameter
            using (var query = connection.GetQuery(builder))
            {
                query.BindParam("vstring", value);
                query.ExecuteNoData();
            }
        }

        private static int Count(SqlDbConnection connection, string value)
        {
            SelectQueryBuilder builder = connection.GetSelectQueryBuilder(gTable);
            builder.AddToResultset(AggFn.Count);
            builder.Where.Property(gTable["vstring"]).Is(CmpOp.Eq).Parameter("vstring");
            using (var query = connection.GetQuery(builder))
            {
                query.BindParam("vstring", value);
                query.ExecuteReader();
                query.ReadNext();
                return query.GetValue<int>(0);
            }
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void NestedTransaction_DisposedWithoutCommit_RollsBackToSavepoint(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            RecreateTable(connection);

            using (SqlDbTransaction outer = connection.BeginTransaction())
            {
                Insert(connection, "outer1");
                using (connection.BeginTransaction())
                    Insert(connection, "inner");
                Insert(connection, "outer2");
                outer.Commit();
            }

            Count(connection, "outer1").Should().Be(1);
            Count(connection, "inner").Should().Be(0);
            Count(connection, "outer2").Should().Be(1);
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void NestedTransaction_FailedStatement_OuterTransactionContinues(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            RecreateTable(connection);

            using (SqlDbTransaction outer = connection.BeginTransaction())
            {
                Insert(connection, "outer1");
                using (SqlDbTransaction inner = connection.BeginTransaction())
                {
                    Insert(connection, "inner");
                    bool failed = false;
                    try
                    {
                        using (var query = connection.GetQuery("SELECT * FROM transactiontest_no_such_table"))
                            query.ExecuteReader();
                    }
                    catch (System.Exception)
                    {
                        failed = true;
                    }
                    failed.Should().BeTrue();
                    inner.Rollback();
                }
                Insert(connection, "outer2");
                outer.Commit();
            }

            Count(connection, "outer1").Should().Be(1);
            Count(connection, "inner").Should().Be(0);
            Count(connection, "outer2").Should().Be(1);
        }

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public void CommittedTransaction_DisposedAfterANewOneBegan_KeepsTheNewOne(string connectionName)
        {
            var connection = mFixture.GetInstance(connectionName);
            RecreateTable(connection);

            SqlDbTransaction first = connection.BeginTransaction();
            Insert(connection, "first");
            first.Commit();

            // a commit ends the transaction on the connection, so this one is a new outer transaction
            using (SqlDbTransaction second = connection.BeginTransaction())
            {
                first.Dispose();        // must not end the second transaction
                Insert(connection, "second");
                second.Rollback();
            }

            Count(connection, "first").Should().Be(1);
            Count(connection, "second").Should().Be(0);
        }
    }
}
