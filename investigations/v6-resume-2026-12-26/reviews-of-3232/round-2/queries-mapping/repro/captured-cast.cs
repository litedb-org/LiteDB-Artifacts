using LiteDB;using System.Linq.Expressions;
string R(Func<object> f){try{return Convert.ToString(f());}catch(LiteException e){return "L"+e.ErrorCode+" "+e.Message;}catch(Exception e){return e.GetType().Name+" "+e.Message.Split('\n')[0];}}
var start=new DateTime(2024,1,1);var now=start.AddDays(10).AddHours(18);var span=now-start;double ratio=3.7;int pct=150;long big=5_000_000_003;
void T(string n,Expression<Func<P,bool>> e,int[] days){using var db=new LiteDatabase(":memory:");var c=db.GetCollection<P>("p");var L=days.Select((d,i)=>new P{Id=i+1,Day=d,B=(byte)d}).ToList();c.InsertBulk(L);
 var keep=string.Join(",",L.Where(x=>!e.Compile()(x)).Select(x=>x.Day));Console.WriteLine($"{n}: expr {R(()=>BsonMapper.Global.GetExpression(e).Source)} | C# deletes {L.Count(e.Compile())} | DeleteMany {R(()=>c.DeleteMany(e))} | left {string.Join(",",c.FindAll().Select(x=>x.Day))} (C# leaves {keep})");}
var dd=new[]{8,9,10,11,12};
T("Day < (int)span.TotalDays",x=>x.Day<(int)span.TotalDays,dd);
T("Day <= (int)span.TotalDays",x=>x.Day<=(int)span.TotalDays,dd);
T("Day == (int)(big/1)",x=>x.Day==unchecked((int)big),new[]{705032707,1});
T("Day > (byte)300",x=>x.Day>(byte)(pct*2),new[]{40,50,400});
T("Day < (long)ratio",x=>x.Day<(long)ratio,new[]{2,3,4});
var cutoff=(int)span.TotalDays;T("Day <= variable",x=>x.Day<=cutoff,dd);
// L3
using(var db=new LiteDatabase(new MemoryStream(),new BsonMapper())){var fs=db.FileStorage;fs.Upload("a","a.txt",new MemoryStream(new byte[3]));db.Mapper.Entity<LiteFileInfo<string>>().Field(x=>x.Filename,"fn");fs.Upload("b","b.txt",new MemoryStream(new byte[3]));Console.WriteLine("L3 "+R(()=>fs.Find(x=>x.Filename=="b.txt").Count())+" "+string.Join("",db.GetCollection("_files").FindAll()));}
// reader strict
Console.WriteLine("reader "+R(()=>{var r=new JsonReader(new StringReader("{a:\"it\\'s\"}\n{a:2}"));return r.Deserialize()+" "+r.Deserialize();})+" | textreader "+R(()=>JsonSerializer.Deserialize(new StringReader("{a:\"C:\\data\"}")))+" | array "+R(()=>JsonSerializer.DeserializeArray("[\"\\d\"]").First()));
object[] owners = { new Person { Name = "Ada" } };using(var db=new LiteDatabase(":memory:")){var col=db.GetCollection("x");col.Insert(new BsonDocument{["owner"]=new BsonDocument{["Name"]="Ada"}});var docs = owners.Cast<Person>().Select(p => new BsonDocument { ["Name"] = p.Name }).ToArray();
Console.WriteLine("AOT sample "+R(()=>col.Find(x => owners.Contains(x["owner"])).Count())+" | "+R(()=>col.Find(x => docs.Contains(x["owner"])).Count()));}
public class Person{public string Name{get;set;}}
public class P{public int Id{get;set;}public int Day{get;set;}public byte B{get;set;}}
