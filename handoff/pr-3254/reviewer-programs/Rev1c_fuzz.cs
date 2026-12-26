#pragma warning disable LITEDB_EXPERIMENTAL_COORDINATOR
using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;
namespace LiteDB.Tests.Database
{
    public class Rev1c_Tests
    {
        const int Chunk = LiteFileStream<string>.MAX_CHUNK_SIZE;
        readonly ITestOutputHelper _out;
        public Rev1c_Tests(ITestOutputHelper o) => _out = o;
        sealed class M : BsonMapper
        {
            internal Func<BsonDocument, BsonDocument> Map = d => d;
            public override BsonDocument ToDocument<T>(T e) => Map(base.ToDocument(e));
        }
        static byte[] X(byte[] b) => b.Select(x => (byte)(x ^ 90)).ToArray();
        static BsonDocument Cv(BsonDocument d, bool store) { var r = new BsonDocument(); foreach (var f in d.ToArray()) if (f.Key == "_id") r["_id"] = f.Value; else if (store) r["x_" + f.Key] = X(BsonSerializer.Serialize(new BsonDocument { ["v"] = f.Value })); else r[f.Key.StartsWith("x_") ? f.Key.Substring(2) : throw new Exception("unconverted " + f.Key)] = BsonSerializer.Deserialize(X(f.Value.AsBinary))["v"]; return r; }
        static bool Raw;
        static byte[] B(int n, int s) => Enumerable.Range(0, n).Select(i => (byte)(i * 31 + i / 251 + s)).ToArray();
        static byte[] Read(ILiteDatabase db) { var r = new MemoryStream(); db.FileStorage.Download("file", r); return r.ToArray(); }
        static string Ids(ILiteDatabase db) => string.Join(",", db.GetCollection("_chunks").FindAll().Select(x => x["_id"]["n"].AsInt32));

        [Theory]
        [InlineData("add", 5)] [InlineData("add", Chunk + 5)]
        [InlineData("rename", 5)] [InlineData("rename", Chunk + 5)]
        [InlineData("encrypt", 5)] [InlineData("encrypt", Chunk + 5)]
        [InlineData("binary", 5)] [InlineData("binary", Chunk + 5)]
        public void Consistent(string kind, int size)
        {
            foreach (var action in new[] { "upload", "replace", "write", "tx" })
            {
                BsonDocument Map(BsonDocument d, bool store)
                {
                    var r = new BsonDocument();
                    foreach (var f in d)
                    {
                        if (f.Key == "_id") r["_id"] = f.Value;
                        else if (kind == "rename") r[store ? "x_" + f.Key : f.Key.Substring(2)] = f.Value;
                        else if (kind == "encrypt") r[f.Key] = store ? new BsonValue(BsonSerializer.Serialize(new BsonDocument { ["v"] = f.Value }).Select(b => (byte)(b ^ 90)).ToArray())
                             : BsonSerializer.Deserialize(f.Value.AsBinary.Select(b => (byte)(b ^ 90)).ToArray())["v"];
                        else if (kind == "binary" && f.Value.IsBinary) r[f.Key] = f.Value.AsBinary.Select(b => (byte)(b ^ 90)).ToArray();
                        else r[f.Key] = f.Value;
                    }
                    if (kind == "add" && store) r["tenant"] = 7;
                    return r;
                }
                var m = new M { Map = d => Map(d, true) };
                var s = new EngineSettings { DataStream = new MemoryStream(), ReadTransform = (c, v) => v is BsonDocument d && !c.StartsWith("$") ? Map(d, false) : v };
                using var db = new LiteDatabase(new LiteEngine(s), m);
                var error = Record.Exception(() =>
                {
                    if (action == "replace") db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
                    if (action == "tx") db.BeginTrans();
                    if (action != "write") db.FileStorage.Upload("file", "n", new MemoryStream(B(size, 2)));
                    else using (var w = db.FileStorage.OpenWrite("file", "n")) w.Write(B(size, 2), 0, size);
                    if (action == "tx") db.Commit();
                    Read(db).Should().Equal(B(size, 2));
                });
                _out.WriteLine($"RES {kind} {size} {action}: {(error == null ? "ok" : error.GetType().Name + " " + error.Message.Split('\n')[0].Substring(0, Math.Min(110, error.Message.Split('\n')[0].Length)))}");
            }
        }

        sealed class DocMapper : BsonMapper
        {
            internal Func<BsonDocument, BsonDocument> Map;
            public override BsonDocument ToDocument<T>(T e) => typeof(T) == typeof(BsonDocument) ? Map(base.ToDocument(e)) : base.ToDocument(e);
        }

        // The mapper encrypts (or renames) every field but _id of each BsonDocument, the ReadTransform undoes it.
        [Theory]
        [InlineData("encrypt", 0)] [InlineData("encrypt", 5)] [InlineData("encrypt", Chunk - 1)] [InlineData("encrypt", Chunk)] [InlineData("encrypt", Chunk + 5)]
        [InlineData("rename", 0)] [InlineData("rename", 5)] [InlineData("rename", Chunk - 1)] [InlineData("rename", Chunk)] [InlineData("rename", Chunk + 5)]
        public void Field_encryption(string kind, int size)
        {
            byte[] X(byte[] b) => b.Select(x => (byte)(x ^ 90)).ToArray();
            BsonDocument Map(BsonDocument d, bool store)
            {
                var r = new BsonDocument();
                foreach (var f in d.ToArray())
                    if (f.Key == "_id") r["_id"] = f.Value;
                    else if (kind == "rename") r[store ? "x_" + f.Key : f.Key.Substring(2)] = f.Value;
                    else r[f.Key] = store ? new BsonValue(X(BsonSerializer.Serialize(new BsonDocument { ["v"] = f.Value }))) : BsonSerializer.Deserialize(X(f.Value.AsBinary))["v"];
                return r;
            }
            var s = new EngineSettings { DataStream = new MemoryStream(), ReadTransform = (c, v) => v is BsonDocument d && (c == "_files" || c == "_chunks") ? Map(d, false) : v };
            using var db = new LiteDatabase(new LiteEngine(s), new DocMapper { Map = d => Map(d, true) });
            db.FileStorage.Upload("file", "a", new MemoryStream(B(size, 2)));
            Read(db).Should().Equal(B(size, 2));
            db.FileStorage.Upload("file", "a", new MemoryStream(B(size, 3)));
            Read(db).Should().Equal(B(size, 3));
        }

        static ILiteEngine Engine(string mode, string name) { var s = new EngineSettings { Filename = name, ReadTransform = (c, v) => !Raw && v is BsonDocument d && (c == "_files" || c == "_chunks") ? Cv(d, false) : v }; return mode == "shared" ? new SharedEngine(s) : mode == "coordinated" ? new CoordinatedEngine(s) : (ILiteEngine)new LiteEngine(s); }

        // several nested operations at random hooks, also in the read-back and through another storage instance
        [Theory] [InlineData("direct", 1)] [InlineData("direct", 2)] [InlineData("direct", 3)] [InlineData("shared", 4)] [InlineData("coordinated", 5)]
        public void Fuzz(string mode, int seed)
        {
            var rnd = new Random(seed); var time = System.Diagnostics.Stopwatch.StartNew(); var n = 0; var refused = 0; var orphans = 0; var bad = 0;
            while (time.Elapsed.TotalSeconds < 10)
            {
                n++;
                using var file = new TempFile();
                ILiteDatabase db = null; var armed = false; var depth = 0; var log = ""; var id = 0;
                var streams = new System.Collections.Generic.List<Stream>(); var contents = new System.Collections.Generic.List<byte[]> { new byte[0] };
                byte[] New() { var b = B(new[] { 0, 1, 40, Chunk, Chunk + 3 }[rnd.Next(5)], ++id * 7); contents.Add(b); return b; }
                void Hook(string at)
                {
                    if (!armed || depth > 1 || rnd.Next(5) != 0) return;
                    depth++;
                    try
                    {
                        var st = rnd.Next(2) == 0 ? db.FileStorage : db.GetStorage<string>("_files", "_chunks");
                        switch (rnd.Next(4))
                        {
                            case 0: log += at + ":up "; st.Upload("file", "x", new MemoryStream(New())); break;
                            case 1: log += at + ":del "; st.Delete("file"); break;
                            case 2: log += at + ":open "; streams.Add(st.OpenWrite("file", "y")); break;
                            case 3: log += at + ":flush "; { var w = st.OpenWrite("file", "z"); streams.Add(w); var b = New(); w.Write(b, 0, b.Length); if (rnd.Next(2) == 0) w.Flush(); } break;
                        }
                    }
                    finally { depth--; }
                }
                var m = new M { Map = d => { Hook("map[" + string.Join("|", d.Keys) + "]"); return Cv(d, true); } };

                m.ResolveMember = (t, i, mm) => { if (mm.FieldName == "mimeType") mm.Deserialize = (v, _) => { Hook("read"); return v.AsString; }; };
                using var engine = Engine(mode, file.Filename);
                using (db = new LiteDatabase(engine, m, disposeOnClose: false))
                {
                    if (rnd.Next(2) == 0) db.FileStorage.Upload("file", "o", new MemoryStream(New()));
                    var tx = rnd.Next(2) == 0; var kind = rnd.Next(3);
                    if (tx) db.BeginTrans();
                    armed = true;
                    var body = New();
                    var e = Record.Exception(() =>
                    {
                        if (kind == 0) { db.FileStorage.Upload("file", "n", new MemoryStream(body)); return; }
                        using var w = db.FileStorage.OpenWrite("file", "n");
                        w.Write(body, 0, body.Length);
                        if (kind == 2) { w.Flush(); w.Flush(); }
                    });
                    armed = false;
                    if (e != null) refused++;
                    if (log == "") e.Should().BeNull();
                    void Check(string when)
                    {
                        if (!db.FileStorage.Exists("file")) return;
                        byte[] r = null; var x = Record.Exception(() => r = Read(db));
                        if ((x != null || !contents.Any(c => c.SequenceEqual(r))) && bad++ < 3) _out.WriteLine($"RES BAD {when} {mode} tx={tx} kind={kind} size={body.Length} {log} err={e?.Message} read={x?.Message} len={r?.Length}");
                    }
                    Check("after");
                    var errs = streams.Select(s => Record.Exception(() => s.Dispose())).ToArray();
                    db.Commit();
                    Check("end");
                    if (e == null && errs.All(x => x == null))
                    {
                        var rec = db.GetCollection("_files").FindById("file");
                        Raw = true; var cc = db.GetCollection("_chunks").Count(); var ids = Ids(db); Raw = false;
                        if (cc != (rec == null ? 0 : rec["chunks"].AsInt32) && orphans++ < 3) _out.WriteLine($"RES ORPHAN {mode} tx={tx} kind={kind} size={body.Length} {log} chunks={ids}");
                    }
                }
            }
            _out.WriteLine($"RES fuzz {mode} n={n} refused={refused} bad={bad} orphans={orphans}");
            (bad + orphans).Should().Be(0);
        }

        // nested opens and stages a chunk while the marker is counted up
        [Theory] [InlineData(false)] [InlineData(true)]
        public void Marker_update_overwrites_the_marker_of_a_later_writer(bool transaction)
        {
            var m = new M();
            using var db = new LiteDatabase(new MemoryStream(), m);
            db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
            if (transaction) db.BeginTrans();
            Stream next = null;
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(9, 2), 0, 9);
            m.Map = d =>
            {
                if (next == null && d["p"] == 1)
                {
                    next = db.FileStorage.OpenWrite("file", "nested");
                    next.Write(B(Chunk, 3), 0, Chunk);
                }
                return d;
            };
            var flush = Record.Exception(() => w.Flush());
            next.Should().NotBeNull();
            var end = Record.Exception(() => w.Dispose());
            var nestedEnd = Record.Exception(() => next.Dispose());
            if (transaction) db.Commit();
            _out.WriteLine($"RES flush={flush?.Message} end={end?.Message} nested={nestedEnd?.Message} chunks={Ids(db)} len={Read(db).Length}");
            flush.Should().NotBeNull("a later writer has opened the file");
        }

        // Append in the caller's transaction finds the takeover, but leaves its chunk
        [Theory] [InlineData("open", true)] [InlineData("open", false)] [InlineData("empty", true)] [InlineData("empty", false)] [InlineData("delete", true)] [InlineData("upload", true)]
        public void Append_in_the_callers_transaction(string nested, bool existing)
        {
            var m = new M();
            using var db = new LiteDatabase(new MemoryStream(), m);
            if (existing) db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
            db.BeginTrans();
            db.GetCollection("log").Insert(new BsonDocument());
            Stream next = null; var done = false;
            m.Map = d =>
            {
                if (!done && d.ContainsKey("data"))
                {
                    done = true;
                    if (nested == "open") next = db.FileStorage.OpenWrite("file", "nested");
                    else if (nested == "delete") db.FileStorage.Delete("file");
                    else db.FileStorage.Upload("file", "nested", new MemoryStream(B(nested == "empty" ? 0 : 4, 3)));
                }
                return d;
            };
            var error = Record.Exception(() => db.FileStorage.Upload("file", "n", new MemoryStream(B(Chunk + 5, 2))));
            var nestedError = Record.Exception(() => { if (next != null) { next.Write(B(Chunk + 9, 3), 0, Chunk + 9); next.Dispose(); } });
            var commit = db.Commit();
            _out.WriteLine($"RES {nested} {existing}: outer={error?.Message} nested={nestedError?.Message} commit={commit} log={db.GetCollection("log").Count()} chunks={Ids(db)} exists={db.FileStorage.Exists("file")}");
            nestedError.Should().BeNull();
            var record = db.GetCollection("_files").FindById("file");
            db.GetCollection("_chunks").Count().Should().Be(record == null ? 0 : record["chunks"].AsInt32);
        }

        [Theory] [InlineData("direct")] [InlineData("shared")]
        public void Perf(string mode)
        {
            for (var round = 0; round < 3; round++)
            foreach (var tx in new[] { false, true })
            {
                using var file = new TempFile();
                var set = new EngineSettings { Filename = file.Filename };
                using var db = new LiteDatabase(mode == "shared" ? new SharedEngine(set) : (ILiteEngine)new LiteEngine(set));
                var n = mode == "shared" ? 200 : 2000;
                var data = B(1000, 1);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (tx) db.BeginTrans();
                for (var i = 0; i < n; i++) db.FileStorage.Upload("f" + i, "a", new MemoryStream(data));
                if (tx) db.Commit();
                _out.WriteLine($"RES perf {mode} tx={tx}: {sw.Elapsed.TotalMilliseconds * 1000 / n:0} us/upload");
            }
        }
    }
}
