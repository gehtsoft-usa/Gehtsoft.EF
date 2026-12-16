using System.Data;
using System.Data.Common;
using Gehtsoft.EF.Db.SqlDb;

namespace Gehtsoft.EF.Db.PostgresDb
{
    public class PostgresDbTransaction : SqlDbTransaction
    {
        private static int gSavepointId = 1;
        private bool mFinalized = false;

        private readonly PostgresDbConnection mConnection;
        internal bool IsSavePoint { get; }
        internal string SavePoint { get; }
        internal PostgresDbTransaction(PostgresDbConnection db, DbTransaction transaction) : base(transaction)
        {
            IsSavePoint = false;
            SavePoint = null;
            mConnection = db;
        }
        internal PostgresDbTransaction(PostgresDbConnection db) : base(null)
        {
            IsSavePoint = true;
            SavePoint = $"sp{gSavepointId++}";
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
                base.Commit();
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
                base.Rollback();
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
