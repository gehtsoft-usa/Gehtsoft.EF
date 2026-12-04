using System;
using System.Data;
using System.Data.Common;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.OracleDb
{
    public class OracleDbQuery : SqlDbQuery
    {
        protected internal OracleDbQuery(OracleDbConnection connection, DbCommand command, SqlDbLanguageSpecifics specifics) : base(connection, command, specifics)
        {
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
