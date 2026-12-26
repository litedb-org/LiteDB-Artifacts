using LiteDB; using LiteDB.Generated; using System.Diagnostics;
#pragma warning disable CS8600,CS8602,CS8603
static BsonMapper M(){ var m=new BsonMapper(); LiteDbGeneratedMappings.Register(m); return m; }
static string Try(Func<object?> f){ try{ return f()?.ToString()??"null"; } catch(Exception e){ while(e.InnerException!=null)e=e.InnerException; return "THROWS "+e.GetType().Name+": "+e.Message.Split('\n')[0]; } }
if (args.Length>0 && args[0]=="w"){ // writer: path connType count tag
  int ok=0, bad=0; string first="";
  for(int i=0;i<int.Parse(args[3]);i++){ try{ using var db=new LiteDatabase($"Filename={args[1]};Connection={args[2]}",M()); db.GetGeneratedCollection<Rec>("c").Insert(new Rec{Name=args[4]+i}); ok++; }catch(Exception e){ bad++; if(first=="") first=e.GetType().Name+": "+e.Message.Split('\n')[0]; } }
  Console.WriteLine($"{ok} {bad} {first}"); return 0; }
if (args.Length>0 && args[0]=="shared"){
  var path=args[1]; File.Delete(path); File.Delete(path.Replace(".db","-log.db")); int n=int.Parse(args[2]);
  using(var db=new LiteDatabase(path,M())) db.GetCollection("c").EnsureIndex("Name");
  var ps=Enumerable.Range(0,4).Select(k=>Process.Start(new ProcessStartInfo(Environment.ProcessPath!,["w",path,"shared",n.ToString(),"p"+k+"_"]){RedirectStandardOutput=true})!).ToArray();
  int acked=0; foreach(var p in ps){ var o=p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); Console.WriteLine("  writer ok/failed: "+o+" exit "+p.ExitCode); if(int.TryParse(o.Split(' ')[0],out var a)) acked+=a; }
  Console.WriteLine($"  acknowledged inserts: {acked}, found after reopen: {Try(()=>{ using var db=new LiteDatabase(path,M()); return db.GetCollection("c").FindAll().Count(); })}"); return 0; }
Console.WriteLine("dynamic code: "+System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported);
using (var db=new LiteDatabase(new MemoryStream(),M())){
  var c=db.GetGeneratedCollection<Child>("k"); c.Insert(new Child{Id=1,BaseName="a",Own="o",Score=5});
  Console.WriteLine("Where own: "+Try(()=>c.Count(x=>x.Own=="o")));
  Console.WriteLine("Where inherited: "+Try(()=>c.Count(x=>x.BaseName=="a")));
  Console.WriteLine("Where inherited score: "+Try(()=>c.Count(x=>x.Score>1)));
  Console.WriteLine("Where inherited id: "+Try(()=>c.Count(x=>x.Id==1)));
  Console.WriteLine("EnsureIndex inherited: "+Try(()=>c.EnsureIndex(x=>x.BaseName)));
  int cap=5; var hold=new Holder{V=5};
  Console.WriteLine("captured: "+Try(()=>c.Count(x=>x.Score==cap && x.Score==hold.V)));
  Console.WriteLine("Contains: "+Try(()=>c.Count(x=>new[]{1,5}.Contains(x.Score)))+" / "+Try(()=>{var l=new List<int>{1,5}; return c.Count(x=>l.Contains(x.Score));}));
  Console.WriteLine("StartsWith/Upper: "+Try(()=>c.Count(x=>x.Own.ToUpper().StartsWith("O"))));
  Console.WriteLine("UpdateMany: "+Try(()=>c.UpdateMany(x=>new Child{Own=x.Own+"z"},x=>x.Id==1)));
}
using (var db=new LiteDatabase(new MemoryStream(),M())){
  db.GetCollection("t").Insert(new BsonDocument{["_id"]=1,["a"]=2,["n"]="Bob",["items"]=new BsonArray{1,2,3},["d"]=new BsonDocument{["x"]=1}});
  foreach(var q in new[]{"SELECT $ FROM t","SELECT UPPER(n) AS u FROM t","SELECT COUNT(*) AS c FROM t","SELECT SUM(*.a) AS s FROM t","SELECT MAP(items[*] => @ + 1) AS m FROM t","SELECT FILTER(items[*] => @ > 1) AS m FROM t","SELECT items[@ > 1] AS m FROM t","SELECT SORT(items[*] => @, -1) AS m FROM t","SELECT $ FROM t WHERE items[*] ANY = 2","SELECT $ FROM t WHERE items[*] ALL > 0","SELECT $ FROM t WHERE a BETWEEN 1 AND 3","SELECT $ FROM t WHERE a IN [1,2]","SELECT $ FROM t WHERE n LIKE 'B%'","SELECT {a, z: a*2, l:[1,a]} AS j FROM t","SELECT IIF(a>1,'y','n') AS i FROM t","SELECT DATE() AS i FROM t","SELECT @key AS k, COUNT(*) AS c FROM t GROUP BY a","SELECT CONCAT([1],[2]) AS x FROM t","SELECT d.x + a % 2 - 1 AS x FROM t","UPDATE t SET a = a + 1 WHERE _id = 1","SELECT $ FROM $dump","DELETE t WHERE a = 3"}) Console.WriteLine($"SQL {q}: "+Try(()=>{ using var r=db.Execute(q); int k=0; string s=""; while(r.Read()){k++; s=r.Current.ToString();} return k+" "+(s.Length>90?s[..90]:s); }));
}
#if RISKY
var m2=new BsonMapper();
Console.WriteLine("mapper.Entity<Plain>: "+Try(()=>{ m2.Entity<Plain>().Field(x=>x.Title,"t"); return "ok"; }));
Console.WriteLine("mapper.GetExpression<Plain>: "+Try(()=>m2.GetExpression<Plain,bool>(x=>x.Title=="a")));
#endif
return 0;
[BsonSourceGenerated] public sealed class Rec{public ObjectId? Id{get;set;} public string Name{get;set;}="";}
public class Parent{public int Id{get;set;} public string BaseName{get;set;}=""; public int Score{get;set;}}
[BsonSourceGenerated] public sealed class Child:Parent{public string Own{get;set;}="";}
public class Holder{public int V;}
public class Plain{public int Id{get;set;} public string Title{get;set;}="";}
