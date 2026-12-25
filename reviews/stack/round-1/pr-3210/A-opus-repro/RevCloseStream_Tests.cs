using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Issues
{
    // Public API only.
    public class RevCloseStream_Tests
    {
        private readonly ITestOutputHelper _out;
        public RevCloseStream_Tests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("memory", "write")]
        [InlineData("file", "write")]
        [InlineData("memory", "query")]
        [InlineData("path", "write")]
        public void Acknowledged_commits_survive_a_close_beside_a_running_call(string kind, string call)
        {
            var path = Path.Combine(Path.GetTempPath(), "rev-" + Guid.NewGuid().ToString("n") + ".db");
            Stream stream = kind == "memory" ? new MemoryStream() : kind == "file" ? new FileStream(path, System.IO.FileMode.Create, FileAccess.ReadWrite) : null;
            LiteDatabase Open() => stream == null ? new LiteDatabase(path) : new LiteDatabase(stream);
            var db = Open();
            db.GetCollection("a").Insert(Enumerable.Range(1, 2000).Select(i => new BsonDocument { ["_id"] = i, ["x"] = new string('x', 500) }));
            using var inside = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            IEnumerable<BsonDocument> Lazy()
            {
                yield return new BsonDocument { ["_id"] = 1 };
                inside.Set();
                go.Wait(20000);
                yield return new BsonDocument { ["_id"] = 2 };
            }
            var stop = false;
            var running = Task.Factory.StartNew(() => Record.Exception(() =>
            {
                if (call == "write") db.GetCollection("c").Insert(Lazy());
                else while (!Volatile.Read(ref stop))
                {
                    inside.Set();
                    db.GetCollection("a").Query().Where("LENGTH(x) = 1").ToList();
                }
            }), TaskCreationOptions.LongRunning);
            inside.Wait(20000).Should().BeTrue();

            for (var i = 1; i <= 50; i++) db.GetCollection("b").Insert(new BsonDocument { ["_id"] = i });
            db.GetCollection("b").Count().Should().Be(50);
            db.Dispose();
            go.Set();
            stop = true;
            _out.WriteLine("running call: " + running.Result?.Message);

            using (var next = Open())
            {
                _out.WriteLine($"{kind}/{call}: a={next.GetCollection("a").Count()} b={next.GetCollection("b").Count()} c={next.GetCollection("c").Count()}");
                next.GetCollection("b").Count().Should().Be(50, "each Insert returned before Dispose was called");
            }
            stream?.Dispose();
            File.Delete(path);
        }
    }
}
