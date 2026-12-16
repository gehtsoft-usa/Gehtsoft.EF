using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Gehtsoft.EF.Db.SqlDb
{
    internal static class StringExtension
    {
        public static bool ContainsScalar(this string s, bool wholeQuery = false)
        {
            if (s == null)
                return false;

            int l = s.Length;

            if (l == 0)
                return false;

            for (int i = 0; i < l; i++)
            {
                char c = s[i];
                if (c == '\'' || c == '\"')
                    return true;
                if (c == ';' && !wholeQuery)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// The interface to the resilience policy.
    ///
    /// If you need a good implementation of resiliency policy,
    /// consider [eurl=https://www.nuget.org/packages/Polly/]Polly[/eurl]
    /// package.
    /// </summary>
    public interface IResiliencyPolicy
    {
        /// <summary>
        /// Execute action.
        /// </summary>
        /// <param name="action"></param>
        void Execute(Action action);

        /// <summary>
        /// Execute action asyncronously.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <param name="action"></param>
        /// <returns></returns>
        TResult Execute<TResult>(Func<TResult> action);

        /// <summary>
        /// Execute action asyncronously with cancellation token.
        /// </summary>
        /// <param name="action"></param>
        /// <param name="token"></param>
        /// <returns></returns>
        Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken token);

        /// <summary>
        /// Execution action that returns a value asynchronously with cancellation token.
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <param name="action"></param>
        /// <param name="token"></param>
        /// <returns></returns>
        Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> action, CancellationToken token);
    }

    /// <summary>
    /// The policy of protection against SQL injection.
    /// </summary>
    public class SqlInjectionProtectionPolicy
    {
        /// <summary>
        /// The flag indicating whether execution of the queries containing
        /// scalars shall be prevented.
        /// </summary>
        public bool ProtectFromScalarsInQueries { get; set; } = true;

        private static readonly SqlInjectionProtectionPolicy mInstance = new SqlInjectionProtectionPolicy();

        /// <summary>
        /// Gets an instance of a signleton policy object.
        /// </summary>
        public static SqlInjectionProtectionPolicy Instance => mInstance;
    }

    /// <summary>
    /// The global resiliency policy.
    /// </summary>
    public sealed class ResiliencyPolicyDictionary
    {
        private static readonly ResiliencyPolicyDictionary mInstance = new ResiliencyPolicyDictionary();

        /// <summary>
        /// Gets an instance of a signleton resiliency policy dictionary.
        /// </summary>
        public static ResiliencyPolicyDictionary Instance => mInstance;

        private IResiliencyPolicy mGlobalResiliencyPolicy;

        private readonly ConcurrentDictionary<string, IResiliencyPolicy> mConnectionResiliencyPolicies = new ConcurrentDictionary<string, IResiliencyPolicy>();

        private ResiliencyPolicyDictionary()
        {
        }

        /// <summary>
        /// Sets resiliency policy for all further connections.
        /// </summary>
        /// <param name="policy"></param>
        /// <param name="forceOverride">If flag is `false` the exception will be thrown in case the policy is already set.</param>
        public void SetGlobalPolicy(IResiliencyPolicy policy, bool forceOverride = false)
        {
            if (forceOverride)
                Volatile.Write(ref mGlobalResiliencyPolicy, policy);
            else if (Interlocked.CompareExchange(ref mGlobalResiliencyPolicy, policy, null) != null)
                throw new InvalidOperationException("Global resiliency policy is already set");
        }

        /// <summary>
        /// Sets the resiliency policy for all further connections with the specified connection string.
        /// <para>
        /// The connection strings are compared without the password and regardless of the case of the keys and of the
        /// spaces around them: a driver removes the password from the connection string once the connection is open.
        /// </para>
        /// </summary>
        /// <param name="connectionString"></param>
        /// <param name="policy"></param>
        /// <param name="forceOverride">If flag is `false` the exception will be thrown in case the policy is already set.</param>
        public void SetPolicy(string connectionString, IResiliencyPolicy policy, bool forceOverride = false)
        {
            string key = PolicyKey(connectionString);
            if (forceOverride)
                mConnectionResiliencyPolicies[key] = policy;
            else if (!mConnectionResiliencyPolicies.TryAdd(key, policy))
                throw new InvalidOperationException("Resiliency policy is already set");
        }

        /// <summary>
        /// Gets policy to the specified connection string.
        /// </summary>
        /// <param name="connectionString"></param>
        /// <returns></returns>
        public IResiliencyPolicy GetPolicy(string connectionString)
        {
            if (mConnectionResiliencyPolicies.TryGetValue(PolicyKey(connectionString), out IResiliencyPolicy policy))
                return policy;
            return Volatile.Read(ref mGlobalResiliencyPolicy);
        }

        private static readonly string[] gPasswordKeys = { "password", "pwd" };

        // The connection string without the password, with the keys in one spelling.
        internal static string PolicyKey(string connectionString)
        {
            if (string.IsNullOrEmpty(connectionString))
                return connectionString ?? string.Empty;
            try
            {
                var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
                foreach (string key in gPasswordKeys)
                    builder.Remove(key);
                return builder.ConnectionString;
            }
            catch (ArgumentException)
            {
                return connectionString;
            }
        }
    }
}