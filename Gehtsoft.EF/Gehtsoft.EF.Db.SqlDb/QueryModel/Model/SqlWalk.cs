using System.Collections.Generic;

namespace Gehtsoft.EF.Db.SqlDb.QueryModel
{
    /// <summary>Walks over the model.</summary>
    internal static class SqlWalk
    {
        /// <summary>The statement and every statement nested in it, outer first.</summary>
        public static IEnumerable<SqlStatement> Statements(SqlStatement statement)
        {
            if (statement == null)
                yield break;
            yield return statement;
            foreach (SqlStatement nested in statement.NestedStatements())
                foreach (SqlStatement s in Statements(nested))
                    yield return s;
        }

        /// <summary>The expression and every expression under it, not entering nested statements.</summary>
        public static IEnumerable<SqlExpr> Expressions(SqlExpr expression)
        {
            if (expression == null)
                yield break;
            yield return expression;
            foreach (SqlExpr child in expression.Children)
                foreach (SqlExpr e in Expressions(child))
                    yield return e;
        }

        /// <summary>Every expression of the statement and of the statements nested in it.</summary>
        public static IEnumerable<SqlExpr> AllExpressions(SqlStatement statement)
        {
            foreach (SqlStatement s in Statements(statement))
                foreach (SqlExpr root in s.OwnExpressions())
                    foreach (SqlExpr e in Expressions(root))
                        yield return e;
        }
    }
}
