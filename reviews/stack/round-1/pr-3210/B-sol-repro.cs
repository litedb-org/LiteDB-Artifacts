using System;
using System.Reflection;
using System.Threading;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Issues
{
    public class Review3210LeaseInterrupt_Tests
    {
        [Fact]
        public void Reader_dispose_returns_lease_when_gate_entry_is_interrupted()
        {
            using var engine = new LiteEngine(new EngineSettings { Filename = ":memory:" });
            engine.Insert("rows", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
            var reader = engine.Query("rows", new Query());
            var monitor = engine.GetMonitor();
            var locker = Field(monitor, "_locker");
            var gate = Field(locker, "_transaction");
            var sync = Field(gate, "_sync");
            Exception failure = null;
            using var entered = new ManualResetEventSlim();
            var worker = new Thread(() =>
            {
                entered.Set();
                try { reader.Dispose(); } catch (Exception ex) { failure = ex; }
            }) { IsBackground = true };
            lock (sync)
            {
                worker.Start();
                Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                Assert.True(SpinWait.SpinUntil(() => (worker.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                worker.Interrupt();
                Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
            }
            Assert.IsType<ThreadInterruptedException>(failure);
            Assert.Equal(0, ((LockService)locker).TransactionsCount);
        }
        private static object Field(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    }
}
