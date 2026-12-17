using System.Text;
using Gehtsoft.EF.Db.SqlDb;
using Gehtsoft.EF.Db.SqlDb.QueryBuilder;
using Gehtsoft.EF.Entities;

namespace Gehtsoft.EF.Db.MssqlDb
{
    internal class MssqlSelectQueryBuilder : SelectQueryBuilder
    {
        internal MssqlSelectQueryBuilder(SqlDbLanguageSpecifics specifics, TableDescriptor table) : base(specifics, table)
        {
        }

        public override void PrepareQuery()
        {
            StringBuilder query;

            if ((Limit > 0 || Skip > 0) && (mOrderBy == null || mOrderBy.Count == 0))
            {
                bool allAggregate = true;
                for (int i = 0; i < mResultset.Count && allAggregate; i++)
                    allAggregate &= mResultset[i].IsAggregate;

                if (allAggregate)
                    Limit = Skip = 0;
                else
                {
                    if (mGroupBy != null && mGroupBy.Count > 0)
                        AddOrderByExpr(mGroupBy[0].Expression);
                    else
                        AddOrderBy(Entities[0].Table.PrimaryKey);
                }
            }

            // the CTE of a hierarchical subquery is the prefix of the compiled command (Phase 2 plan, rule 4)
            query = new StringBuilder(CompileCore().Text);

            if (Limit > 0 || Skip > 0)
            {
                query
                    .Append(" OFFSET ")
                    .Append(Skip)
                    .Append(" ROW ");
            }

            if (Limit > 0)
            {
                query.Append(" FETCH NEXT ")
                    .Append(Limit)
                    .Append(" ROWS ONLY");
            }
            mQuery = query.ToString();
        }
    }
}
