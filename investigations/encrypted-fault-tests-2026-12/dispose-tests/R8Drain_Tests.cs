using System;
using System.IO;
using System.Threading;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class R8Drain_Tests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Dispose_stalls_on_a_handle_that_was_in_a_call_when_it_began(bool userDisposesHandle)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "r8b-" + Guid.NewGuid().ToString("N"))).FullName;
            using var inCall = new ManualResetEventSlim(); using var goOn = new ManualResetEventSlim();
            var armed = false;
            var e = new LiteEngine(new EngineSettings { Filename = Path.Combine(dir, "data.db"), ReadTransform = (c, v) => { if (armed) { armed = false; inCall.Set(); goOn.Wait(); } return v; } });
            e.Pragma("TIMEOUT", 5);
            var db = new LiteDatabase(e, disposeOnClose: false);
            db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
            Exception aerr = null, berr = null;
            var a = new Thread(() =>
            {
                var t = db.BeginTransaction();
                t.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 2 });
                armed = true;
                aerr = Record.Exception(() => t.GetCollection("rows").FindById(1));
                if (userDisposesHandle) aerr = Record.Exception(() => t.Dispose()) ?? aerr;
            }) { IsBackground = true };
            a.Start(); inCall.Wait();
            var b = new Thread(() => { var t = db.BeginTransaction(); berr = Record.Exception(() => t.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 })); }) { IsBackground = true };
            b.Start(); Thread.Sleep(300);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var d = new Thread(e.Dispose) { IsBackground = true }; d.Start(); Thread.Sleep(300);
            goOn.Set(); a.Join(1000);
            d.Join(20000);
            File.AppendAllText(Environment.GetEnvironmentVariable("R8_OUT"), $"disposesHandle={userDisposesHandle}: Dispose took {sw.ElapsedMilliseconds} ms (TIMEOUT 5000), a ended={!a.IsAlive} {aerr?.Message} b: {berr?.Message}\n");
        }
    }
}
