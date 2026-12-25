using System;
using System.IO;
using System.Linq;
using LiteDB.Generated;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace LiteDB.AotTests;

public class ReviewIdBase
{
    public int ReviewIdDerivedId { get; set; }
    public string Name { get; set; } = "";
}
[BsonSourceGenerated]
public sealed class ReviewIdDerived : ReviewIdBase { }

[BsonSourceGenerated]
public sealed class ReviewCtorModel
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    [BsonIgnore] public bool UsedBsonCtor { get; set; }
    public ReviewCtorModel() { }
    [BsonCtor] public ReviewCtorModel(string name) { Name = name; UsedBsonCtor = true; }
}
[BsonSourceGenerated]
public sealed class ReviewByteModel
{
    public int Id { get; set; }
    public byte Value { get; set; }
}
[BsonSourceGenerated]
public sealed class ReviewStringIdModel
{
    public string? Id { get; set; }
    public string Name { get; set; } = "hello";
}
[TestClass]
public class Review3184ParityTests
{
    [TestMethod]
    public void Review3184_StringIdFailureCommits()
    {
        var mapper = new BsonMapper(); LiteDbGeneratedMappings.Register(mapper);
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        Exception? ordinaryError = null, generatedError = null;
        try { db.GetCollection<ReviewStringIdModel>("ordinary").Insert(new ReviewStringIdModel()); } catch(Exception e) { ordinaryError = e; }
        try { db.GetGeneratedCollection<ReviewStringIdModel>("generated").Insert(new ReviewStringIdModel()); } catch(Exception e) { generatedError = e; }
        Assert.IsNotNull(ordinaryError); Assert.IsNotNull(generatedError);
        Console.WriteLine("ordinary " + ordinaryError.GetType() + "; generated " + generatedError.GetType());
        Console.WriteLine("ordinary count " + db.GetCollection("ordinary").Count() + "; generated count " + db.GetCollection("generated").Count());
        Assert.AreEqual(0, db.GetCollection("generated").Count(), "failed insert must not commit");
    }
    [TestMethod]
    public void Review3184_StringIdFailurePersistsAfterReopen()
    {
        var path = Path.Combine(Path.GetTempPath(), "review3184-" + Guid.NewGuid().ToString("N") + ".db");
        int insertCount, upsertCount;
        try
        {
            var mapper = new BsonMapper(); LiteDbGeneratedMappings.Register(mapper);
            using (var db = new LiteDatabase("filename=" + path + ";connection=direct", mapper))
            {
                try { db.GetGeneratedCollection<ReviewStringIdModel>("insert").Insert(new ReviewStringIdModel()); } catch(InvalidCastException) { }
                try { db.GetGeneratedCollection<ReviewStringIdModel>("upsert").Upsert(new ReviewStringIdModel()); } catch(InvalidCastException) { }
            }
            using (var reopened = new LiteDatabase("filename=" + path + ";connection=direct"))
            {
                insertCount = reopened.GetCollection("insert").Count();
                upsertCount = reopened.GetCollection("upsert").Count();
                Console.WriteLine("Reopened failed-insert count " + insertCount + "; failed-upsert count " + upsertCount);
            }
            Assert.AreEqual(0, insertCount + upsertCount, "failed writes must not survive reopen");
        }
        finally { File.Delete(path); }
    }
    [TestMethod]
    public void Review3184_InheritedId()
    {
        var mapper = new BsonMapper(); LiteDbGeneratedMappings.Register(mapper);
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        var ordinary = db.GetCollection<ReviewIdDerived>("ordinary");
        var generated = db.GetGeneratedCollection<ReviewIdDerived>("generated");
        var a = new ReviewIdDerived { ReviewIdDerivedId = 42, Name = "a" };
        var b = new ReviewIdDerived { ReviewIdDerivedId = 42, Name = "a" };
        var expected = ordinary.Insert(a); var actual = generated.Insert(b);
        Assert.AreEqual(expected, actual, "ordinary and generated IDs must match");
    }
    [TestMethod]
    public void Review3184_BsonCtor()
    {
        var mapper = new BsonMapper(); LiteDbGeneratedMappings.Register(mapper);
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        db.GetCollection("data").Insert(new BsonDocument { ["_id"] = 1, ["Name"] = "hello" });
        var ordinary = db.GetCollection<ReviewCtorModel>("data").FindById(1);
        var generated = db.GetGeneratedCollection<ReviewCtorModel>("data").FindById(1);
        Assert.IsTrue(ordinary.UsedBsonCtor);
        Assert.AreEqual(ordinary.UsedBsonCtor, generated.UsedBsonCtor);
    }
    [TestMethod]
    public void Review3184_ByteOverflow()
    {
        var mapper = new BsonMapper(); LiteDbGeneratedMappings.Register(mapper);
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        db.GetCollection("data").Insert(new BsonDocument { ["_id"] = 1, ["Value"] = 300 });
        Exception? expected = null;
        try { db.GetCollection<ReviewByteModel>("data").FindById(1); } catch(Exception e) { expected = e; }
        Assert.IsNotNull(expected);
        Console.WriteLine("ordinary: " + expected);
        var generated = db.GetGeneratedCollection<ReviewByteModel>("data").FindById(1);
        Console.WriteLine("generated byte: " + generated.Value);
        Assert.Fail("Generated mapping silently accepted out-of-range byte: " + generated.Value);
    }
}
