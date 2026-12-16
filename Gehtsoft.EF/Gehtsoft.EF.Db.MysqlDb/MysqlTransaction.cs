using System.Data.Common;
using System.Threading;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.MysqlDb
{
    /// <summary>
    /// <para>A MySQL or MariaDB transaction.</para>
    /// <para>A transaction begun while another one is active is a savepoint inside it: its commit releases the
    /// savepoint, its rollback (or a dispose without a commit) rolls back to the savepoint only, so the outer
    /// transaction stays active. Savepoints need a transactional storage engine such as InnoDB.</para>
    /// </summary>
    public class MysqlDbTransaction : SqlDbTransaction
    {
        private static int gSavepointId;
        private readonly MysqlDbConnection mConnection;
        private readonly DbTransaction mTransaction;
        private bool mFinalized;

        internal bool IsSavePoint { get; }
        internal string SavePoint { get; }

        internal MysqlDbTransaction(MysqlDbConnection db, DbTransaction transaction) : base(transaction)
        {
            mConnection = db;
            mTransaction = transaction;
        }

        internal MysqlDbTransaction(MysqlDbConnection db) : base(null)
        {
            mConnection = db;
            IsSavePoint = true;
            SavePoint = $"ef_sp{Interlocked.Increment(ref gSavepointId)}";
            using (SqlDbQuery query = mConnection.GetQuery($"SAVEPOINT {SavePoint}"))
                query.ExecuteNoData();
        }

        public override void Commit()
        {
            if (IsSavePoint)
            {
                using (SqlDbQuery query = mConnection.GetQuery($"RELEASE SAVEPOINT {SavePoint}"))
                    query.ExecuteNoData();
                mFinalized = true;
            }
            else
            {
                base.Commit();
                // the connection has no active transaction any more, even before this object is disposed
                mConnection.EndTransaction(mTransaction);
            }
        }

        public override void Rollback()
        {
            if (IsSavePoint)
            {
                using (SqlDbQuery query = mConnection.GetQuery($"ROLLBACK TO SAVEPOINT {SavePoint}"))
                    query.ExecuteNoData();
                mFinalized = true;
            }
            else
            {
                base.Rollback();
                // the connection has no active transaction any more, even before this object is disposed
                mConnection.EndTransaction(mTransaction);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (IsSavePoint)
                {
                    if (!mFinalized)
                        Rollback();
                }
                else
                    mConnection.EndTransaction(mTransaction);
            }
            base.Dispose(disposing);
        }
    }
}
