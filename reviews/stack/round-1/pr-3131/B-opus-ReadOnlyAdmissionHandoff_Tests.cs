#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Client.Shared;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.ReviewB
{
    public class ReadOnlyAdmissionHandoff_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReadOnlyAdmissionHandoff_Tests(ITestOutputHelper output) => _out = output;

        // One thread closes the last read-only database of a file while another opens it for writing.
        // Public API only; the probe is what a read-only open of another process does first.
        [Fact]
        public void Writable_open_during_last_read_only_close_excludes_other_processes()
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "revb-" + Guid.NewGuid().ToString("N"))).FullName;
            var file = Path.Combine(dir, "a.db");
            using (var db = new LiteDatabase(file)) db.GetCollection("c").Insert(new BsonDocument { ["_id"] = 1 });
            int opened = 0, weak = 0, refused = 0, firstWeak = -1;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var i = 0;
            for (; i < 3000 && clock.Elapsed < TimeSpan.FromSeconds(60); i++)
            {
                var ro = new LiteDatabase("Filename=" + file + ";ReadOnly=true");
                using var start = new Barrier(2);
                LiteDatabase rw = null;
                var opener = Task.Run(() =>
                {
                    start.SignalAndWait();
                    Thread.SpinWait((i % 50) * 200);
                    try { rw = new LiteDatabase(file); }
                    catch (Exception e) when (e is InvalidOperationException || e is IOException) { Interlocked.Increment(ref refused); }
                });
                start.SignalAndWait();
                ro.Dispose();
                opener.Wait();
                if (rw == null) continue;
                opened++;
                rw.GetCollection("c").Upsert(new BsonDocument { ["_id"] = 1, ["i"] = i });
                using (var other = new DatabaseFileLock(file, true, false, file))
                {
                    try { other.Admit(shared: false); weak++; if (firstWeak < 0) firstWeak = i; }
                    catch (IOException) { }
                }
                rw.Dispose();
            }
            _out.WriteLine($"iterations {i}, writable opened {opened}, refused {refused}, writer without exclusive admission {weak} (first at {firstWeak})");
            Directory.Delete(dir, true);
            Assert.Equal(0, weak);
        }
    }
}
#endif
