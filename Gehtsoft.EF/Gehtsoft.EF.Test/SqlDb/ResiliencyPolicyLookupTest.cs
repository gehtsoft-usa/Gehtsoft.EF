using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Test.Utils;
using Xunit;

namespace Gehtsoft.EF.Test.SqlDb
{
    /// <summary>
    /// A resiliency policy registered for a connection string is used by the connections made with that string and by
    /// their queries. The drivers remove the password from the connection string once the connection is open, and the
    /// policy used to be looked up by that changed string, so it was not found for a connection with a password.
    /// </summary>
    public class ResiliencyPolicyLookupTest
    {
        public static TheoryData<string> ConnectionNames(string flags = null) => SqlConnectionSources.SqlConnectionNames(flags);

        private sealed class CountingPolicy : IResiliencyPolicy
        {
            private int mCount;

            public int Count => Volatile.Read(ref mCount);

            private void Hit() => Interlocked.Increment(ref mCount);

            public void Execute(Action action)
            {
                Hit();
                action();
            }

            public TResult Execute<TResult>(Func<TResult> action)
            {
                Hit();
                return action();
            }

            public Task ExecuteAsync(Func<Task> action)
            {
                Hit();
                return action();
            }

            public Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken token)
            {
                Hit();
                return action(token);
            }

            public Task<TResult> ExecuteAsync<TResult>(Func<Task<TResult>> action)
            {
                Hit();
                return action();
            }

            public Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> action, CancellationToken token)
            {
                Hit();
                return action(token);
            }
        }

        private static string SelectOne(string connectionName) => connectionName.StartsWith("oracle", StringComparison.Ordinal) ? "SELECT 1 FROM dual" : "SELECT 1";

        [Theory]
        [MemberData(nameof(ConnectionNames), "")]
        public async Task PolicyForConnectionString_IsUsedByConnectionAndQueries(string connectionName)
        {
            var config = AppConfiguration.Instance.GetSqlConnection(connectionName);
            var policy = new CountingPolicy();
            ResiliencyPolicyDictionary.Instance.SetPolicy(config.ConnectionString, policy, true);
            try
            {
                using (var connection = UniversalSqlDbFactory.Create(config.Driver, config.ConnectionString))
                {
                    connection.ResiliencyPolicy.Should().BeSameAs(policy);

                    int before = policy.Count;
                    using (var query = connection.GetQuery(SelectOne(connectionName)))
                        query.ExecuteReader();
                    policy.Count.Should().BeGreaterThan(before);
                }

                using (var connection = await UniversalSqlDbFactory.CreateAsync(config.Driver, config.ConnectionString, TestContext.Current.CancellationToken))
                    connection.ResiliencyPolicy.Should().BeSameAs(policy);
            }
            finally
            {
                ResiliencyPolicyDictionary.Instance.SetPolicy(config.ConnectionString, null, true);
            }
        }

        [Theory]
        [InlineData("Server=db;User Id=u;Password=secret;Database=x", "Server=db;User Id=u;Database=x")]
        [InlineData("Server=db;User Id=u;PWD=secret;Database=x", "server=db; user id=u; database=x")]
        public void PolicyKey_IgnoresThePasswordAndTheSpelling(string registered, string lookedUp)
        {
            var policy = new CountingPolicy();
            ResiliencyPolicyDictionary.Instance.SetPolicy(registered, policy, true);
            try
            {
                ResiliencyPolicyDictionary.Instance.GetPolicy(lookedUp).Should().BeSameAs(policy);
            }
            finally
            {
                ResiliencyPolicyDictionary.Instance.SetPolicy(registered, null, true);
            }
        }
    }
}
