#define REV_HEAD
#pragma warning disable LITEDB_EXPERIMENTAL_COORDINATOR
using System;
using System.IO;
using System.Linq;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;
namespace LiteDB.Tests.Database
{
    public class Rev2_Tests
    {
        const int Chunk = LiteFileStream<string>.MAX_CHUNK_SIZE;
        readonly ITestOutputHelper _out;
        public Rev2_Tests(ITestOutputHelper o) => _out = o;
        // which: all = every type, doc = only BsonDocument (the raw documents of _chunks on dev)
        sealed class M : BsonMapper
        {
            internal bool All; internal Func<BsonDocument, BsonDocument> Map; internal Action<BsonDocument> Hook;
            public override BsonDocument ToDocument<T>(T e) { var d = base.ToDocument(e); if (!All && typeof(T) != typeof(BsonDocument)) return d; Hook?.Invoke(d); return Map(d); }
        }
        static byte[] B(int n, int s) => Enumerable.Range(0, n).Select(i => (byte)(i * 31 + i / 251 + s)).ToArray();
        static byte[] X(byte[] b) => b.Select(x => (byte)(x ^ 90)).ToArray();
        static BsonDocument Conv(string kind, BsonDocument d, bool store)
        {
            var r = new BsonDocument();
            foreach (var f in d.ToArray())
                if (f.Key == "_id") r["_id"] = f.Value;
                else if (kind == "rename") r[store ? "x_" + f.Key : f.Key.StartsWith("x_") ? f.Key.Substring(2) : throw new Exception("unconverted field " + f.Key)] = f.Value;
                else r[f.Key] = store ? new BsonValue(X(BsonSerializer.Serialize(new BsonDocument { ["v"] = f.Value }))) : f.Value.IsBinary ? BsonSerializer.Deserialize(X(f.Value.AsBinary))["v"] : throw new Exception("unconverted field " + f.Key);
            return r;
        }
        static string Try(Action a) { try { a(); return "ok"; } catch (Exception e) { return "FAIL " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; } }
        static void Same(ILiteDatabase db, byte[] x) { var r = new MemoryStream(); db.FileStorage.Download("file", r); if (!r.ToArray().SequenceEqual(x)) throw new Exception("content differs, length " + r.Length + " expected " + x.Length); }

        [Theory]
        [InlineData("direct")] [InlineData("shared")] [InlineData("host")] [InlineData("client")]
        public void Paths(string mode)
        {
            var bad = 0;
            foreach (var kind in new[] { "rename", "encrypt" })
            foreach (var scope in new[] { "all", "doc" })
            foreach (var path in new[] { "upload", "replace", "tx", "write", "flush", "metadata", "exists", "delete" })
            {
                using var file = new TempFile();
                EngineSettings S(bool t) => new EngineSettings { Filename = file.Filename, ReadTransform = !t ? null : (c, v) => v is BsonDocument d && (c == "_chunks" || scope == "all" && c == "_files") ? Conv(kind, d, false) : v };
                ILiteEngine other = null;
                ILiteEngine engine;
                if (mode == "direct") engine = new LiteEngine(S(true));
                else if (mode == "shared") engine = new SharedEngine(S(true));
#if REV_HEAD
                else if (mode == "host") engine = new CoordinatedEngine(S(true));
                else { other = new CoordinatedEngine(S(false)); using (var h = new LiteDatabase(other, new BsonMapper(), false)) h.GetCollection("x").Insert(new BsonDocument()); engine = new CoordinatedEngine(S(true)); }
#else
                else return;
#endif
                try
                {
                    using var db = new LiteDatabase(engine, new M { All = scope == "all", Map = d => Conv(kind, d, true) });
                    var body = B(2 * Chunk + 5, 2);
                    var fs = db.FileStorage;
                    var res = Try(() =>
                    {
                        if (path != "upload" && path != "write") fs.Upload("file", "o", new MemoryStream(B(Chunk + 1, 1)));
                        if (path == "upload" || path == "replace") fs.Upload("file", "n", new MemoryStream(body));
                        else if (path == "tx") { db.BeginTrans(); fs.Upload("file", "n", new MemoryStream(body)); Same(db, body); db.Commit(); }
                        else if (path == "write" || path == "flush")
                            using (var w = fs.OpenWrite("file", "n")) { w.Write(body, 0, Chunk + 7); w.Flush(); w.Flush(); w.Write(body, Chunk + 7, body.Length - Chunk - 7); w.Flush(); }
                        else if (path == "metadata") { body = B(Chunk + 1, 1); if (!fs.SetMetadata("file", new BsonDocument { ["k"] = 1 })) throw new Exception("SetMetadata found no file"); if (fs.FindById("file").Metadata["k"] != 1) throw new Exception("metadata lost"); }
                        else if (path == "exists") { body = B(Chunk + 1, 1); if (!fs.Exists("file")) throw new Exception("Exists false"); }
                        else { if (!fs.Delete("file")) throw new Exception("Delete found no file"); if (fs.FindById("file") != null) throw new Exception("still there"); return; }
                        Same(db, body);
                    });
                    if (res != "ok") bad++;
                    _out.WriteLine($"RES {mode} {kind} {scope} {path}: {res}");
                }
                finally { other?.Dispose(); }
            }
            Assert.Equal(0, bad);
        }

        // Flushed once, then a chunk is stored and the next write fails: the unpublished chunk must go.
        [Theory] [InlineData("none")] [InlineData("rename")] [InlineData("encrypt")]
        public void Failed_writer_after_flush(string kind)
        {
            var m = new M { All = true, Map = d => kind == "none" ? d : Conv(kind, d, true) };
            var s = new EngineSettings { DataStream = new MemoryStream(), ReadTransform = (c, v) => kind != "none" && v is BsonDocument d && (c == "_files") ? Conv(kind, d, false) : v };
            using var db = new LiteDatabase(new LiteEngine(s), m);
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(5, 1), 0, 5); w.Flush();
            w.Write(B(Chunk, 1), 0, Chunk);
            m.Hook = d => { if (d.ContainsKey("data")) throw new InvalidOperationException("mapper"); };
            var e = Try(() => w.Write(B(Chunk, 1), 0, Chunk));
            m.Hook = null;
            Try(() => w.Dispose());
            var ids = string.Join(",", db.GetCollection("_chunks").FindAll().Select(x => x["_id"]["n"].AsInt32));
            _out.WriteLine($"RES orphan {kind}: {e} chunks={ids}");
            Assert.Equal("0", ids);
        }
        [Fact] public void SetMetadata_docscope()
        {
            var s = new EngineSettings { DataStream = new MemoryStream(), ReadTransform = (c, v) => v is BsonDocument d && !d.ContainsKey("exists") && (c == "_files" || c == "_chunks") ? Conv("encrypt", d, false) : v };
            using var db = new LiteDatabase(new LiteEngine(s), new M { Map = d => Conv("encrypt", d, true) });
            db.FileStorage.Upload("file", "a", new MemoryStream(B(5, 1)));
            Same(db, B(5, 1));
            db.FileStorage.SetMetadata("file", new BsonDocument { ["k"] = 1 });
            var after = Try(() => Same(db, B(5, 1)));
            _out.WriteLine("RES setmeta: " + after);
            Assert.Equal("ok", after);
        }
    }
}
