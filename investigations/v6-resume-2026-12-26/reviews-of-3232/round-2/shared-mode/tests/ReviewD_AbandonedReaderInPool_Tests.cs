using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Issues
{
    // TransactionMonitor.Dispose closes the reader streams of a transaction whose call still runs
    // (DiskReader.Abandon). When that call has already returned them to their pools (DiskReader.Dispose, called by
    // TransactionMonitor.RemoveTransaction before it takes the transaction off the list), the closing checkpoint
    // rents a closed stream and fails. "disposed" puts Dispose into that window: the hook runs on the committing
    // thread between the commit and RemoveTransaction and makes the first step of RemoveTransaction itself.
    // Controls: "committed" is the same close just before that step, "returned" a close after the call.
    [Collection("DirectProcessHost")]
    public class ReviewD_AbandonedReaderInPool_Tests
    {
        [Theory]
        [InlineData("memory", null, "returned")]
        [InlineData("memory", null, "disposed")]
        [InlineData("memory", null, "committed")]
        [InlineData("memory", "secret", "returned")]
        [InlineData("memory", "secret", "disposed")]
        [InlineData("memory", "secret", "committed")]
        public void Acknowledged_commits_are_in_the_data_file_after_Dispose(string storage, string password, string when)
        {
            using var file = new TempFile();
            var data = storage == "memory" ? new MemoryStream() : null;
            LiteEngine Open() => new LiteEngine(new EngineSettings { DataStream = data, Filename = data == null ? file.Filename : null, Password = password });
            var engine = Open();
            for (var i = 1; i <= 5; i++) engine.Insert("rows", new[] { new BsonDocument { ["_id"] = i } }, BsonAutoId.Int32);
            Task closing = null;
            void Close() => closing = Task.Factory.StartNew(engine.Dispose, TaskCreationOptions.LongRunning);
            if (when != "returned") TransactionService.AfterCommitStateSet = transaction =>
            {
                TransactionService.AfterCommitStateSet = null;
                if (when == "disposed") transaction.Dispose(); // RemoveTransaction calls it next; twice is harmless
                Close();
                SpinWait.SpinUntil(() => transaction.IsCutOff, 10000).Should().BeTrue();
                Thread.Sleep(50); // AbandonReader follows at once
            };
            int inserted;
            try { inserted = engine.Insert("rows", new[] { new BsonDocument { ["_id"] = 6 } }, BsonAutoId.Int32); }
            finally { TransactionService.AfterCommitStateSet = null; }
            if (when == "returned") Close();
            inserted.Should().Be(1);
            closing.Wait(20000).Should().BeTrue();

            var log = Path.Combine(Path.GetDirectoryName(file.Filename), Path.GetFileNameWithoutExtension(file.Filename) + "-log" + Path.GetExtension(file.Filename));
            var left = data == null && File.Exists(log) ? new FileInfo(log).Length : 0;
            using var cold = Open();
            using var reader = cold.Query("rows", new Query());
            var count = 0; while (reader.Read()) count++;
            $"rows={count} wal={(left > 0 ? "left" : "none")}".Should().Be("rows=6 wal=none");
        }
    }
}
