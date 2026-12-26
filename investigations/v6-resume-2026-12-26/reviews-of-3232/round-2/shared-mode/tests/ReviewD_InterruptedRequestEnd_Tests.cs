#if NET10_0_OR_GREATER
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Client.Shared;
using Xunit;

namespace LiteDB.Tests.Issues
{
    // SharedEngine.AcquirePin: `using (table.RequestWriter(..)) return SharedMutexPin.AcquireTenure(..)`. The end of the
    // request disposes a Timer, which takes a lock of the runtime's timer queue. An interrupt of that wait throws, and the
    // pin that has just been acquired is lost: its holder keeps the writer mutex. The test holds the timer queue's
    // locks to make that wait happen; in the stress run ordinary timer work does it.
    [Collection("SharedMutexNameFactory")]
    public class ReviewD_InterruptedRequestEnd_Tests
    {
        [Theory]
        [InlineData("shared linger=0", false)]
        [InlineData("shared linger=0", true)]
        [InlineData("shared linger=1000", false)]
        [InlineData("shared linger=1000", true)]
        public void An_interrupted_write_leaves_the_writer_free(string linger, bool interrupt)
        {
            using var file = new TempFile();
            var conn = $"filename={file.Filename};connection=shared;{linger}";
            using var first = new LiteDatabase(conn);
            using var second = new LiteDatabase(conn);
            first.GetCollection("a").Insert(new BsonDocument { ["_id"] = 1 });
            Thread.Sleep(300); // the tenure of that write ends

            using var done = new ManualResetEventSlim();
            Exception error = null;
            var writer = new Thread(() =>
            {
                SharedWriterRequests.RequestStage = stage =>
                {
                    if (stage != "request-admitted") return;
                    SharedWriterRequests.RequestStage = null;
                    using var locked = new ManualResetEventSlim();
                    var me = Thread.CurrentThread;
                    new Thread(() =>
                    {
                        var locks = TimerLocks();
                        foreach (var l in locks) l.Enter();
                        locked.Set();
                        Thread.Sleep(500); // the pin is acquired by now and its request ends
                        if (interrupt) me.Interrupt();
                        Thread.Sleep(50);
                        foreach (var l in locks) l.Exit();
                    }) { IsBackground = true }.Start();
                    locked.Wait();
                };
                try { first.GetCollection("a").Insert(new BsonDocument { ["_id"] = 2 }); }
                catch (Exception e) { error = e; }
                // A thread of a pool or of a server lives on.
                try { done.Wait(); } catch (ThreadInterruptedException) { done.Wait(); }
            }) { IsBackground = true };
            writer.Start();
            Thread.Sleep(1500);

            var next = Task.Factory.StartNew(() => second.GetCollection("a").Insert(new BsonDocument { ["_id"] = 3 }), TaskCreationOptions.LongRunning);
            var free = next.Wait(10000);
            done.Set();
            writer.Join();
            next.Wait(20000);
            free.Should().BeTrue("the write that was interrupted ended ({0}) and must have given the writer back", error?.GetType().Name ?? "success");
        }

        private static Lock[] TimerLocks()
        {
            var type = typeof(Timer).Assembly.GetType("System.Threading.TimerQueue");
            var all = (IEnumerable)type.GetProperty("Instances", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
            var gate = type.GetProperty("SharedLock", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return all.Cast<object>().Select(q => (Lock)gate.GetValue(q)).Distinct().ToArray();
        }
    }
}
#endif
