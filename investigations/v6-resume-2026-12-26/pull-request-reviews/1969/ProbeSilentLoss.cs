using LiteDB; using LiteDB.Engine; using System; using System.IO; using System.Linq; using System.Collections.Generic;
class Short:MemoryStream{ int max; public Short(byte[] b,int m):base(b){max=m;} public override int Read(byte[] b,int o,int c)=>base.Read(b,o,Math.Min(c,max)); }
static class P{
 static void Main(string[] a){ var v4=File.ReadAllBytes(a[0]);
  Dictionary<int,string> R(Stream src){ var d=new MemoryStream(); if(!LiteEngine.Upgrade(src,d)) throw new Exception("false"); d.Position=0; using var db=new LiteDatabase(d); return db.GetCollection("docs").FindAll().ToDictionary(x=>x["_id"].AsInt32,x=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(BsonSerializer.Serialize(x)))); }
  var good=R(new MemoryStream(v4));
  void Run(string n,IEnumerable<(int k,Func<Stream> s)> cases){ int ok=0,thr=0; var silent=new List<string>(); foreach(var (k,s) in cases){ try{ var r=R(s()); int miss=good.Keys.Count(x=>!r.ContainsKey(x)), wrong=good.Count(x=>r.TryGetValue(x.Key,out var h)&&h!=x.Value); if(miss+wrong==0&&r.Count==good.Count) ok++; else silent.Add($"{k}: missing {miss} wrong {wrong}"); }catch{thr++;} } Console.WriteLine($"{n}: correct={ok} threw={thr} returnedTrueWithWrongData={silent.Count}  {string.Join(" | ",silent.Take(3).Concat(silent.TakeLast(2)))}"); }
  Run("short reads, max 3000..4095 bytes",Enumerable.Range(0,55).Select(i=>3000+i*20+(i==54?15:0)).Select(m=>(m,(Func<Stream>)(()=>new Short(v4,m)))));
  int pages=v4.Length/4096; Run("source truncated to N pages of "+pages,Enumerable.Range(1,54).Select(i=>i*pages/55+1).Select(p=>(p,(Func<Stream>)(()=>new MemoryStream(v4.Take(p*4096).ToArray())))));
  var s2=new MemoryStream(); s2.Write(v4); s2.Position=0; try{ new LiteEngine(new EngineSettings{DataStream=s2,Upgrade=true}); }catch(Exception e){Console.WriteLine(e.Message);} var after=s2.ToArray(); Console.WriteLine($"v4 stream after failed open: length {v4.Length}->{after.Length}, first diffs at {string.Join(",",Enumerable.Range(0,Math.Min(after.Length,v4.Length)).Where(i=>after[i]!=v4[i]).Take(5))} total {Enumerable.Range(0,Math.Min(after.Length,v4.Length)).Count(i=>after[i]!=v4[i])}");
 }}
