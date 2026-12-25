using System;
using System.Threading;
using LiteDB;

using var db = new LiteDatabase(":memory:");
using (var transaction = db.BeginTransaction())
{
    var rows = transaction.GetCollection("orders");
    rows.Insert(new BsonDocument { ["_id"] = 1, ["status"] = "paid" });
    Exception failure = null;
    var worker = new Thread(() =>
    {
        try { transaction.Commit(); }
        catch (Exception error) { failure = error; }
    });
    worker.Start();
    worker.Join();
    if (failure != null) throw failure;
    if (transaction.State != LiteTransactionState.Committed) throw new Exception("Commit failed");
}
using (var transaction = db.BeginTransaction())
    transaction.GetCollection("orders").Insert(new BsonDocument { ["_id"] = 2 });
if (db.GetCollection("orders").Count() != 1) throw new Exception("Dispose must roll back");
Console.WriteLine("PASS documentation examples");
