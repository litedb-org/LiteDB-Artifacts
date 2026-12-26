using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    public class RevD3_Tests
    {
        private readonly ITestOutputHelper _output;
        public RevD3_Tests(ITestOutputHelper output) => _output = output;
        private static BsonDocument Row(int id, int length) => new BsonDocument { ["_id"] = id, ["p"] = new string('x', length) };

        // leased: the thread also has an ordinary streamed result open, so that two-file Shared pins too
        [Theory]
        [MemberData(nameof(Cases))]
        public void Next_call_after_a_stop(bool oneFile, bool leased, bool stop, string call)
        {
            var file = new TempFile();
            using (var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file.Filename })))
                db.GetCollection("large").Insert(Enumerable.Range(1, 400).Select(id => Row(id, 5000)));
            SharedEngine engine = null; LiteEngine core = null; var active = false; var calls = 0;
            var said = "not called";
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile };
            settings.ReadTransform = (_, value) =>
            {
                if (!active || calls++ != 0) return value;
                if (stop)
                {
                    core.SimulateDiskReadFail = core.SimulateDiskWriteFail = _ => throw new IOException("first");
                    var first = Record.Exception(() => engine.Insert("large", new[] { Row(1000, 20000) }, BsonAutoId.Int32));
                    _output.WriteLine("nested: " + first?.Message);
                }
                Thread.Sleep(100); // the holder has seen the request
                said = "HANGS";
                var error = Record.Exception(() =>
                {
                    switch (call)
                    {
                        case "insert": engine.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32); break;
                        case "begin": if (engine.BeginTrans()) engine.Rollback(); break;
                        case "forupdate": using (var r = engine.Query("large", new Query { ForUpdate = true })) r.Read(); break;
                        case "query": using (var r = engine.Query("large", new Query())) r.Read(); break;
                        case "pragma": engine.Pragma("USER_VERSION", 3); break;
                        case "readpragma": engine.Pragma("USER_VERSION"); break;
                        case "checkpoint": engine.Checkpoint(); break;
                        case "rebuild": engine.Rebuild(null); break;
                        case "commit": engine.Commit(); break;
                        case "dispose": engine.Dispose(); break;
                    }
                });
                said = error == null ? "ok" : error.GetType().Name + ": " + error.Message;
                return value;
            };
            engine = new SharedEngine(settings);
            var reading = new Thread(() =>
            {
                try
                {
                    using var lease = leased ? engine.Query("large", new Query()) : null;
                    lease?.Read();
                    if (leased) engine.Insert("small", new[] { Row(1, 10) }, BsonAutoId.Int32); // now a pin exists
                    using var reader = engine.Query("large", new Query { ForUpdate = true });
                    reader.Read();
                    core = (LiteEngine)typeof(SharedEngine).GetField("_engine", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(engine);
                    _output.WriteLine("pinned " + (engine.Pin != null));
                    active = true;
                    while (reader.Read()) { }
                }
                catch (Exception error) { _output.WriteLine("outer: " + error.GetType().Name + ": " + error.Message); }
            }) { IsBackground = true };
            reading.Start();
            var ended = reading.Join(TimeSpan.FromSeconds(6));
            _output.WriteLine($"CASE oneFile={oneFile} leased={leased} stop={stop} {call}: ended={ended} pin={engine.Pin != null} -> {said}");
            Assert.True(ended, "hangs");
        }

        public static System.Collections.Generic.IEnumerable<object[]> Cases()
        {
            foreach (var mode in new[] { (true, false), (true, true), (false, false), (false, true) })
                foreach (var stop in new[] { true, false })
                    foreach (var call in new[] { "insert", "begin", "forupdate", "query", "pragma", "readpragma", "checkpoint", "rebuild", "commit", "dispose" })
                        yield return new object[] { mode.Item1, mode.Item2, stop, call };
        }
    }
}
