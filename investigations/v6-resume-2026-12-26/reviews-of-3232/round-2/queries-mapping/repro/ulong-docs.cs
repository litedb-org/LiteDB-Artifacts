using LiteDB; var f="/tmp/ul.db"; ulong id=175928847299117063UL;
#if V5
File.Delete(f); File.Delete("/tmp/ul-log.db");
#endif
using var db=new LiteDatabase(f); var c=db.GetCollection("u");
#if V5
c.Insert(new BsonDocument{["_id"]=1,["user"]=id});
#endif
Console.WriteLine($"EQ(id) {c.Count(Query.EQ("user",id))}  EQ((double)id) {c.Count(Query.EQ("user",(double)id))}  \"user=@0\",id {c.Count("user = @0",id)}  lambda (double)id {c.Count(x=>x["user"]==(double)id)}"); var d=(double)id; Console.WriteLine("lambda variable "+c.Count(x=>x["user"]==d));
