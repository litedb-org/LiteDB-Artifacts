using LiteDB;
var doc=new BsonDocument{["x"]=5};
Console.WriteLine(doc["x"] % 2);
