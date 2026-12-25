using LiteDB;
void T(string n, Func<object> f){ try{ Console.WriteLine(n+" => "+f()); }catch(Exception e){ Console.WriteLine(n+" => "+e.GetType().Name+": "+e.Message.Split('\n')[0]); } }
LiteDatabase Two(){ var d=new LiteDatabase(":memory:"); var c=d.GetCollection<Doc>("c"); c.Insert(new Doc{Id=1,Created=DateTime.Now.AddDays(-100)}); c.Insert(new Doc{Id=2,Created=DateTime.Now.AddDays(-1)}); return d; }
using(var d=Two()){ var c=d.GetCollection<Doc>("c");
 T("1 TotalDays>30",()=>string.Join(",",c.Find(x=>(DateTime.Now-x.Created).TotalDays>30).Select(x=>x.Id)));
 T("1 TotalDays<30",()=>string.Join(",",c.Find(x=>(DateTime.Now-x.Created).TotalDays<30).Select(x=>x.Id)));
 T("1 Subtract",()=>string.Join(",",c.Find(x=>DateTime.Now.Subtract(x.Created).TotalDays<30).Select(x=>x.Id)));
 T("1 expr",()=>new BsonMapper().GetExpression<Doc,bool>(x=>(DateTime.Now-x.Created).TotalDays<30).Source);
 T("1 DeleteMany",()=>c.DeleteMany(x=>(DateTime.Now-x.Created).TotalDays<30)+" deleted, left "+c.Count()); }
using(var d=new LiteDatabase(":memory:")){ var c=d.GetCollection<Doc>("c"); c.EnsureIndex(x=>x.End); 
 for(int i=1;i<=5;i++) c.Insert(new Doc{Id=i,End=DateTime.Now.AddDays(100-i)});
 T("2 plan",()=>c.Query().Where(x=>x.End>DateTime.Now).GetPlan()["index"].ToString());
 T("2 FindOne",()=>c.FindOne(x=>x.End>DateTime.Now).Id);
 T("2 plan const",()=>c.Query().Where(x=>x.End>=new DateTime(2020,1,1)).GetPlan()["index"].ToString());
 var now=DateTime.Now; T("2 captured",()=>c.Query().Where(x=>x.End>now).GetPlan()["index"].ToString()); 
 T("2 captured.AddDays",()=>c.Query().Where(x=>x.End>now.AddDays(-7)).GetPlan()["index"].ToString()); }
using(var d=Two()){ var q=Query.All("_id",Query.Descending); q.Where.Add(Query.EQ("A",1)); q.Limit=5;
 T("3 sql",()=>q.ToSQL("c")); T("3 run",()=>{using var r=d.Execute(q.ToSQL("c")); return r.ToList().Count;}); }
T("4 multi",()=>{ var r=new JsonReader(new StringReader("{a:1}\n{a:2}\n{a:3}")); int n=0; while(!r.Deserialize().IsNull) n++; return n; });
T("4 trailing",()=>JsonSerializer.Deserialize("{a:1};").ToString());
T("6 empty part",()=>{ var cs=new ConnectionString("filename=a.db;;connection=shared"); return cs.Filename+" "+cs.Connection; });
T("6 leading ;",()=>new ConnectionString(";filename=a.db").Filename);
T("6 trailing ;;",()=>new ConnectionString("filename=a.db;;").Filename);
T("6 trailing ; ",()=>new ConnectionString("filename=a.db; ").Filename);
public class Doc{ public int Id{get;set;} public DateTime Created{get;set;} public DateTime? End{get;set;} public int A{get;set;}=1; }
