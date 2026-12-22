using System;
using System.Collections.Generic;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using Gehtsoft.EF.Utils;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// Combines several sub-queries into a single command so they run in one execution.
    ///
    /// The statements are wrapped using the driver's block markers
    /// - e.g. an engine that requires a `BEGIN ... END;` block gets one, while engines that accept
    /// plain `;`-separated statements get those - and each statement is terminated with the driver's
    /// statement terminator (a semicolon, which is the statement
    /// terminator on every supported engine, including inside a PL/SQL block).
    ///
    /// This builder does NOT manage parameters: parameter names come from the sub-queries as-is, so
    /// repeated names across sub-queries refer to a single parameter (bound once). Ensuring names
    /// are unique where the values differ - and shared where they are the same - is the caller's job.
    /// </summary>
    public class MultiSqlQueryBuilder : AQueryBuilder
    {
        private readonly List<AQueryBuilder> mQueries = new List<AQueryBuilder>();
        private string mQuery;

        [DocgenIgnore]
        public override string Query => mQuery;

        [DocgenIgnore]
        internal protected MultiSqlQueryBuilder(SqlDbLanguageSpecifics specifics) : base(specifics)
        {
        }

        /// <summary>
        /// Adds a sub-query to be combined.
        /// </summary>
        /// <param name="query"></param>
        public void Add(AQueryBuilder query)
        {
            mQueries.Add(query);
            mQuery = null;
        }

        [DocgenIgnore]
        public override void PrepareQuery()
        {
            if (mQuery == null)
                PrepareQuery(CompileOptions);
        }

        internal override void PrepareQuery(SqlCompileOptions options)
        {
            // a value written in two parts (the owner condition of a multi-delete in both of its statements) is one
            // parameter of the command, as it was when the parts shared the text of the condition
            var parts = new Parts(options.SharedValueNames ?? new Dictionary<SqlValue, string>(SqlWriter.NodeIdentity.Instance));
            CompileParts(parts);
            mQuery = mSpecifics.Generator.Package(parts.Steps, SqlScriptPackaging.OneCommand).Commands[0].Text;
            Compiled = new CompiledCommand(mQuery, SqlCommandKind.Batch, parts.Values, Array.Empty<CompiledResultColumn>(),
                                           SqlGeneratedKeyStyle.None, null, Array.Empty<string>());
        }

        // Compiles the sub-queries into the command. A sub-query that combines queries itself gives its own ones: they are
        // statements of this command, with no block of their own, and their values are named with all the others.
        private void CompileParts(Parts parts)
        {
            foreach (AQueryBuilder query in mQueries)
            {
                if (query is MultiSqlQueryBuilder nested)
                {
                    nested.CompileParts(parts);
                    continue;
                }
                query.PrepareQuery(query.CompileOptions.SharingValueNames(parts.ValueNames));
                parts.Add(query);
            }
        }

        // What the sub-queries of one command are compiled into.
        private sealed class Parts
        {
            private readonly HashSet<string> mParameterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public Parts(Dictionary<SqlValue, string> valueNames)
            {
                ValueNames = valueNames;
            }

            /// <summary>The names of the value nodes, shared by the compiles of all the parts.</summary>
            public Dictionary<SqlValue, string> ValueNames { get; }

            public List<SqlDdlStep> Steps { get; } = new List<SqlDdlStep>();

            /// <summary>The values the parts carry, as the compile of each part named them in its text.</summary>
            public List<CompiledParameter> Values { get; } = new List<CompiledParameter>();

            public void Add(AQueryBuilder query)
            {
                Steps.Add(new SqlDdlStep(query.Query, direct: true));
                if (query.Compiled == null)
                    return;
                foreach (CompiledParameter parameter in query.Compiled.Parameters)
                    if (parameter.HasValue && mParameterNames.Add(parameter.Name))
                        Values.Add(parameter);
            }
        }
    }
}
