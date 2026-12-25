#if NET8_0_OR_GREATER
using System;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    /// <summary>Review of #3174, focus B: a Direct open that meets the end of an idle peer's own drain, not one it asked for.</summary>
    [Collection("SharedOneFileRegistry")]
    public class ReviewLingerExpiry_Tests : SharedLingerExclusiveFixture
    {
        public ReviewLingerExpiry_Tests(ITestOutputHelper output) : base(output) { _out = output; }
        private readonly ITestOutputHelper _out;

        [OneFileFact]
        public async Task Direct_open_during_the_peers_own_drain_gets_the_release_tail()
        {
            Seed();
            var peer = StartPeer(Lingering);
            peer.Do("open");
            peer.Do("read");
            peer.Do("close");
            peer.Do("hold:final:admission-release");
            SharedExclusiveRequest.LastOutcome = null;
            peer.Send("release"); // the same drain as at the end of the interval; nobody asked for it
            peer.Reply("at:admission-release"); // slot, DMS, bootstrap are gone; native admission is released next
            var direct = Task.Run(() =>
            {
                using var db = new LiteDatabase(new ConnectionString { Filename = Filename, Connection = ConnectionType.Direct });
                return Docs(db);
            });
            await Task.Delay(50); // far below ReleaseTail (250 ms, 1000 ms on Windows)
            peer.Send("go");
            string[] docs = null;
            var error = await Record.ExceptionAsync(async () => docs = await direct);
            _out.WriteLine("outcome " + SharedExclusiveRequest.LastOutcome + ", " + error);
            error.Should().BeNull();
            docs.Should().Equal("1=saved");
        }
    }
}
#endif
