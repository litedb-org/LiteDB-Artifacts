#nullable enable
// Failing tests for the valid findings of round 1 on PR #3184. Copy into LiteDB.AotTests/. Every test asserts the expected
// (reflection mapper or documented) behaviour and fails at bce0a5431 / 67b60845d unless its comment says otherwise.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using LiteDB.Generated;
using LiteDB.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LiteDB.AotTests.Round1
{
    [BsonSourceGenerated] public sealed class StrId { public string? Id { get; set; } public string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class BytesId { public byte[]? Id { get; set; } public string Name { get; set; } = ""; }
    public abstract class CustomerBase { public int CustomerId { get; set; } public string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class Customer : CustomerBase { public int Age { get; set; } }
    [BsonSourceGenerated] public sealed class Account { [BsonIgnore] public string Id { get; set; } = ""; public int AccountId { get; set; } public string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class Bag { public int Id { get; set; } public Dictionary<string, object?> Data { get; set; } = new(); }
    public enum Small : byte { A = 1, B = 44 }
    [BsonSourceGenerated] public sealed class Narrow { public int Id { get; set; } public byte Level { get; set; } public short S { get; set; } public uint U { get; set; } public Small E { get; set; } public float F { get; set; } }
    [BsonSourceGenerated] public sealed class Uni { public int Id { get; set; } public string 名前 { get; set; } = ""; public string Email { get; set; } = ""; }
    public class SecretBase { public int Id { get; set; } public string Secret { get; set; } = ""; public string Other { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class HidesSecret : SecretBase { [BsonIgnore] public new string Secret { get => base.Secret; set => base.Secret = value; } }
    [BsonSourceGenerated] public sealed class FieldId { [BsonField("_id")] public int Key { get; set; } public string A { get; set; } = ""; }
    public abstract class VBase { public virtual string Name { get; set; } = ""; }
    [BsonSourceGenerated] public sealed class VDerived : VBase { public int Id { get; set; } public override string Name { get => base.Name.ToUpperInvariant(); } }
    [BsonSourceGenerated] public sealed class Item { public int Id { get; set; } public string Name { get; set; } = ""; }

    [TestClass]
    public class Round1Pr3184Tests
    {
        private static BsonMapper M() { var m = new BsonMapper(); LiteDbGeneratedMappings.Register(m); return m; }
        private static string Raw(LiteDatabase db, string c) => string.Join(" ", db.GetCollection(c).FindAll().Select(x => x.ToString()));
        private static Exception? Catch(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

        [DataTestMethod, DataRow("insert"), DataRow("upsert")]
        public void F1_FailedSingleWriteStoresNothing(string op)
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var c = db.GetGeneratedCollection<StrId>("c");
            c.Insert(new StrId { Id = "ok" });
            var b = db.GetGeneratedCollection<BytesId>("b");
            var e = Catch(() => { if (op == "insert") c.Insert(new StrId()); else c.Upsert(new StrId()); });
            var e2 = Catch(() => { if (op == "insert") b.Insert(new BytesId()); else b.Upsert(new BytesId()); });
            Console.WriteLine(e?.Message + " | " + e2?.Message + " | " + Raw(db, "c") + " | " + Raw(db, "b"));
            Assert.IsNotNull(e);
            Assert.AreEqual(1, db.GetCollection("c").Count());
            Assert.AreEqual(1, c.FindAll().Count());
            Assert.AreEqual(0, db.GetCollection("b").Count());
        }

        [TestMethod]
        public void F3_ConcreteTypeNameIdInheritedFromBase()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            db.GetCollection<Customer>("c").Insert(new Customer { CustomerId = 5, Name = "a" });
            Assert.AreEqual(5, db.GetGeneratedCollection<Customer>("c").FindAll().Single().CustomerId);
        }

        [TestMethod]
        public void F4_IgnoredHidingPropertyIsNotStored()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            db.GetCollection<HidesSecret>("r").Insert(new HidesSecret { Id = 1, Secret = "s3cret", Other = "o" });
            db.GetGeneratedCollection<HidesSecret>("g").Insert(new HidesSecret { Id = 1, Secret = "s3cret", Other = "o" });
            Console.WriteLine(Raw(db, "r") + " | " + Raw(db, "g"));
            Assert.IsFalse(db.GetCollection("r").FindById(1).ContainsKey("Secret"), "reflection control");
            Assert.IsFalse(db.GetCollection("g").FindById(1).ContainsKey("Secret"));
        }

        [TestMethod]
        public void F5_BsonFieldIdGetsAutoId()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var r = db.GetCollection<FieldId>("r"); r.Insert(new FieldId()); r.Insert(new FieldId());
            Console.WriteLine("reflection " + Raw(db, "r"));
            var x = db.GetGeneratedCollection<FieldId>("x", BsonAutoId.Int32);
            Console.WriteLine("explicit auto id: " + Catch(() => x.Insert(new FieldId())) + " stored " + Raw(db, "x"));
            var g = db.GetGeneratedCollection<FieldId>("g"); g.Insert(new FieldId()); g.Insert(new FieldId());
            Assert.AreEqual(Raw(db, "r"), Raw(db, "g"));
        }

        [TestMethod]
        public void F6_OutOfRangeNumbersAreRefused()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var failures = new List<string>();
            foreach (var (f, v, get) in new (string, BsonValue, Func<Narrow, object>)[] { ("Level", 300, n => n.Level), ("S", 70000, n => n.S), ("U", -1, n => n.U), ("E", 300, n => n.E) })
            {
                db.GetCollection("c").Upsert(new BsonDocument { ["_id"] = 1, [f] = v });
                Assert.IsNotNull(Catch(() => db.GetCollection<Narrow>("c").FindById(1)), "reflection control " + f);
                object? read = null;
                if (Catch(() => read = get(db.GetGeneratedCollection<Narrow>("c").FindById(1))) == null) failures.Add($"{f}={v} read as {read}");
            }
            Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
        }

        [TestMethod]
        public void F7_CallersQueryIsNotChanged()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var c = db.GetGeneratedCollection<Item>("c");
            c.Insert(Enumerable.Range(1, 5).Select(i => new Item { Id = i }));
            var q = Query.All();
            c.FindOne(q);
            Assert.AreEqual(5, c.Find(q).Count());
        }

        [TestMethod]
        public void F8_DictionaryKeysThatDifferInCaseAreRefused()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var bag = new Bag { Id = 1, Data = { ["id"] = 1, ["ID"] = 2 } };
            Assert.IsNotNull(Catch(() => db.GetCollection<Bag>("r").Insert(bag)), "reflection control");
            Assert.IsNotNull(Catch(() => db.GetGeneratedCollection<Bag>("g").Insert(bag)), Raw(db, "g"));
        }

        [TestMethod]
        public void F9_DocumentLinqHonoursRegisteredConverter()
        {
            var m = new BsonMapper();
            m.RegisterType<Guid>(v => v.ToString("N"), v => Guid.Parse(v.AsString));
            using var db = new LiteDatabase(new MemoryStream(), m);
            var id = Guid.NewGuid();
            var c = db.GetCollection("c");
            c.Insert(new BsonDocument { ["_id"] = 1, ["Key"] = m.Serialize(id) });
            Assert.AreEqual(1, c.Count(x => x["Key"].AsGuid == id));
        }

        [TestMethod]
        public void F10_IgnoredIdSelectsTheSameIdAsReflection()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            db.GetCollection<Account>("r").Insert(new Account { AccountId = 7 });
            db.GetGeneratedCollection<Account>("g").Insert(new Account { AccountId = 7 });
            Assert.AreEqual(db.GetCollection("r").FindAll().First()["_id"].Type, db.GetCollection("g").FindAll().First()["_id"].Type);
        }

        [TestMethod]
        public void F11_UnnamedIndexWithNonAsciiMember()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            Assert.IsNull(Catch(() => db.GetCollection<Uni>("r").EnsureIndex(x => x.名前)), "reflection control");
            Assert.IsNull(Catch(() => db.GetGeneratedCollection<Uni>("g").EnsureIndex(x => x.名前)));
        }

        [TestMethod]
        public void F11_UnnamedIndexReusesAnExistingOne()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            var c = db.GetGeneratedCollection<Uni>("g");
            c.EnsureIndex("ix_mail", x => x.Email);
            Assert.IsFalse(c.EnsureIndex(x => x.Email));
        }

        [TestMethod]
        public void Low_GetterOnlyOverrideKeepsTheField()
        {
            using var db = new LiteDatabase(new MemoryStream(), M());
            db.GetGeneratedCollection<VDerived>("g").Insert(new VDerived { Id = 1, Name = "abc" });
            Assert.IsTrue(db.GetCollection("g").FindById(1).ContainsKey("Name"));
        }

        // A model must either get an LDBSG diagnostic or generate code that compiles without warnings.
        [DataTestMethod]
        [DataRow("control", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} }", false)]
        [DataRow("required", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} public required string Name {get;set;} }", false)]
        [DataRow("file", "User.cs", "[LiteDB.BsonSourceGenerated] file sealed class R { public int Id {get;set;} }", false)]
        [DataRow("hidden-computed", "User.cs", "public class B { public string Name {get;set;} = \"\"; } [LiteDB.BsonSourceGenerated] public sealed class R : B { public int Id {get;set;} public new string Name => \"x\"; }", false)]
        [DataRow("hidden-field", "User.cs", "public class B { public string Name {get;set;} = \"\"; } [LiteDB.BsonSourceGenerated] public sealed class R : B { public int Id {get;set;} public new int Name; }", false)]
        [DataRow("obsolete", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} [System.Obsolete(\"old\")] public string Name {get;set;} = \"\"; }", false)]
        [DataRow("obsolete-error", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} [System.Obsolete(\"old\", true)] public string Name {get;set;} = \"\"; }", false)]
        [DataRow("dictionary-object", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} public System.Collections.Generic.Dictionary<string, object> D {get;set;} = new(); }", false)]
        [DataRow("list-nullable-string", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} public System.Collections.Generic.List<string?> L {get;set;} = new(); }", false)]
        [DataRow("bsonctor", "User.cs", "[LiteDB.BsonSourceGenerated] public sealed class R { public R(){} [LiteDB.BsonCtor] public R(int id){Id=id;} public int Id {get;set;} }", true)]
        [DataRow("unsealed", "User.cs", "[LiteDB.BsonSourceGenerated] public class R { public int Id {get;set;} }", true)]
        [DataRow("unsealed-g-cs", "User.g.cs", "[LiteDB.BsonSourceGenerated] public class R { public int Id {get;set;} }", true)]
        public void Low_GeneratorShapes(string name, string file, string source, bool diagnosticRequired)
        {
            var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).Append(MetadataReference.CreateFromFile(typeof(BsonMapper).Assembly.Location));
            var input = CSharpCompilation.Create("X" , new[] { CSharpSyntaxTree.ParseText(source, path: file) }, refs,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            var own = input.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
            Assert.AreEqual(0, own.Length, "input: " + string.Join("\n", own.Select(d => d.ToString())));
            var ldb = input.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new BsonSourceGenerationAnalyzer())).GetAnalyzerDiagnosticsAsync().Result;
            if (ldb.Length > 0) return;
            Assert.IsFalse(diagnosticRequired, name + ": no LDBSG diagnostic");
            CSharpGeneratorDriver.Create(new BsonSourceGenerator().AsSourceGenerator()).RunGeneratorsAndUpdateCompilation(input, out var output, out _);
            Assert.AreEqual("", string.Join("\n", output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).Select(d => d.Severity + " " + d.Id + " " + d.GetMessage())));
        }
    }
}
