using System;
using System.IO;
using LiteDB;
class Program
{
    static void Main()
    {
        using var db = new LiteDatabase(new MemoryStream());
        var col = db.GetCollection("items");
        ulong value = 1UL << 63;
        col.Insert(new BsonDocument { ["_id"] = 1, ["n"] = value });
        col.Insert(new BsonDocument { ["_id"] = 2, ["n"] = (double)value });
        Console.WriteLine(typeof(LiteDatabase).Assembly.FullName);
        Console.WriteLine($"implicit value: {col.FindById(1)["n"].AsDouble:R}");
        Console.WriteLine($"n > 0 count: {col.Count(Query.GT("n", 0))}; explicit double positive: {col.FindById(2)["n"].AsDouble > 0}");
    }
}
