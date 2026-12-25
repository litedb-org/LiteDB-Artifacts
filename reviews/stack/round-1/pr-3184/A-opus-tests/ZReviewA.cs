using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB.Generated;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LiteDB.AotTests
{
    [BsonSourceGenerated] public sealed class RString { public string? Id { get; set; } public string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class RBytes { public byte[]? Id { get; set; } public string Name { get; set; } = ""; }
    public abstract class CustomerBase { public int CustomerId { get; set; } public string Name { get; set; } = ""; }
}
namespace LiteDB.AotTests.Models2
{
    [BsonSourceGenerated] public sealed class Customer : LiteDB.AotTests.CustomerBase { public int Age { get; set; } }
    [BsonSourceGenerated] public sealed class Account { [BsonIgnore] public string Id { get; set; } = ""; public int AccountId { get; set; } public string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class Dict { public int Id { get; set; } public Dictionary<string, object> Data { get; set; } = new(); }
    public enum Small : byte { A = 1, B = 44 }
    [BsonSourceGenerated] public sealed class Narrow { public int Id { get; set; } public byte Level { get; set; } public short S { get; set; } public uint U { get; set; } public Small E { get; set; } }
    [BsonSourceGenerated] public sealed class Uni { public int Id { get; set; } public string 名前 { get; set; } = ""; public string 住所 { get; set; } = ""; public string Email { get; set; } = ""; }
    public abstract class VBase { public virtual string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class VDerived : VBase { public int Id { get; set; } public override string Name { get => base.Name.ToUpperInvariant(); } }
    [BsonSourceGenerated] public sealed class WithCtor
    {
        public WithCtor() { }
        [BsonCtor] public WithCtor(int id, string name) { Id = id; Name = name; Slug = name.ToLowerInvariant(); }
        public int Id { get; set; } public string Name { get; set; } = ""; [BsonIgnore] public string? Slug { get; }
    }
    [BsonSourceGenerated] public sealed class Item { public int Id { get; set; } public string Name { get; set; } = ""; public int? N { get; set; } }

    [TestClass]
    public class ZReviewA
    {
        public TestContext TestContext { get; set; } = null!;
        void Log(string s) => Console.WriteLine(s);
        static BsonMapper M() { var m = new BsonMapper(); LiteDbGeneratedMappings.Register(m); return m; }
        void Try(string name, Func<object?> f)
        {
            try { var r = f(); Log($"{name}: {(r is BsonValue b ? b.ToString() : r is System.Collections.IEnumerable e && r is not string ? "[" + string.Join(", ", e.Cast<object>()) + "]" : r ?? "null")}"); }
            catch (Exception x) { Log($"{name}: THROWS {x.GetType().Name}: {x.Message.Split('\n')[0]}"); }
        }
        void Both<T>(Action<string, LiteDatabase, ILiteCollection<T>> body)
        {
            using (var db = new LiteDatabase(new MemoryStream(), M())) body("reflection", db, db.GetCollection<T>("c"));
            using (var db = new LiteDatabase(new MemoryStream(), M())) body("generated ", db, db.GetGeneratedCollection<T>("c"));
        }

        [TestMethod] public void StringId() => Both<LiteDB.AotTests.RString>((n, db, c) =>
        {
            c.Insert(new LiteDB.AotTests.RString { Id = "ok", Name = "good" });
            Try(n + " Insert(null id)", () => c.Insert(new LiteDB.AotTests.RString { Name = "x" }));
            Try(n + " count after failed insert", () => db.GetCollection("c").Count());
            Try(n + " raw", () => string.Join(" ", db.GetCollection("c").FindAll().Select(x => x.ToString())));
            Try(n + " FindAll", () => c.FindAll().ToList().Count);
            Try(n + " Upsert(null id)", () => c.Upsert(new LiteDB.AotTests.RString { Name = "y" }));
            Try(n + " count after failed upsert", () => db.GetCollection("c").Count());
        });

        [TestMethod] public void BaseTypeId() => Both<Customer>((n, db, c) =>
        {
            var e = new Customer { CustomerId = 5, Name = "a", Age = 1 };
            Try(n + " Insert", () => c.Insert(e));
            Try(n + " raw", () => db.GetCollection("c").FindAll().First());
            Try(n + " FindById(5)", () => c.FindById(5)?.Name);
            Try(n + " Insert same again", () => c.Insert(new Customer { CustomerId = 5, Name = "dup" }));
            e.Name = "changed";
            Try(n + " Update", () => c.Update(e));
            Try(n + " Upsert", () => c.Upsert(e));
            Try(n + " count", () => c.Count());
        });
        [TestMethod] public void BaseTypeId_CrossRead()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            db.GetCollection<Customer>("c").Insert(new Customer { CustomerId = 5, Name = "a" });
            var g = db.GetGeneratedCollection<Customer>("c");
            Try("generated reads reflection file, CustomerId", () => g.FindAll().First().CustomerId);
            Try("generated Find(CustomerId==5)", () => g.Find(x => x.CustomerId == 5).Count());
            var e = g.FindAll().First();
            Try("generated Update", () => g.Update(e));
        }
        [TestMethod] public void IgnoredId() => Both<Account>((n, db, c) =>
        {
            Try(n + " Insert", () => c.Insert(new Account { AccountId = 7, Name = "a" }));
            Try(n + " raw", () => db.GetCollection("c").FindAll().First());
        });
        [TestMethod] public void DictCase() => Both<Dict>((n, db, c) =>
        {
            Try(n + " Insert", () => c.Insert(new Dict { Id = 1, Data = { ["id"] = 1, ["ID"] = 2 } }));
            Try(n + " raw", () => db.GetCollection("c").FindAll().FirstOrDefault());
        });
        [TestMethod] public void Narrowing() => Both<Narrow>((n, db, c) =>
        {
            void One(string f, BsonValue v, Func<Narrow, object> g)
            {
                db.GetCollection("c").Upsert(new BsonDocument { ["_id"] = 1, [f] = v });
                Try($"{n} {f}={v}", () => g(c.FindById(1)));
            }
            One("Level", 300, x => x.Level); One("S", 70000, x => x.S); One("U", -1, x => x.U); One("E", 300, x => x.E);
        });
        [TestMethod] public void QueryMutation() => Both<Item>((n, db, c) =>
        {
            c.Insert(Enumerable.Range(1, 5).Select(i => new Item { Id = i, Name = "n" + i }));
            var q = Query.All("Name");
            Try(n + " FindOne(q)", () => c.FindOne(q).Id);
            Try(n + " Find(q) after FindOne(q)", () => c.Find(q).Count());
            Try(n + " Count(q)", () => c.Count(q));
            var p = Query.All("Name");
            Try(n + " Find(p,0,2)", () => c.Find(p, 0, 2).Count());
            Try(n + " Find(p,2,2)", () => c.Find(p, 2, 2).Count());
            Try(n + " Find(p) after paging", () => c.Find(p).Count());
        });
        [TestMethod] public void Indexes() => Both<Uni>((n, db, c) =>
        {
            Try(n + " EnsureIndex(名前)", () => c.EnsureIndex(x => x.名前));
            Try(n + " EnsureIndex(住所)", () => c.EnsureIndex(x => x.住所));
            Try(n + " named", () => c.EnsureIndex("ix_mail", x => x.Email));
            Try(n + " unnamed same expr", () => c.EnsureIndex(x => x.Email));
            Try(n + " indexes", () => string.Join(",", db.GetCollection("$indexes").FindAll().Select(x => x["name"].AsString)));
        });
        [TestMethod] public void UniqueIndex() => Both<Uni>((n, db, c) =>
        {
            c.EnsureIndex(x => x.Email);
            Try(n + " EnsureIndex unique over non-unique", () => c.EnsureIndex(x => x.Email, true));
            Try(n + " dup insert", () => c.Insert(new[] { new Uni { Id = 1, Email = "a" }, new Uni { Id = 2, Email = "a" } }));
        });
        [TestMethod] public void ReadOnlyIndex()
        {
            var f = Path.Combine(Path.GetTempPath(), "zreview-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                using (var db = new LiteDatabase(f, M())) { var c = db.GetCollection<Uni>("c"); c.Insert(new Uni { Id = 1, Email = "a" }); c.EnsureIndex(x => x.Email); }
                using (var db = new LiteDatabase($"Filename={f};ReadOnly=true", M()))
                {
                    Try("reflection EnsureIndex(existing) read-only", () => db.GetCollection<Uni>("c").EnsureIndex(x => x.Email));
                    Try("generated  EnsureIndex(existing) read-only", () => db.GetGeneratedCollection<Uni>("c").EnsureIndex(x => x.Email));
                }
            }
            finally { File.Delete(f); }
        }
        [TestMethod] public void VirtualGetterOnly() => Both<VDerived>((n, db, c) =>
        {
            Try(n + " Insert", () => c.Insert(new VDerived { Id = 1, Name = "abc" }));
            Try(n + " raw", () => db.GetCollection("c").FindAll().First());
            Try(n + " read", () => c.FindById(1).Name);
        });
        [TestMethod] public void Ctor() => Both<WithCtor>((n, db, c) =>
        {
            c.Insert(new WithCtor(1, "ABC"));
            Try(n + " Slug", () => c.FindById(1).Slug);
        });
        [TestMethod] public void Bulk() => Both<Item>((n, db, c) =>
        {
#pragma warning disable CS0618
            Try(n + " InsertBulk with duplicate", () => c.InsertBulk(new[] { 1, 2, 3, 4, 1 }.Select(i => new Item { Id = i }), 2));
            Try(n + " count", () => c.Count());
        });
        [TestMethod] public void Queries() => Both<Item>((n, db, c) =>
        {
            c.Insert(new[] { new Item { Id = 1, Name = "a", N = null }, new Item { Id = 2, Name = "b", N = 3 }, new Item { Id = 3, Name = "b", N = 9 } });
            Try(n + " select N", () => c.Query().Select(x => x.N).ToList().Select(x => x?.ToString() ?? "null"));
            Try(n + " min N", () => c.Min(x => x.N));
            Try(n + " max N", () => c.Max(x => x.N));
            Try(n + " group", () => c.Query().GroupBy(x => x.Name).ToList().Select(g => g.Key + ":" + g.Count()));
            Try(n + " group agg", () => c.Query().GroupBy(x => x.Name).Select(g => g.Count()).ToList());
            Try(n + " group sum", () => c.Query().GroupBy(x => x.Name).Select(g => g.Sum(x => x.Id)).ToList());
            Try(n + " select self", () => c.Query().Select(x => x).ToList().Select(x => x.Name));
            Try(n + " select init", () => c.Query().Select(x => new Item { Id = x.Id, Name = x.Name + "!" }).ToList().Select(x => x.Id + x.Name));
            Try(n + " select bool", () => c.Query().Select(x => x.Id > 1).ToList());
            Try(n + " select num", () => c.Query().Select(x => x.Id * 1.5).ToList());
            Try(n + " select div", () => c.Query().Select(x => x.Id / 2).ToList());
            Try(n + " select long", () => c.Query().Select(x => (long)x.Id).ToList());
            Try(n + " updatemany", () => c.UpdateMany(x => new Item { Name = x.Name + "?" }, x => x.Id == 1));
            Try(n + " raw", () => db.GetCollection("c").FindById(1));
        });
        [TestMethod] public void FileStorageDateTimeConverter()
        {
            BsonMapper Conv() { var m = new BsonMapper(); m.RegisterType<DateTime>(d => d.ToUniversalTime().ToString("o"), b => DateTime.Parse(b.AsString, null, System.Globalization.DateTimeStyles.RoundtripKind)); return m; }
            using var ms = new MemoryStream();
            using var db = new LiteDatabase(ms, Conv());
            var file = new LiteFileInfo<string>();
            foreach (var (p, v) in new (string, object)[] { ("Id", "a.txt"), ("Filename", "a.txt"), ("MimeType", "text/plain") })
                typeof(LiteFileInfo<string>).GetProperty(p)!.SetValue(file, v);
            // what every version up to this PR does: GetCollection<LiteFileInfo<string>>("_files")
            db.GetCollection<LiteFileInfo<string>>("_files").Insert(file);
            Try("stored by reflection", () => db.GetCollection("_files").FindAll().First());
            Try("reflection read", () => db.GetCollection<LiteFileInfo<string>>("_files").FindById("a.txt").UploadDate.Kind);
            Try("FileStorage.FindById", () => db.FileStorage.FindById("a.txt").Filename);
            Try("FileStorage.FindAll", () => db.FileStorage.FindAll().Count());
        }
    }
}
