using System.Data;
using System.Data.Common;
using System.Threading;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.SqliteDb
{
    public class SqliteDbTransaction : SqlDbTransaction
    {
        private static int gSavepointId;
        private bool mFinalized = false;

        private readonly SqliteDbConnection mConnection;
        internal bool IsSavePoint { get; }
        internal string SavePoint { get; }

        // The ADO.NET transaction of an outer transaction; null for a savepoint.
        internal DbTransaction DbTransaction { get; }

        internal SqliteDbTransaction(SqliteDbConnection db, DbTransaction transaction) : base(transaction)
        {
            IsSavePoint = false;
            SavePoint = null;
            mConnection = db;
            DbTransaction = transaction;
        }
        internal SqliteDbTransaction(SqliteDbConnection db) : base(null)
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

                mConnection.EndTransaction(this);
            }
            base.Dispose(disposing);
        }
    }
}
