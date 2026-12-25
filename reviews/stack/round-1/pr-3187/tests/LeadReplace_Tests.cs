using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class LeadReplace_Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _d = Path.Combine(Path.GetTempPath(), "lead3187-" + Guid.NewGuid().ToString("N"));
        private string X => Path.Combine(_d, "x.db");
        public LeadReplace_Tests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_d); }
        public void Dispose() { try { Directory.Delete(_d, true); } catch { } }
        private static void Put(LiteDatabase db, int from, int n) => db.GetCollection("docs").Upsert(Enumerable.Range(from, n).Select(i => new BsonDocument { ["_id"] = i }));
        private static int Has(LiteDatabase db, int from, int n) => db.GetCollection("docs").Find(LiteDB.Query.Between("_id", from, from + n - 1)).Count();

        [Theory]
        [InlineData("Connection=Shared", true)]
        [InlineData("Connection=Shared", false)]
        [InlineData("Connection=Shared;Shared One File=false", true)]
        public void F1_shared_writes_after_replace(string options, bool replace)
        {
            var b = Path.Combine(_d, "b.db");
            using (var s = new LiteDatabase(b)) Put(s, 1, 100);
            using (var db = new LiteDatabase($"Filename={X};{options}"))
            {
                Put(db, 5000, 20);
                if (replace) File.Move(b, X, true); else File.Delete(X);
                Put(db, 9000, 30); // acknowledged
                _out.WriteLine("own connection sees " + Has(db, 9000, 30) + " of 30 acknowledged");
            }
            using var again = new LiteDatabase(X);
            _out.WriteLine("reopened: " + Has(again, 9000, 30) + " of 30 acknowledged");
            Has(again, 9000, 30).Should().Be(30);
        }

        [Fact]
        public void F2_two_direct_owners_of_one_path()
        {
            var b = Path.Combine(_d, "b.db");
            using (var s = new LiteDatabase(b)) Put(s, 1, 100);
            var a = new LiteDatabase(X); Put(a, 5000, 20);
            File.Move(b, X, true);
            LiteDatabase n = null;
            var e = Record.Exception(() => n = new LiteDatabase(X));
            _out.WriteLine("second open: " + (e?.Message ?? "admitted"));
            if (e != null) { a.Dispose(); return; }
            Put(n, 9000, 200); Put(a, 7000, 30); Put(n, 9200, 200);
            a.Dispose(); n.Dispose();
            using var again = new LiteDatabase(X);
            _out.WriteLine("reopened: " + Has(again, 9000, 400) + " of 400 acknowledged");
            Has(again, 9000, 400).Should().Be(400);
        }

        [Fact]
        public void F3_optin_direct_and_shared_in_one_process()
        {
            using (AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_d), StorageClass.Network, "nfs4"))
            {
                const string u = "Admission=unsafe-shared-storage;";
                using (var d = new LiteDatabase(u + "Filename=" + X))
                {
                    Put(d, 1, 20);
                    var e = Record.Exception(() => { using var s = new LiteDatabase(u + "Connection=Shared;Filename=" + X); Put(s, 1000, 50); });
                    _out.WriteLine("shared: " + (e?.Message ?? "ok"));
                    if (e != null) return;
                    Put(d, 2000, 50);
                }
                using var again = new LiteDatabase(u + "Filename=" + X);
                _out.WriteLine($"reopened: direct {Has(again, 2000, 50)} of 50, shared {Has(again, 1000, 50)} of 50");
                (Has(again, 2000, 50) + Has(again, 1000, 50)).Should().Be(100);
            }
        }
    }
}
