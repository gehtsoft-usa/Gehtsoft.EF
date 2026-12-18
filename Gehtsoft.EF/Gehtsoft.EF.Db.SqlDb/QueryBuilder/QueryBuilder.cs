using System;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// The base class for all query builders.
    /// </summary>
    public abstract class AQueryBuilder
    {
        protected SqlDbLanguageSpecifics mSpecifics;

        protected AQueryBuilder(SqlDbLanguageSpecifics specifics)
        {
            mSpecifics = specifics;
        }

        /// <summary>
        /// When `true`, the builder skips the string-scalar (SQL-injection) guard on the raw
        /// expressions added to it - column expressions, resultset expressions, and raw condition
        /// operands. Set it only when every raw expression fed to this builder is
        /// framework-generated and trusted (for example a dialect's <see cref="SqlFunctionId.Now"/>
        /// rendering, which legitimately contains a quoted literal), never for a builder that carries
        /// caller-supplied text. The default is `false`.
        /// </summary>
        public bool SuppressScalarProtection { get; set; }

        /// <summary>
        /// Prepares the query.
        /// </summary>
        public abstract void PrepareQuery();

        /// <summary>
        /// Returns the query in SQL.
        ///
        /// You must call <see cref="PrepareQuery"/> before getting the query.
        /// </summary>
        public abstract string Query { get; }

        /// <summary>
        /// TRANSITIONAL (Phase 2 plan, rule 4): the text the dialect put in front of the statement when it was last
        /// compiled (MSSQL moves the CTE of a hierarchy there), or null. A query that takes this builder as a text
        /// subquery takes the prefix as its own.
        /// </summary>
        internal string CompiledPrefix { get; set; }

        /// <summary>
        /// The command of the last <see cref="PrepareQuery"/> when the builder is a facade over the query model
        /// (CLAUDE/QUERY_MODEL), or null for a builder that produces text only. Entity queries execute it (Phase 4).
        /// </summary>
        internal QueryModel.CompiledCommand Compiled { get; set; }

        /// <summary>
        /// How a facade compiles: <see cref="QueryModel.SqlCompileOptions.Facade"/>, or
        /// <see cref="QueryModel.SqlCompileOptions.Entity"/> when an entity query executes the command.
        /// </summary>
        internal QueryModel.SqlCompileOptions CompileOptions { get; set; } = QueryModel.SqlCompileOptions.Facade;

        /// <summary>
        /// The statement of the query as it is now, for a query that embeds this one (a subquery, Phase 4 step 4):
        /// built anew from the builder's state, so it means what the text of the builder means now; its values go
        /// with it. Null for a builder that produces text only, which is embedded as its text.
        /// </summary>
        internal virtual QueryModel.SqlQueryStatement EmbeddedStatement() => null;

        /// <summary>
        /// The text of the statement of the builder as it is embedded in another query, for the scalar guard: a
        /// correlated reference to the enclosing query is named, not an error (Phase 4, step 7). Null for a
        /// text-only builder.
        /// </summary>
        internal string EmbeddedText(QueryModel.SqlQueryStatement statement) =>
            statement == null ? null : mSpecifics.Generator.EmbeddedText(statement, CompileOptions);

        /// <summary>
        /// Prepares the builder as embedding it always did, and gives its text; a builder that refers to the query
        /// that encloses it cannot be compiled alone (Phase 4, step 7), and its text is then made as it reads inside
        /// that query.
        /// </summary>
        /// <param name="statement">The statement of the builder that is embedded.</param>
        /// <param name="always">Prepare even when the builder already has a text.</param>
        internal string PrepareEmbedded(QueryModel.SqlQueryStatement statement, bool always)
        {
            try
            {
                if (always || Query == null)
                    PrepareQuery();
                return Query;
            }
            catch (QueryModel.SqlScopeException)
            {
                return EmbeddedText(statement);
            }
        }
    }
}
