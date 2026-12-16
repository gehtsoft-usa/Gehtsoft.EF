using System.Threading;
using Gehtsoft.EF.Db.SqlDb;
using Oracle.ManagedDataAccess.Client;

namespace Gehtsoft.EF.Db.OracleDb
{
    /// <summary>
    /// <para>An Oracle transaction.</para>
    /// <para>A transaction begun while another one is active is a savepoint inside it: its rollback (or a
    /// dispose without a commit) rolls back to the savepoint only, so the outer transaction stays active.
    /// Oracle cannot release a savepoint, so the commit of a nested transaction only keeps its changes in
    /// the outer transaction.</para>
    /// </summary>
    public class OracleDbTransaction : SqlDbTransaction
    {
        private static int gSavepointId;
        private readonly OracleDbConnection mConnection;
        private readonly OracleTransaction mTransaction;
        private bool mFinalized;

        internal bool IsSavePoint { get; }
        internal string SavePoint { get; }

        internal OracleDbTransaction(OracleDbConnection db, OracleTransaction transaction, bool savePoint) : base(savePoint ? null : transaction)
        {
            mConnection = db;
            mTransaction = transaction;
            IsSavePoint = savePoint;
            if (savePoint)
            {
                SavePoint = $"ef_sp{Interlocked.Increment(ref gSavepointId)}";
                mTransaction.Save(SavePoint);
            }
        }

        public override void Commit()
        {
            if (IsSavePoint)
                mFinalized = true;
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
                mTransaction.Rollback(SavePoint);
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
