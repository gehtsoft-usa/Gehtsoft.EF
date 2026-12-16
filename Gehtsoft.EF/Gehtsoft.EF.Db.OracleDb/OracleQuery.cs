using System;
using System.Data;
using System.Data.Common;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Oracle.ManagedDataAccess.Client;

namespace Gehtsoft.EF.Db.OracleDb
{
    public class OracleDbQuery : SqlDbQuery
    {
        protected internal OracleDbQuery(OracleDbConnection connection, DbCommand command, SqlDbLanguageSpecifics specifics) : base(connection, command, specifics)
        {
        }

        // The client statement cache keeps the column description of a statement. The text of a builder used to be
        // new on every build, so it never came from the cache. Now the same text runs again, also after its table is
        // recreated or altered (see QueryNames), and a cached description fails with ORA-00932. So the texts made by
        // the builders stay out of the client cache, as before; the server still shares their cursors. Raw texts use
        // the cache as before.
        protected override void Prepare()
        {
            if (mCommand is OracleCommand command)
                command.AddToStatementCache = !QueryNames.HasPlaceholders(CommandText);
            base.Prepare();
        }

        protected override void HandleFieldName(ref string name)
        {
            name = name.ToUpper();
        }

        public override void BindNull(string name, DbType type)
        {
            if (type == DbType.Boolean)
                type = DbType.Int32;
            else if (type == DbType.Guid)
                type = DbType.String;
            base.BindNull(name, type);
        }

        public override object GetValue(int column)
        {
            if (mReader.GetFieldType(column) == typeof(decimal))
            {
                if (mReader.IsDBNull(column))
                    return default(decimal);

                try
                {
                    return mReader.GetDecimal(column);
                }
                catch (Exception e) when (e is InvalidCastException || e is OverflowException)
                {
                    // the value does not fit into System.Decimal (e.g. AVG result with 38+ digits);
                    // older ODP.NET throws InvalidCastException, 23.26.4xx throws OverflowException
                    return mReader.GetDouble(column);
                }
            }
            return base.GetValue(column);
        }
    }
}
