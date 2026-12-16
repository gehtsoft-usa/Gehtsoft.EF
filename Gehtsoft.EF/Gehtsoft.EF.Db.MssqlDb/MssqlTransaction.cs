using System;
using Gehtsoft.EF.Db.SqlDb;
using Microsoft.Data.SqlClient;

namespace Gehtsoft.EF.Db.MssqlDb
{
    public class MssqlTransaction : SqlDbTransaction
    {
        private MssqlDbConnection mDb;
        private readonly string mSavePointName = null;
        private bool mFinalized;

        internal MssqlTransaction(MssqlDbConnection db, SqlTransaction transaction) : base(transaction)
        {
            DbTransaction = transaction;
            mDb = db;
        }
        internal MssqlTransaction(MssqlDbConnection db, SqlTransaction transaction, string savepointName) : base(transaction)
        {
            DbTransaction = transaction;
            mDb = db;
            mSavePointName = savepointName;
            DbTransaction.Save(mSavePointName);
        }

        public SqlTransaction DbTransaction { get; set; }

        public override void Commit()
        {
            if (mSavePointName == null)
            {
                base.Commit();
                // the connection has no active transaction any more, even before this object is disposed
                mDb?.EndTransaction(this);
            }
            else
                mFinalized = true;
        }

        public override void Rollback()
        {
            if (mSavePointName == null)
            {
                base.Rollback();
                mDb?.EndTransaction(this);
            }
            else
            {
                DbTransaction.Rollback(mSavePointName);
                mFinalized = true;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (mSavePointName != null)
            {
                // a nested transaction disposed without a commit rolls back to its savepoint, as in the
                // other drivers; it used to keep its changes in the outer transaction
                if (disposing && !mFinalized)
                    Rollback();
            }
            else
            {
                if (mDb != null)
                {
                    mDb.EndTransaction(this);
                    mDb = null;
                }
                base.Dispose(disposing);
            }
        }
    }
}
