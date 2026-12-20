using Gehtsoft.EF.Db.SqlDb.EntityQueries;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Db.SqlDb.QueryModel;
using SqlStatement = Gehtsoft.EF.Db.SqlDb.Sql.CodeDom.SqlStatement;
using Gehtsoft.EF.Db.SqlDb.Sql.CodeDom;
using Gehtsoft.EF.Entities;
using System;
using System.Collections.Generic;
using System.Data;
using System.Dynamic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gehtsoft.EF.Db.SqlDb.Sql
{
    internal class DeleteRunner : SqlStatementRunner<SqlDeleteStatement>
    {
        private readonly SqlCodeDomBuilder mBuilder;
        private readonly SqlDbConnection mConnection = null;
        private SqlDeleteStatement mDelete;
        private DeleteQueryBuilder mDeleteBuilder = null;

        internal DeleteRunner(SqlCodeDomBuilder builder, SqlDbConnection connection)
        {
            mBuilder = builder;
            mConnection = connection;
        }

        protected override SqlStatement SqlStatement
        {
            get
            {
                return mDelete;
            }
        }

        protected override QueryWithWhereBuilder MainBuilder
        {
            get
            {
                return mDeleteBuilder;
            }
        }

        protected override SqlDbConnection Connection
        {
            get
            {
                return mConnection;
            }
        }

        protected override SqlCodeDomBuilder CodeDomBuilder
        {
            get
            {
                return mBuilder;
            }
        }

        internal override AQueryBuilder GetQueryBuilder(SqlDeleteStatement statement)
        {
            if (mDeleteBuilder == null)
            {
                mDelete = statement;
                ProcessDelete(statement);
            }
            return mDeleteBuilder;
        }

        private void ProcessDelete(SqlDeleteStatement delete)
        {
            Type entityType = mBuilder.EntityByName(delete.TableName);
            if (entityType == null)
                throw new SqlParserException(new SqlError(null, 0, 0, $"Not found entity with name '{delete.TableName}'"));
            EntityDescriptor entityDescriptor = AllEntities.Inst[entityType];
            mDeleteBuilder = Normalizing(mConnection.GetDeleteQueryBuilder(entityDescriptor.TableDescriptor));
            if (delete.EntityEntrys.Count > 0)
                MapSource(delete.EntityEntrys[0], mDeleteBuilder.Entities[0]);

            if (delete.WhereClause != null)
            {
                SqlExpr condition = Translate(delete.WhereClause.RootExpression);
                if (condition != null)
                    mDeleteBuilder.Where.AddCondition(LogOp.And, AsCondition(condition));
            }
        }

        internal void RunWithResult(SqlDeleteStatement delete)
        {
            mBuilder.BlockDescriptors.Peek().LastStatementResult = Run(delete);
        }

        private dynamic Run(SqlDeleteStatement delete)
        {
            dynamic result = null;
            mDelete = delete;
            ProcessDelete(delete);

            using (SqlDbQuery query = mConnection.GetQuery(mDeleteBuilder))
            {
                int deleted = query.ExecuteNoData();
                ExpandoObject subResult = new ExpandoObject();
                (subResult as IDictionary<string, object>).Add("Deleted", deleted);
                result = subResult;
            }
            return result;
        }
    }
}
