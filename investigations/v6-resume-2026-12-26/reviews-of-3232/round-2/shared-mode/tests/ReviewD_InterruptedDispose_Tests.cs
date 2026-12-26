using System;
using System.IO;
using System.Threading;
using FluentAssertions;
using Xunit;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class ReviewD_InterruptedDispose_Tests
    {
        // D-39: Dispose finishes and gives the interrupt back; it does not throw.
        [Theory]
        [InlineData("connection=direct", false)]
        [InlineData("connection=shared", false)]
        [InlineData("connection=shared;shared one file=false", false)]
        [InlineData("connection=direct", true)]
        [InlineData("connection=shared", true)]
        [InlineData("connection=shared;shared linger=0", true)]
        [InlineData("connection=shared;shared one file=false", true)]
        public void Dispose_of_an_interrupted_thread_finishes(string mode, bool interrupt)
        {
            using var file = new TempFile();
            Exception error = null; var back = false; long log = -1;
            var t = new Thread(() =>
            {
                var db = new LiteDatabase("filename=" + file.Filename + ";" + mode);
                db.GetCollection("a").Insert(new BsonDocument());
                using (var peer = new LiteDatabase("filename=" + file.Filename + ";" + mode))
                    for (var i = 0; i < 20; i++) { db.GetCollection("a").FindById(i); peer.GetCollection("a").Insert(new BsonDocument()); peer.GetCollection("a").Count(); }
                if (interrupt) Thread.CurrentThread.Interrupt();
                error = Record.Exception(() => db.Dispose());
                try { Thread.Sleep(0); Thread.Sleep(1); } catch (ThreadInterruptedException) { back = true; }
                LiteDatabase.ReleaseIdle(file.Filename);
                var name = Path.Combine(Path.GetDirectoryName(file.Filename), Path.GetFileNameWithoutExtension(file.Filename) + "-log" + Path.GetExtension(file.Filename));
                log = File.Exists(name) ? new FileInfo(name).Length : 0;
            });
            t.Start(); t.Join(60000).Should().BeTrue();
            $"error={error?.ToString()} back={back} log={log}".Should().Be($"error= back={interrupt} log=0");
        }
    }
}
