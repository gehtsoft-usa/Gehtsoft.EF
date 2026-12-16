using System.Data;
using System.Data.Common;
using System.Threading;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.PostgresDb
{
    public class PostgresDbTransaction : SqlDbTransaction
    {
        private static int gSavepointId;
        private bool mFinalized = false;
        private bool mEnded = false;

        private readonly PostgresDbConnection mConnection;
        internal bool IsSavePoint { get; }
        internal string SavePoint { get; }
        // The ADO.NET transaction of an outer transaction; null for a savepoint.
        internal DbTransaction DbTransaction { get; }

        internal PostgresDbTransaction(PostgresDbConnection db, DbTransaction transaction) : base(transaction)
        {
            IsSavePoint = false;
            SavePoint = null;
            mConnection = db;
            DbTransaction = transaction;
        }
        internal PostgresDbTransaction(PostgresDbConnection db) : base(null)
        {
            IsSavePoint = true;
            SavePoint = $"sp{Interlocked.Increment(ref gSavepointId)}";
            mConnection = db;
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
                mEnded = true;
                mConnection.EndTransaction(this);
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
                mEnded = true;
                mConnection.EndTransaction(this);
            }
        }

        protected override void Dispose(bool disposing)
        {
            // only on an explicit Dispose: from a finalizer, a ROLLBACK on the shared connection would run
            // on another thread at a random moment
            if (disposing)
            {
                if (IsSavePoint && !mFinalized)
                    Rollback();

                // Npgsql reuses the transaction object of a connection: once this transaction has ended (and
                // was already removed from the connection), the same object may carry the next transaction,
                // which neither ending nor disposing it here may touch.
                if (!mEnded)
                    mConnection.EndTransaction(this);
                else if (mConnection.IsActiveTransaction(DbTransaction))
                    return;
            }
            base.Dispose(disposing);
        }
    }
}
