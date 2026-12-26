#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Tests;
using LiteDB.Engine;
using Xunit;
using static LiteDB.Internals.SharedOneFilePublicationFixture;

namespace LiteDB.Internals
{
    // Windows releases the byte-range locks of a killed process some ms after its mutexes. Model: a thread that dies
    // owning main (abandoned) while WRITE stays held for another 200 ms.
    [Collection("SharedOneFilePublication")]
    public class ReviewB_Abandonment_Tests
    {
        [OneFileTheory]
        [InlineData(false)] // control: the writer itself meets the abandoned mutex and waits for WRITE
        [InlineData(true)]  // a read of anybody takes the abandonment first
        public void A_write_after_a_killed_writer_waits_for_its_lock(bool readFirst)
        {
            using var files = new SharedOneFilePublicationFixture();
            using var engine = new SharedEngine(files.Settings);
            using var blocked = new SharedRangeLocks(files.Filename + "-shm");
            using var mutex = SharedMutexFactory.Create(SharedMutexNameFactory.Create(files.Filename, files.Settings.SharedMutexNameStrategy));
            var dead = new Thread(() => { mutex.WaitOne(); blocked.EnterWrite(); });
            dead.Start(); dead.Join();
            var release = Task.Run(() => { Thread.Sleep(200); blocked.ExitWrite(); });
            try
            {
                if (readFirst) using (var r = engine.Query("sentinel", new Query())) r.Read().Should().BeTrue();
                Action write = () => engine.Update("docs", new[] { Row(1, 1) });
                write.Should().NotThrow();
            }
            finally { release.Wait(); }
        }
    }
}
#endif
