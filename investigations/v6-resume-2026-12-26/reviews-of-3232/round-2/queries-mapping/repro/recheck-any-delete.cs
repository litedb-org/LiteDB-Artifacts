using LiteDB; using var db=new LiteDatabase(":memory:"); var c=db.GetCollection<R>("r"); for(int i=1;i<=5;i++) c.Insert(new R{Id=i,At=new DateTime(2024,3,9+i)});
var utcValue=new DateTime(2024,3,12,5,0,0,DateTimeKind.Utc); Console.WriteLine("guide's form for the old rows: "+string.Join(",",c.Find(x=>x.At>=DateTime.SpecifyKind(utcValue.Date,DateTimeKind.Local)).Select(x=>x.Id)));
var n=0; Console.WriteLine("Any over captured array, DeleteMany(not any): "+c.DeleteMany(x=>!new[]{utcValue.Date}.Any(z=>z==x.At.Date)));
public class R{public int Id{get;set;} public DateTime At{get;set;}}
