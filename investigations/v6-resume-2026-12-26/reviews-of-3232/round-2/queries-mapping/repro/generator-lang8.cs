using System; using LiteDB;
class P{static void Main(){using var db=new LiteDatabase(":memory:"); Console.WriteLine("built");}}
[BsonSourceGenerated] public sealed class M{public int Id{get;set;} public string Name{get;set;}="";}
