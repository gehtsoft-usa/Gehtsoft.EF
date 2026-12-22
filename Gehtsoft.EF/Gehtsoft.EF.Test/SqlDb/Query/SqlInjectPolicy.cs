using System;
using System.Data;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;
using Gehtsoft.EF.Northwind;
using Gehtsoft.EF.Test.Utils.DummyDb;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb.Query
{
    public sealed class SqlInjectPolicy : IDisposable
    {
        private readonly bool mOriginalPolicy;

        public SqlInjectPolicy()
        {
            mOriginalPolicy = SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries;
        }

        [Fact]
        public void DefaultPolicy()
        {
            mOriginalPolicy.Should().BeTrue();
        }

        [Fact]
        public void ProtectQuote()
        {
            DummySqlConnection connection = new DummySqlConnection(new DummyDbConnection());
            ((Action)(() => connection.GetQuery("select * from a where a.a = 'literal'"))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void ProtectDoubleQuote()
        {
            DummySqlConnection connection = new DummySqlConnection(new DummyDbConnection());

            ((Action)(() => connection.GetQuery("select * from a where a.a = \"literal\""))).Should().Throw<ArgumentException>();
        }

        [Fact]
        public void Success()
        {
            DummySqlConnection connection = new DummySqlConnection(new DummyDbConnection());

            ((Action)(() => connection.GetQuery("select * from a where a.a = :arg"))).Should().NotThrow();
        }

        [Fact]
        public void Override()
        {
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = false;
            DummySqlConnection connection = new DummySqlConnection(new DummyDbConnection());
            ((Action)(() => connection.GetQuery("select * from a where a.a = 'literal'"))).Should().NotThrow();
        }

        public void Dispose()
        {
            SqlInjectionProtectionPolicy.Instance.ProtectFromScalarsInQueries = mOriginalPolicy;
        }
    }
}
