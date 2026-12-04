using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.Sdk;
using Xunit.v3;

namespace Gehtsoft.EF.Test.Utils
{
    /// <summary>
    /// Orders tests by [TestOrder]. Since xUnit v4 the order of test methods is decided by an
    /// ITestMethodOrderer (apply with [TestMethodOrderer]); ITestCaseOrderer only orders the
    /// cases (data rows) inside one method. Apply both attributes to keep step-by-step tests in order.
    /// </summary>
    public class TestOrderAttributeOrderer : ITestCaseOrderer, ITestMethodOrderer
    {
        private static int GetOrder(MethodInfo method)
            => method?.GetCustomAttribute<TestOrderAttribute>()?.Order ?? int.MaxValue;

        private static int GetOrder(ITestCase testCase)
            => GetOrder((testCase as IXunitTestCase)?.TestMethod.Method);

        private static int GetOrder(ITestMethod testMethod)
            => GetOrder((testMethod as IXunitTestMethod)?.Method);

        public IReadOnlyCollection<TTestCase> OrderTestCases<TTestCase>(IReadOnlyCollection<TTestCase> testCases)
            where TTestCase : notnull, ITestCase
            => testCases.OrderBy(c => GetOrder(c)).ToArray();

        public IReadOnlyCollection<TTestMethod> OrderTestMethods<TTestMethod>(IReadOnlyCollection<TTestMethod> testMethods)
            where TTestMethod : notnull, ITestMethod
            => testMethods.OrderBy(m => GetOrder(m)).ToArray();
    }
}
