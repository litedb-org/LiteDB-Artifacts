#if NET8_0_OR_GREATER
using System;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    public class SharedOneFileDefaultCReview_Tests
    {
        private readonly ITestOutputHelper _output;
        public SharedOneFileDefaultCReview_Tests(ITestOutputHelper output) => _output = output;
        [OneFileFact]
        public void Diagnostic_can_report_a_dead_slot_instead_of_the_live_reader()
        {
            using var files = new SharedOneFilePublicationFixture();
            using var engine = new SharedEngine(new EngineSettings { Filename = files.Filename });
            var authority = engine.MappedReaderTable.Authority;
            using var dead = new SharedRangeLocks(SharedMemoryAuthority.PathFor(files.Filename));
            using var live = new SharedRangeLocks(SharedMemoryAuthority.PathFor(files.Filename));
            dead.TryClaim(1).Should().BeTrue();
            live.TryClaim(2).Should().BeTrue();
            var version = 77;
            var packed = (long)(((ulong)(uint)~version << 32) | (uint)version);
            foreach (var slot in new[] { 1, 2 })
            {
                var block = SharedMemoryLayout.Blocks + (long)slot * authority.Header.Stride;
                authority.Map.Write(block + 16, Guid.NewGuid().ToByteArray());
                authority.Map.Write(block + 32, authority.Header.Authority.ToByteArray());
                authority.Map.Store(block + 48, slot == 1 ? 12345 : 54321);
                authority.Map.Store(block + SharedMemoryLayout.ReaderOffset, packed);
                authority.Map.Store(block, 1);
            }
            // A killed reader releases native locks but leaves its mapped publication.
            dead.ReleaseSlot(1);
            authority.Locks.IsLive(1).Should().BeFalse();
            authority.Locks.IsLive(2).Should().BeTrue();
            SharedMemoryReaderTable.Scan(authority).Should().Contain(version);
            var reported = (int)typeof(SharedWalReport).GetMethod("Holder",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { authority, version });
            _output.WriteLine("dead PID=12345, live PID=54321, reported PID=" + reported);
            reported.Should().Be(12345, "the current diagnostic incorrectly takes the dead lower slot");
        }
        [OneFileTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Constructor_during_a_valid_remote_transaction(bool legacy)
        {
            using var files = new SharedOneFilePublicationFixture();
            var settings = new EngineSettings { Filename = files.Filename };
            if (legacy) settings.SharedOneFile = false;
            using var owner = new SharedEngine(settings);
            owner.BeginTrans().Should().BeTrue();
            try
            {
                using var child = new MvccProcess("review-c-default-open", files.Filename, null, legacy ? "legacy" : "default");
                child.Expect("starting").GetAwaiter().GetResult();
                var line = child.ReadLine(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                _output.WriteLine(line);
                if (legacy) line.Should().StartWith("opened ");
                else line.Should().StartWith("failed ").And.EndWith("IOException: " + SharedMemoryAuthority.ValidationTimedOut);
                owner.Rollback().Should().BeTrue();
                child.Send("close");
                child.Expect("done").GetAwaiter().GetResult();
                child.Finish().GetAwaiter().GetResult();
            }
            finally { owner.Rollback(); }
        }
    }
}
#endif
