using LiteDB; using LiteDB.Engine; using System; using System.Linq; using System.IO; using System.Collections.Generic; using System.Threading;
typeof(LiteDatabase).Assembly.GetType("LiteDB.LiteDBPragmas")?.GetMethod("I_AM_AWARE_MY_DATABASE_BREAKS_WHEN_I_USE_THIS")?.Invoke(null,null);
var path=Path.Combine("/tmp/k4/tmp",Guid.NewGuid()+".db");
EngineSettings S(string m)=>new EngineSettings{Filename=path,ReadTransform=(c,v)=>{ if(v is BsonDocument d&&d.ContainsKey("by")){var n=new BsonDocument(d.ToDictionary(x=>x.Key,x=>x.Value));n["by"]=d["by"].AsString+" "+m+":"+c;return n;}return v;}};
using var host=new CoordinatedEngine(S("host")); using var client=new CoordinatedEngine(S("client"));
using var h=new LiteDatabase(host,disposeOnClose:false); using var db=new LiteDatabase(client,disposeOnClose:false);
h.GetCollection("docs").Insert(new BsonDocument{["_id"]=1,["by"]="n"});
void Q(ILiteDatabase d,string t,string s){ try{ using var r=d.Execute(s); var l=new List<string>{"before="+(r.HasValues?r.Current?.ToString():"-")}; while(r.Read()) l.Add(r.Current.ToString()); Console.WriteLine($"{t,-10} {s} [{r.Collection}] => {string.Join(" | ",l)}"); }catch(Exception e){Console.WriteLine($"{t} {s} => {e.GetType().Name} {e.Message}");} }
string[] sql={"SELECT $ FROM docs","SELECT $ FROM docs FOR UPDATE","SELECT $ FROM $query('SELECT $ FROM docs')","SELECT $ FROM $query('SELECT $ FROM docs') FOR UPDATE","EXPLAIN SELECT $ FROM docs","SELECT $ FROM missing","SELECT COUNT(*) FROM missing","SELECT $ FROM $dump LIMIT 1","SELECT $ INTO c2 FROM docs","SELECT _id FROM $cols"};
foreach(var s in sql) if(!s.Contains("dump")) Q(db,"client",s);
db.BeginTrans(); foreach(var s in sql) if(!s.Contains("INTO")&&!s.Contains("dump")) Q(db,"client-tx",s); db.Commit();
Q(h,"host","SELECT $ FROM c2");
// chunks
var big=db.GetCollection<E>("big"); big.Insert(Enumerable.Range(1,30).Select(i=>new E{Id=i,Data=new string('x',1_000_000)}));
db.BeginTrans(); var got=big.Query().OrderBy(x=>x.Id).Select(x=>x.Data).ToList(); db.Commit(); Console.WriteLine("chunks "+got.Count+" "+got.All(x=>x?.Length==1_000_000));
// grant blocked: host busy in a long write from another thread
using var go=new ManualResetEventSlim(); using var end=new ManualResetEventSlim();
IEnumerable<BsonDocument> slow(){ yield return new BsonDocument{["_id"]=5}; go.Set(); end.Wait(3000); }
class E{public int Id{get;set;} public string Data{get;set;}}
