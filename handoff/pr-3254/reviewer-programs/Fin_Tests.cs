using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;
namespace LiteDB.Tests.Database
{
    public class Fin_Tests
    {
        const int Chunk = LiteFileStream<string>.MAX_CHUNK_SIZE;
        readonly ITestOutputHelper _out;
        public Fin_Tests(ITestOutputHelper o) => _out = o;
        sealed class M : BsonMapper
        {
            internal Action<object> Hook;
            public override BsonDocument ToDocument<T>(T e) { var d = base.ToDocument(e); Hook?.Invoke(e); return d; }
        }
        static byte[] B(int n, int s) => Enumerable.Range(0, n).Select(i => (byte)(i * 31 + i / 251 + s)).ToArray();
        static string State<T>(ILiteStorage<T> fs, ILiteDatabase db, T id)
        {
            string r;
            try { var m = new MemoryStream(); fs.Download(id, m); r = "len=" + m.Length + " first=" + (m.Length > 0 ? m.ToArray()[0] : 0); } catch (Exception e) { r = "BROKEN " + e.Message; }
            return r + " chunks=" + string.Join(",", db.GetCollection("_chunks").FindAll().Select(x => x["_id"]["n"].AsInt32));
        }

        // The commit succeeds, what follows it fails.
        public class Late : ILiteEngine
        {
            readonly ILiteEngine _e; internal bool Fail; public Late(ILiteEngine e) => _e = e;
            public int Checkpoint() => _e.Checkpoint();
            public long Rebuild(RebuildOptions o) => _e.Rebuild(o);
            public bool BeginTrans() => _e.BeginTrans();
            public bool Commit() { var r = _e.Commit(); if (Fail) { Fail = false; throw new IOException("checkpoint"); } return r; }
            public bool Rollback() => _e.Rollback();
            public IBsonDataReader Query(string c, Query q) => _e.Query(c, q);
            public int Insert(string c, IEnumerable<BsonDocument> d, BsonAutoId a) => _e.Insert(c, d, a);
            public int Update(string c, IEnumerable<BsonDocument> d) => _e.Update(c, d);
            public int UpdateMany(string c, BsonExpression t, BsonExpression p) => _e.UpdateMany(c, t, p);
            public int Upsert(string c, IEnumerable<BsonDocument> d, BsonAutoId a) => _e.Upsert(c, d, a);
            public int Delete(string c, IEnumerable<BsonValue> i) => _e.Delete(c, i);
            public int DeleteMany(string c, BsonExpression p) => _e.DeleteMany(c, p);
            public bool DropCollection(string n) => _e.DropCollection(n);
            public bool RenameCollection(string n, string m) => _e.RenameCollection(n, m);
            public bool EnsureIndex(string c, string n, BsonExpression e, bool u) => _e.EnsureIndex(c, n, e, u);
            public bool DropIndex(string c, string n) => _e.DropIndex(c, n);
            public BsonValue Pragma(string n) => _e.Pragma(n);
            public bool Pragma(string n, BsonValue v) => _e.Pragma(n, v);
            public bool EnsureVectorIndex(string c, string n, BsonExpression e, LiteDB.Vector.VectorIndexOptions o) => _e.EnsureVectorIndex(c, n, e, o);
            public void Dispose() => _e.Dispose();
        }

        [Theory] [InlineData(false)] [InlineData(true)]
        public void Late_commit_wrapper(bool existing)
        {
            var late = new Late(new LiteEngine(new EngineSettings { DataStream = new MemoryStream() }));
            using var db = new LiteDatabase(late);
            if (existing) db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(9, 2), 0, 9);
            late.Fail = true;
            var e = Record.Exception(() => w.Flush());
            var s = State(db.FileStorage, db, "file");
            _out.WriteLine($"RES late existing={existing} {e?.Message} {s}");
            Assert.DoesNotContain("BROKEN", s);
        }

        // The real engine: the data stream refuses writes of the automatic checkpoint after the commit.
        sealed class Disk : MemoryStream
        {
            internal bool Full;
            public override void Write(byte[] b, int o, int c) { if (Full) throw new IOException("disk full"); base.Write(b, o, c); }
            public override void SetLength(long v) { if (Full && v > Length) throw new IOException("disk full"); base.SetLength(v); }
        }
        [Fact] public void Real_checkpoint()
        {
            var disk = new Disk(); var log = new MemoryStream();
            using var db = new LiteDatabase(new LiteEngine(new EngineSettings { DataStream = disk, LogStream = log }));
            db.CheckpointSize = 0;
            db.FileStorage.Upload("other", "o", new MemoryStream(B(3, 1)));
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(9, 2), 0, 9);
            db.CheckpointSize = 1;
            disk.Full = true;
            var e = Record.Exception(() => w.Flush());
            disk.Full = false;
            string s; try { s = State(db.FileStorage, db, "file"); } catch (Exception x) { s = "closed: " + x.Message; }
            _out.WriteLine($"RES real {e?.GetType().Name} {e?.Message} | {s}");
            using var again = new LiteDatabase(new LiteEngine(new EngineSettings { DataStream = new MemoryStream(disk.ToArray()), LogStream = new MemoryStream(log.ToArray()) }));
            var s2 = State(again.FileStorage, again, "file");
            _out.WriteLine($"RES reopened {s2}");
            Assert.DoesNotContain("BROKEN Invalid", s2); Assert.DoesNotContain("missing", s + s2);
        }

        // SetMetadata: the mapper stores the same file.
        [Theory] [InlineData("write", "up")] [InlineData("read", "up")] [InlineData("write", "del")] [InlineData("read", "del")] [InlineData("write", "flush")]
        public void SetMetadata_nested(string at, string what)
        {
            var m = new M(); LiteDatabase db = null; var armed = false;
            void Go()
            {
                if (!armed) return; armed = false;
                if (what == "up") db.FileStorage.Upload("file", "x", new MemoryStream(B(Chunk + 5, 9)));
                else if (what == "del") db.FileStorage.Delete("file");
                else using (var w = db.FileStorage.OpenWrite("file", "x")) w.Write(B(7, 9), 0, 7);
            }
            m.ResolveMember = (t, i, mm) => { if (mm.FieldName == "mimeType") mm.Deserialize = (v, _) => { if (at == "read") Go(); return v.AsString; }; };
            m.Hook = e => { if (at == "write" && e is LiteFileInfo<string>) Go(); };
            using (db = new LiteDatabase(new MemoryStream(), m))
            {
                db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
                armed = true;
                var e = Record.Exception(() => _out.WriteLine("ret " + db.FileStorage.SetMetadata("file", new BsonDocument { ["k"] = 1 })));
                var s = State(db.FileStorage, db, "file");
                _out.WriteLine($"RES meta {at} {what}: {e?.Message} {s}");
                if (what != "del") Assert.DoesNotContain("BROKEN", s); else Assert.False(db.FileStorage.Exists("file") && s.Contains("BROKEN"));
            }
        }

        void Id<T>(T id)
        {
            using var db = new LiteDatabase(new MemoryStream());
            var fs = db.GetStorage<T>("_files", "_chunks");
            foreach (var tx in new[] { false, true })
            {
                if (tx) db.BeginTrans();
                for (var i = 1; i < 3; i++) fs.Upload(id, "a", new MemoryStream(B(Chunk + 5, i)));
                using (var w = fs.OpenWrite(id, "b")) { w.Write(B(7, 5), 0, 7); w.Flush(); w.Write(B(7, 5), 0, 7); }
                if (tx) db.Commit();
            }
            fs.SetMetadata(id, new BsonDocument { ["k"] = 1 });
            var s = State(fs, db, id);
            _out.WriteLine($"RES id {typeof(T).Name} {s} n={db.GetCollection("_files").Count()}");
            Assert.Equal("len=14 first=5 chunks=0,1", s); Assert.Equal(1, db.GetCollection("_files").Count());
            Assert.True(fs.Delete(id)); Assert.Equal(0, db.GetCollection("_chunks").Count());
        }
        [Fact] public void Ids() { Id(0); Id(0L); Id(Guid.Empty); Id(ObjectId.Empty); Id(0.0); Id<BsonValue>(new BsonValue(0)); }

        [Fact] public void Collation()
        {
            using var db = new LiteDatabase(new LiteEngine(new EngineSettings { DataStream = new MemoryStream(), Collation = new Collation("en-US/IgnoreCase") }));
            db.FileStorage.Upload("File", "o", new MemoryStream(B(3, 1)));
            using (var w = db.FileStorage.OpenWrite("FILE", "n")) { w.Write(B(7, 5), 0, 7); w.Flush(); w.Write(B(Chunk, 5), 0, Chunk); }
            db.FileStorage.Upload("file", "o", new MemoryStream(B(8, 3)));
            var s = State(db.FileStorage, db, "FILE");
            _out.WriteLine("RES coll " + s + db.GetCollection("_files").Count());
            Assert.Equal("len=8 first=3 chunks=0", s);
        }

        // An older build replaces the file and leaves the marker; then the open writer fails.
        [Theory] [InlineData(false)] [InlineData(true)]
        public void Older_build_and_rollback(bool rollback)
        {
            using var db = new LiteDatabase(new MemoryStream());
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(9, 2), 0, 9); w.Flush();
            if (rollback) { db.BeginTrans(); w.Write(B(Chunk, 2), 0, Chunk); w.Flush(); db.Rollback(); }
            else
            {
                db.GetCollection("_chunks").DeleteMany("_id.n >= 0");
                for (var i = 0; i < 3; i++) db.GetCollection("_chunks").Insert(new BsonDocument { ["_id"] = new BsonDocument { ["f"] = "file", ["n"] = i }, ["data"] = B(4, 7) });
                var r = db.GetCollection("_files").FindById("file"); r["length"] = 12L; r["chunks"] = 3; r["uploadDate"] = DateTime.Now.AddSeconds(1); db.GetCollection("_files").Update(r);
            }
            var e = Record.Exception(() => { w.Write(B(Chunk, 2), 0, Chunk); w.Flush(); });
            var s = State(db.FileStorage, db, "file");
            _out.WriteLine($"RES old rollback={rollback} {e?.Message} {s}");
            Assert.NotNull(e);
            Assert.Equal(rollback ? "len=9 first=2 chunks=0" : "len=12 first=7 chunks=0,1,2", s);
        }

        sealed class Once : MemoryStream
        {
            internal bool Armed; internal int Hits;
            void Hit() { if (Armed) { Armed = false; Hits++; throw new IOException("transient write error"); } }
            public override void Write(byte[] b, int o, int c) { Hit(); base.Write(b, o, c); }
            public override void Write(ReadOnlySpan<byte> b) { Hit(); base.Write(b); }
        }
        // Stock SharedEngine: commit closes the engine, whose checkpoint fails once.
        [Theory] [InlineData(false)] [InlineData(true)]
        public void Shared_checkpoint(bool existing)
        {
            var disk = new Once(); var log = new MemoryStream();
            using var db = new LiteDatabase(new SharedEngine(new EngineSettings { DataStream = disk, LogStream = log, Filename = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db") }));
            db.CheckpointSize = 1;
            if (existing) db.FileStorage.Upload("file", "o", new MemoryStream(B(3, 1)));
            var w = db.FileStorage.OpenWrite("file", "n");
            w.Write(B(9, 2), 0, 9);
            disk.Armed = true;
            var e = Record.Exception(() => w.Flush());
            disk.Armed = false;
            var s = State(db.FileStorage, db, "file");
            _out.WriteLine($"RES shared existing={existing} hits={disk.Hits} {e?.GetType().Name} {e?.Message} | {s}");
            Assert.DoesNotContain("missing", s);
        }
        // Files only: a thread interrupt or a write error in the commit of the engine on disk.
        [Fact] public void Converted_rollback_orphan()
        {
            var raw = false; var m = new Conv();
            var set = new EngineSettings { DataStream = new MemoryStream(), ReadTransform = (c, v) => !raw && c == "_files" && v is BsonDocument d ? Conv.Back(d) : v };
            using var db = new LiteDatabase(new LiteEngine(set), m);
            var w = db.FileStorage.OpenWrite("file", "n");
            w.WriteByte(1); w.Flush();
            w.Write(B(Chunk, 2), 0, Chunk); db.BeginTrans(); w.Flush(); db.Rollback();
            var e = Record.Exception(() => { w.WriteByte(1); w.Flush(); });
            _out.WriteLine($"RES convrollback {e?.Message} {State(db.FileStorage, db, "file")}");
        }
        sealed class Conv : BsonMapper
        {
            public override BsonDocument ToDocument<T>(T e) { var d = base.ToDocument(e); if (typeof(T) == typeof(BsonDocument)) return d; var r = new BsonDocument(); foreach (var f in d) r[f.Key == "_id" ? "_id" : "x_" + f.Key] = f.Value; return r; }
            internal static BsonDocument Back(BsonDocument d) { var r = new BsonDocument(); foreach (var f in d) r[f.Key == "_id" ? "_id" : f.Key.Substring(2)] = f.Value; return r; }
        }
    }
}
