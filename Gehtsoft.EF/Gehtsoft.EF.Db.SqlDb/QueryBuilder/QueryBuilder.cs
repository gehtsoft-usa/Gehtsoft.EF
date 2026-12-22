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
        /// Prepares the query.
        /// </summary>
        public abstract void PrepareQuery();

        /// <summary>
        /// Prepares the query with the compile options given instead of the builder's own (<see cref="CompileOptions"/>),
        /// which stay as they are: the parts of one command share the names of their values.
        ///
        /// A builder that compiles a statement of the model must override it; this default is for a builder that has
        /// no values to name (the DDL builders).
        /// </summary>
        internal virtual void PrepareQuery(QueryModel.SqlCompileOptions options) => PrepareQuery();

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

        private QueryModel.SqlStatementMarks mMarks;

        /// <summary>The marks of the builder: every statement it builds takes them as a whole.</summary>
        internal QueryModel.SqlStatementMarks Marks
        {
            get => mMarks;
            set => mMarks = value;
        }

        /// <summary>
        /// The builder holds a logical node of a layer above the model (a dynamic property); the statements it
        /// builds are marked, so the generator lowers them first. Set by that layer when it adds one.
        /// </summary>
        internal bool NeedsLowering
        {
            get => mMarks.NeedsLowering;
            set => mMarks.NeedsLowering = value;
        }

        /// <summary>
        /// The builder holds an expression of the LINQ compiler (Phase 6, decision 3); the statements it builds are marked,
        /// so the generator normalises their booleans. Set by the LINQ compiler.
        /// </summary>
        internal bool NormalizesBooleans
        {
            get => mMarks.NormalizesBooleans;
            set => mMarks.NormalizesBooleans = value;
        }

        /// <summary>
        /// The statement of the query as it is now, for a query that embeds this one (a subquery, Phase 4 step 4):
        /// built anew from the builder's state, so it means what the text of the builder means now; its values go
        /// with it. Null for a builder that produces text only, which is embedded as its text.
        /// </summary>
        internal virtual QueryModel.SqlQueryStatement EmbeddedStatement() => null;

        /// <summary>
        /// What the owner of the builder does before the builder is embedded: an entity query ends the conditions being
        /// written, so that its select builder embedded by itself has them.
        /// </summary>
        internal Action BeforeEmbed { get; set; }

        // ---- the freeze (Phase 4, step 8) -----------------------------------------------------------------

        // why a change would be lost now: null while the builder may change
        private string mFrozenBy;

        /// <summary>
        /// Marks the builder as one whose change would be lost (its entity query is compiled, or it is embedded in
        /// another query); a change after it throws. The first reason stays.
        /// </summary>
        internal virtual void Freeze(string reason)
        {
            if (mFrozenBy == null)
                mFrozenBy = reason;
        }

        /// <summary>Whether a change of the builder would be lost (Phase 4, step 8).</summary>
        internal bool IsFrozen => mFrozenBy != null;

        /// <summary>Called by everything that changes the builder: a change of a frozen builder throws.</summary>
        internal void BeforeChange()
        {
            if (mFrozenBy == null)
                return;
            string message = $"The query cannot be changed after {mFrozenBy}: the change would be lost";
            throw new InvalidOperationException(message);
        }

        /// <summary>
        /// The statement of the builder for a query that embeds it; the builder is frozen from now on, as a change
        /// would not reach the query that embeds it (Phase 4, step 8). Null for a text-only builder.
        /// </summary>
        internal QueryModel.SqlQueryStatement StatementToEmbed()
        {
            BeforeEmbed?.Invoke();
            QueryModel.SqlQueryStatement statement = EmbeddedStatement();
            Freeze("it is embedded in another query");
            return statement;
        }

        /// <summary>
        /// The text of the statement of the builder as it is embedded in another query, for the renderers asked first: a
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
