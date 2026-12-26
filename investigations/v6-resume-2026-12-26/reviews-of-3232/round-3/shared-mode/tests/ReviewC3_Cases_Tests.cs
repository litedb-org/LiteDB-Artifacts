using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    public class ReviewC3_Cases_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewC3_Cases_Tests(ITestOutputHelper o) => _out = o;

        static string Alive(LiteDatabase db) { var e = Record.Exception(() => { db.GetCollection("keep").Insert(new BsonDocument()); }); return e == null ? "alive" : e.GetType().Name + ": " + e.Message; }

        // A: the index of an IN query is dropped between two of its values
        [Theory]
        [InlineData(false)] // plain index: control
        [InlineData(true)]  // unique index
        public void A_drop_index_during_IN(bool unique)
        {
            using var file = new TempFile(); using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows"); rows.EnsureIndex("k", "k", unique);
            rows.Insert(Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i, ["k"] = i }));
            db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 100, ["k"] = 100 });
            Exception error;
            using (var r = rows.Query().Where("k IN [1,2,3,4,5]").ExecuteReader())
            {
                r.Read(); rows.DropIndex("k");
                error = Record.Exception(() => { while (r.Read()) { } });
            }
            _out.WriteLine($"unique={unique} error={error?.GetType().Name} {error?.Message}");
            var commit = Record.Exception(() => db.Commit()); _out.WriteLine("commit: " + commit?.Message);
            var alive = Alive(db); _out.WriteLine(alive);
            Assert.IsType<LiteException>(error); Assert.Null(commit); Assert.Equal("alive", alive);
        }

        // B: every step re-keys all documents
        [Theory]
        [InlineData(20)]
        [InlineData(100)]
        [InlineData(200)]
        [InlineData(400)]
        public void B_shift_all_each_step(int n)
        {
            using var file = new TempFile(); using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows"); rows.EnsureIndex("pos");
            rows.Insert(Enumerable.Range(1, n).Select(i => new BsonDocument { ["_id"] = i, ["pos"] = i }));
            db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 1, ["pos"] = 1 });
            var seen = 0;
            var error = Record.Exception(() => { foreach (var d in rows.Query().OrderBy("pos").ToEnumerable()) { seen++; rows.UpdateMany("{ pos: pos + 100000 }", "pos >= 0"); } });
            var error2 = error; _out.WriteLine($"n={n} seen={seen} {error?.Message}");
            if (error == null) db.Commit();
            var alive = Alive(db); _out.WriteLine(alive);
            Assert.Null(error); Assert.Equal("alive", alive);
        }

        // C: an updated document that still exists disappears from a sorted key-only result
        [Theory]
        [InlineData("{ rank }")]
        [InlineData("{ rank, x }")]
        public void C_updated_ahead_in_key_only_sort(string select)
        {
            using var file = new TempFile(); using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows"); rows.EnsureIndex("rank");
            rows.Insert(Enumerable.Range(1, 50).Select(i => new BsonDocument { ["_id"] = i, ["rank"] = i, ["x"] = 1 }));
            db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 1, ["rank"] = 1, ["x"] = 1 });
            var n = 0;
            using (var r = rows.Query().OrderBy("rank % 7").Select(select).ExecuteReader())
                while (r.Read()) if (n++ == 0) for (var i = 20; i < 30; i++) rows.Update(new BsonDocument { ["_id"] = i, ["rank"] = 1000 + i, ["x"] = 1 });
            _out.WriteLine($"{select}: {n} of 50"); db.Rollback();
            Assert.Equal(50, n);
        }

        // D: a shared handle whose tenure ends or whose file is gone
        [Theory]
        [InlineData("delete")]
        [InlineData("replace")]
        public void D_shared_handle_enter_fails(string what)
        {
            if (!OperatingSystem.IsLinux()) return;
            using var file = new TempFile();
            string log = "";
            var t = new Thread(() =>
            {
                try
                {
                    var db = new LiteDatabase($"filename={file.Filename};connection=shared");
                    db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
                    var tx = db.BeginTransaction(); tx.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 2 });
                    File.Copy(file.Filename, file.Filename + ".b"); File.Delete(file.Filename); if (what == "replace") File.Move(file.Filename + ".b", file.Filename);
                    log += "insert: " + Record.Exception(() => tx.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 })) + "\n";
                    log += "state " + tx.State + "\n";
                    log += "rollback: " + Record.Exception(tx.Rollback)?.Message + "\n";
                    log += "dispose: " + Record.Exception(tx.Dispose)?.Message + "\n";
                    log += "db: " + Record.Exception(db.Dispose)?.Message + "\n";
                }
                catch (Exception e) { log += e; }
            }) { IsBackground = true };
            t.Start(); var done = t.Join(30000); _out.WriteLine(log); Assert.True(done, "hangs\n" + log);
        }
    }
}
