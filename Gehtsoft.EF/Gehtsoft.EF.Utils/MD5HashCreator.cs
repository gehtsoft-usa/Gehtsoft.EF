using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Gehtsoft.EF.Utils
{
    /// <summary>
    /// The class that creates the specified hash algorithm for a password.
    ///
    /// The type parameter should be a class derived from `HashAlgorithm`.
    /// </summary>
    public static class HashCreator
    {
        // A HashAlgorithm instance is not thread-safe, so only its Create method is cached and every
        // hash is computed with a new instance.
        private static readonly ConcurrentDictionary<Type, MethodInfo> gCreateMethods = new ConcurrentDictionary<Type, MethodInfo>();

        private static HashAlgorithm Create(Type type)
        {
            var method = gCreateMethods.GetOrAdd(type, t =>
            {
                var m = t.GetMethod(nameof(MD5.Create), Type.EmptyTypes);
                if (m == null || !m.IsStatic || !typeof(HashAlgorithm).IsAssignableFrom(m.ReturnType))
                    throw new ArgumentException("The specified type does not contain a parameterless static method Create that returns a HashAlorithm", nameof(type));
                return m;
            });

            if (!(method.Invoke(null, Array.Empty<object>()) is HashAlgorithm algorithm))
                throw new ArgumentException("The Create method returns null", nameof(type));
            return algorithm;
        }

        /// <summary>
        /// Create a password hash as a byte array
        /// </summary>
        /// <param name="type">The hash type (must be a HashAlogorithm-derived class)</param>
        /// <param name="password"></param>
        /// <returns></returns>
        public static byte[] GetBytes(Type type, string password)
        {
            if (password == null)
                throw new ArgumentNullException(nameof(password));
            byte[] encodedPassword = new UTF8Encoding().GetBytes(password);
            using (HashAlgorithm algorithm = Create(type))
                return algorithm.ComputeHash(encodedPassword);
        }

        public static byte[] GetBytes<T>(string password)
            where T : HashAlgorithm => GetBytes(typeof(T), password);

        /// <summary>
        /// Create a password hash as a string.
        /// </summary>
        /// <param name="type">The hash type (must be a HashAlogorithm-derived class)</param>
        /// <param name="password"></param>
        /// <returns></returns>
        public static string GetHexString(Type type, string password)
        {
            byte[] hash = GetBytes(type, password);
            string encoded = BitConverter.ToString(hash).Replace("-", string.Empty).ToLower();
            return encoded;
        }

        /// <summary>
        /// Create a password hash as a string.
        /// </summary>
        /// <param name="password"></param>
        /// <returns></returns>
        public static string GetHexString<T>(string password)
            where T : HashAlgorithm => GetHexString(typeof(T), password);

        /// <summary>
        /// Create a password hash as a string.
        /// </summary>
        /// <param name="type">The hash type (must be a HashAlogorithm-derived class)</param>
        /// <param name="password"></param>
        /// <returns></returns>
        public static string GetBase64String(Type type, string password)
        {
            byte[] hash = GetBytes(type, password);
            string encoded = Convert.ToBase64String(hash);
            return encoded;
        }

        /// <summary>
        /// Create a password hash as a string.
        /// </summary>
        /// <param name="password"></param>
        /// <returns></returns>
        public static string GetBase64String<T>(string password)
            where T : HashAlgorithm => GetBase64String(typeof(T), password);
    }

    /// <summary>
    /// The class that creates MD5 hash for a password.
    /// 
    /// The class is obsolete. Use <see cref="HashCreator"/> class with more secure algorithm (e.g. SHA512) instead.
    /// </summary>
    [Obsolete("MD5 hash is not considered safe enough anymore. Use HashCreator class and specify more secure algorithm as a parameter")]
    public static class MD5HashCreator
    {
        /// <summary>
        /// Create a password hash as a byte array
        /// </summary>
        /// <param name="password"></param>
        /// <returns></returns>
        public static byte[] GetBytes(string password) => HashCreator.GetBytes<MD5>(password);

        /// <summary>
        /// Create a password hash as a string.
        /// </summary>
        /// <param name="password"></param>
        /// <returns></returns>
        public static string GetString(string password) => HashCreator.GetHexString<MD5>(password);
    }
}
