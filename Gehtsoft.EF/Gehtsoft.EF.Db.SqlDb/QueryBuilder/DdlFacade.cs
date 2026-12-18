using System.Collections.Generic;
using System.Linq;
using Gehtsoft.EF.Db.SqlDb.QueryModel;

namespace Gehtsoft.EF.Db.SqlDb.QueryBuilder
{
    /// <summary>
    /// What the DDL builders share as facades over the generator (Phase 3 plan, step 2): the builder states the
    /// operations; the dialect's generator renders and packages them.
    /// </summary>
    internal static class DdlFacade
    {
        /// <summary>The operations as one command.</summary>
        public static string OneCommand(SqlDbLanguageSpecifics specifics, IEnumerable<SqlDdlStatement> operations) =>
            specifics.Generator.CompileDdl(operations, SqlScriptPackaging.OneCommand).Commands[0].Text;

        /// <summary>One operation as one command.</summary>
        public static string OneCommand(SqlDbLanguageSpecifics specifics, SqlDdlStatement operation) =>
            OneCommand(specifics, new[] { operation });

        /// <summary>The operations, a command for each statement.</summary>
        public static string[] CommandPerStatement(SqlDbLanguageSpecifics specifics, IEnumerable<SqlDdlStatement> operations) =>
            specifics.Generator.CompileDdl(operations, SqlScriptPackaging.CommandPerStatement).Commands.Select(c => c.Text).ToArray();
    }
}
