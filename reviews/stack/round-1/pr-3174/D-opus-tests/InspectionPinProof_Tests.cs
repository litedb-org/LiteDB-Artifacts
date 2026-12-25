#if NET8_0_OR_GREATER && (DEBUG || TESTING)
using System;
using System.IO;
using System.Linq;
using System.Threading;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    // SharedLingerTickerRaces_Tests.Reopen_while_the_idle_participant_drains_goes_cold_without_an_error, plus
    // the assertion that is missing there: while the opener inspects, the drain has released nothing.
    // Remove `while (_inspecting != 0) Monitor.Wait(_gate);` (SharedMemoryReaderTable.CloseResources):
    // the original still passes, these fail.
    [Collection("SharedOneFileRegistry")]
    public sealed class InspectionPinProof_Tests : SharedLingerDutyFixture
    {
        private long _offset;
        public InspectionPinProof_Tests() => SharedIdleTicker.Clock = () => Environment.TickCount64 + Interlocked.Read(ref _offset);

        public override void Dispose()
        {
            SharedParticipantRegistry.AttachStage = null;
            base.Dispose();
            SharedIdleTicker.Clock = null;
        }

        [OneFileTheory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Drain_releases_nothing_while_an_opener_inspects(bool readOnly, bool untilClosed)
        {
            using (var seed = new LiteDatabase(Connection(0))) seed.GetCollection("docs").Insert(Row(1));
            SharedMemoryReaderTable idle;
            using (var db = new LiteDatabase(Connection(Lingering, readOnly)))
            {
                db.GetCollection("docs").Count();
                idle = Engine(db).MappedReaderTable;
            }
            idle.Idle.Should().BeTrue();
            using var detached = new ManualResetEventSlim();
            SharedMemoryFinalClose.FinalCloseStage = stage => { if (stage == "dms-released") detached.Set(); };
            var inspected = 0;
            var released = false;
            SharedParticipantRegistry.AttachStage = stage =>
            {
                if (stage != "inspecting" || Interlocked.Exchange(ref inspected, 1) != 0) return;
                Interlocked.Add(ref _offset, 2L * Lingering);
                SharedIdleTicker.Tick();
                released = untilClosed
                    ? SpinWait.SpinUntil(() => idle.Closed, TimeSpan.FromSeconds(1))
                    : detached.Wait(TimeSpan.FromSeconds(1));
            };
            Exception failure = null;
            try { using var db = new LiteDatabase(Connection(Lingering, readOnly)); Docs(db).Should().Equal("1=saved"); }
            catch (Exception error) { failure = error; }
            SharedParticipantRegistry.AttachStage = null;
            SharedMemoryFinalClose.FinalCloseStage = null;
            inspected.Should().Be(1);
            failure.Should().BeNull();
            released.Should().BeFalse("the drain waits for the inspection before it releases anything");
        }
    }
}
#endif
