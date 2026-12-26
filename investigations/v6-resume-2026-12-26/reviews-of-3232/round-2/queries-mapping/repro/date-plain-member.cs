using LiteDB; using var db=new LiteDatabase(":memory:"); var c=db.GetCollection<R>("r"); for(int i=1;i<=5;i++) c.Insert(new R{Id=i,At=new DateTime(2024,3,9+i,0,0,0,DateTimeKind.Local)});
var utc=new DateTime(2024,3,12,5,0,0,DateTimeKind.Utc); Console.WriteLine(TimeZoneInfo.Local.Id+" At >= utc.Date: "+string.Join(",",c.Find(x=>x.At>=utc.Date).Select(x=>x.Id)));
public class R{public int Id{get;set;} public DateTime At{get;set;}}
