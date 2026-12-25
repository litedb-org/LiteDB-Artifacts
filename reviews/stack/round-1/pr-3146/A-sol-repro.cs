#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    [Collection("SharedOneFilePublication")]
    public class Review3146PowerLoss_Tests
    {
        [OneFileTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Rekey_interrupted_envelopes_recover_from_database(bool interruptedClear)
        {
            using var files = new SharedOneFilePublicationFixture();
            byte[] oldEnvelope;
            byte[] newEnvelope;
            using (var engine = new SharedEngine(files.Settings))
            using (var db = new LiteDatabase(engine, disposeOnClose: false))
            {
                oldEnvelope = engine.MappedReaderTable.Authority.Header.Bytes.ToArray();
                db.Rebuild();
                newEnvelope = engine.MappedReaderTable.Authority.Header.Bytes.ToArray();
                Assert.False(oldEnvelope.SequenceEqual(newEnvelope));
            }
            // Durable image allowed when no msync/fsync separates invalidation and
            // rekey publication: the new first page reached media, the old second
            // page remained there. DB/rebuild publication completed durably.
            var shm = files.Filename + "-shm";
            using (var disk = new FileStream(shm, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                disk.Position = 0;
                var first = interruptedClear ? oldEnvelope.ToArray() : newEnvelope;
                if (interruptedClear) Array.Clear(first, 0, 64);
                disk.Write(first, 0, first.Length);
                disk.Position = SharedMemoryLayout.Page;
                disk.Write(oldEnvelope, 0, oldEnvelope.Length);
                disk.Flush(true);
            }
            // Independent data oracle: the rebuilt database itself is intact.
            using (var direct = new LiteDatabase(files.Filename))
                SharedOneFilePublicationFixture.Verify(direct, 0);
            // A sole opener can discard ephemeral coordination and recover DB/WAL.
            using var recovered = new SharedEngine(files.Settings);
            using var read = new LiteDatabase(recovered, disposeOnClose: false);
            SharedOneFilePublicationFixture.Verify(read, 0);
        }
    }
}
#endif
