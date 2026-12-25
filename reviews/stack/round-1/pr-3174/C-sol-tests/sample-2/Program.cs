using System;
using System.IO;
using LiteDB;

var directory = Path.Combine(Path.GetTempPath(), "litedb-migration-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var connection = new ConnectionString
    {
        Filename = Path.Combine(directory, "shared.db"),
        Connection = ConnectionType.Shared
    };
    using var db = new LiteDatabase(connection);
    using var peer = new LiteDatabase(connection);
    peer.Timeout = TimeSpan.FromSeconds(1);
    using (var transaction = db.BeginTransaction())
    {
        _ = transaction.GetCollection("orders").Count();
        try
        {
            using var blocked = peer.BeginTransaction();
            throw new Exception("Expected timeout behind read-only work");
        }
        catch (LiteException error) when (error.ErrorCode == LiteException.LOCK_TIMEOUT) { }
        transaction.Rollback();
    }
    using (var next = peer.BeginTransaction()) next.Commit();
    Console.WriteLine("PASS documentation examples");
}
finally
{
    Directory.Delete(directory, true);
}
