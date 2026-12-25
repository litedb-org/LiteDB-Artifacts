using System;
using System.IO;
using LiteDB.Generated;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace LiteDB.AotTests;
[TestClass]
public class Review3184ConverterTests
{
    [TestMethod]
    public void Review3184_DocumentQueryHonorsRegisteredGuidConverter()
    {
        var mapper = new BsonMapper();
        mapper.RegisterType<Guid>(value => value.ToString("N"), value => Guid.Parse(value.AsString));
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        var needle = Guid.Parse("d36b6564-6862-4549-a540-40b530a19aa1");
        var col = db.GetCollection("data");
        col.Insert(new BsonDocument { ["_id"] = 1, ["Key"] = mapper.Serialize(needle) });
        Assert.AreEqual(1, col.Count("Key = @0", mapper.Serialize(needle)));
        Assert.AreEqual(1, col.Count(doc => doc["Key"].AsGuid == needle));
    }
}
