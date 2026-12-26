using LiteDB; using LiteDB.Engine; using System.Diagnostics; using System.Text;
static class H {
 public const string Canary="PLAINCANARY-";
 public static string Err(Exception e){ while(e is AggregateException a&&a.InnerExceptions.Count==1) e=a.InnerExceptions[0]; return e.GetType().Name+(e is LiteException l?"("+l.ErrorCode+")":"")+": "+e.Message.Split('\n')[0]; }
 public static string T(Action a){ try{a();return "ok";}catch(Exception e){return Err(e);} }
 public static LiteDatabase Open(string f,string pw,bool ro=false,bool auto=false){ var cs=new ConnectionString{Filename=f,Password=pw,ReadOnly=ro,AutoRebuild=auto}; if(Environment.GetEnvironmentVariable("TPL") is string tp) cs.TransactionPageLimit=int.Parse(tp); if(Environment.GetEnvironmentVariable("SHARED")!=null) cs.Connection=ConnectionType.Shared; return new LiteDatabase(cs); }
 public static string Pad(int i){ var n=i%9==0?20000:i%4==0?3000:150; var sb=new StringBuilder(); while(sb.Length<n) sb.Append(Canary).Append(i).Append('/').Append(sb.Length).Append(' '); return sb.ToString(); }
 public static BsonDocument Doc(int i)=>new BsonDocument{["_id"]=i,["k"]=i%7,["pad"]=Pad(i)};
 public static void Txn(LiteDatabase db,int i){ var c=db.GetCollection("c"); if(!db.BeginTrans()) throw new Exception("no trans"); try{ if(i==1){c.EnsureIndex("k"); } c.Insert(Doc(i)); if(i>15) c.Delete(i-15); if(i>3) c.Update(new BsonDocument{["_id"]=i-1,["k"]=(i-1)%7,["pad"]=Pad(i-1),["u"]=1}); db.GetCollection("s").Upsert(new BsonDocument{["_id"]=1,["n"]=i}); db.Commit(); }catch{ try{db.Rollback();}catch{} throw; } }
 // returns n; throws on mismatch
 public static int Check(LiteDatabase db){ var s=db.GetCollection("s").FindById(1); var n=s==null?0:s["n"].AsInt32; var got=db.GetCollection("c").FindAll().ToDictionary(x=>x["_id"].AsInt32); var lo=Math.Max(1,n-14); if(n==0) lo=1;
  if(got.Count!=(n==0?0:n-lo+1)) throw new Exception($"MODEL n={n} count={got.Count} ids={string.Join(",",got.Keys)}");
  for(var i=lo;i<=n;i++){ if(!got.TryGetValue(i,out var d)||d["pad"].AsString!=Pad(i)||d["k"].AsInt32!=i%7) throw new Exception($"MODEL n={n} doc {i} wrong"); }
  if(n>0) for(var k=0;k<7;k++){ var a=db.GetCollection("c").Find(Query.EQ("k",k)).Select(x=>x["_id"].AsInt32).OrderBy(x=>x).ToArray(); var b=Enumerable.Range(lo,n-lo+1).Where(x=>x%7==k).ToArray(); if(!a.SequenceEqual(b)) throw new Exception($"MODEL index n={n} k={k}"); }
  return n; }
 public static void Ack(string dir,string s){ using var f=new FileStream(dir+"/ACK",FileMode.Append,FileAccess.Write,FileShare.ReadWrite,1); f.Write(Encoding.ASCII.GetBytes(s+"\n")); }
}
class Op{ public int K; public string P,Q; public long Off,Len; public byte[] D; }
class Img{ public Dictionary<string,byte[]> F=new();
 public void Do(Op o){ switch(o.K){ case 1:{ F.TryGetValue(o.P,out var b); b??=new byte[0]; if(b.Length<o.Off+o.D.Length) Array.Resize(ref b,(int)(o.Off+o.D.Length)); else b=(byte[])b.Clone(); Buffer.BlockCopy(o.D,0,b,(int)o.Off,o.D.Length); F[o.P]=b; break;}
  case 2:{ F.TryGetValue(o.P,out var b); b=(byte[])(b??new byte[0]).Clone(); Array.Resize(ref b,(int)o.Len); F[o.P]=b; break;}
  case 7:{ F.TryGetValue(o.P,out var b); b??=new byte[0]; if(o.Off+o.Len>b.Length){ Array.Resize(ref b,(int)(o.Off+o.Len)); F[o.P]=b;} break;}
  case 4: if(F.Remove(o.P,out var x)) F[o.Q]=x; break; case 8: if(F.TryGetValue(o.P,out var y)) F[o.Q]=y; break; case 5: F.Remove(o.P); break; case 6: F.TryAdd(o.P,new byte[0]); break; } }
 public Img Clone(){ var i=new Img(); foreach(var k in F) i.F[k.Key]=k.Value; return i; }
 public void Write(string dir){ if(Directory.Exists(dir)) Directory.Delete(dir,true); Directory.CreateDirectory(dir); foreach(var k in F) if(k.Key!="ACK") File.WriteAllBytes(dir+"/"+k.Key,k.Value); }
}
static class P {
 static List<Op> Load(string t){ var l=new List<Op>(); using var r=new BinaryReader(new BufferedStream(File.OpenRead(t),1<<20)); while(r.BaseStream.Position<r.BaseStream.Length){ var o=new Op{K=r.ReadInt32()}; var a=r.ReadInt32(); var b=r.ReadInt32(); r.ReadInt32(); o.Off=r.ReadInt64(); o.Len=r.ReadInt64(); var d=r.ReadInt64(); o.P=Path.GetFileName(Encoding.UTF8.GetString(r.ReadBytes(a))); o.Q=Path.GetFileName(Encoding.UTF8.GetString(r.ReadBytes(b))); if(o.K==1) o.D=r.ReadBytes((int)d); l.Add(o);} return l; }
 static int Work(string sc,string dir){ var f=dir+"/data.db"; string pw=sc.EndsWith("set")?null:"old"; var n=0; int N=int.Parse(Environment.GetEnvironmentVariable("N")??"24"); var tolerant=Environment.GetEnvironmentVariable("TOL")!=null;
  void Run(LiteDatabase db,int to){ while(n<to){ H.Txn(db,n+1); n++; H.Ack(dir,"T"+n);} }
  Action body=()=>{ H.Ack(dir,"T0"); using(var db=H.Open(f,pw)){ if(sc.StartsWith("commit")) db.CheckpointSize=20; Run(db,N/2); if(sc.StartsWith("commit")){ db.Checkpoint(); Run(db,N); }
    if(sc.StartsWith("rebuild")){ var o=new RebuildOptions(); var pn=pw; if(sc=="rebuild-change"||sc=="rebuild-set"){o.Password="new";pn="new";} if(sc=="rebuild-remove"){o.RemovePassword=true;pn=null;} H.Ack(dir,"RS"); db.Rebuild(o); H.Ack(dir,"RD"); pw=pn; Run(db,N);} } H.Ack(dir,"C"); using(var db=H.Open(f,pw)){ Run(db,N+3);} };
  if(sc=="mvcc") body=()=>{ var bn=0; using(var db=H.Open(f,pw)){ var st=db.GetCollection("s").FindById(1); n=bn=st==null?0:st["n"].AsInt32; if(n==0) H.Ack(dir,"T0"); if(db.CheckpointSize!=20) db.CheckpointSize=20; if(n==0) Run(db,3);
     for(var r=0;r<3;r++){ var go=new ManualResetEventSlim(); var stop=new ManualResetEventSlim(); var th=new Thread(()=>{ using var en=db.GetCollection("c").FindAll().GetEnumerator(); en.MoveNext(); go.Set(); stop.Wait(); while(en.MoveNext()); }); th.Start(); go.Wait(); Run(db,n+4); db.Checkpoint(); Run(db,n+3); stop.Set(); th.Join(); Run(db,n+1); if(r==1) db.Checkpoint(); } } H.Ack(dir,"C"); using(var db=H.Open(f,pw)) Run(db,n+1); };
  try{ body(); }catch(Exception e){ Console.WriteLine("work: "+H.Err(e)); H.Ack(dir,"E"); return 3; } return 0; }
 static void Expect(string[] acks,string sc,out int lo,out int hi,out string[] pws){ var t=acks.Where(a=>a[0]=='T').Select(a=>int.Parse(a[1..])).DefaultIfEmpty(0).Max(); lo=t; hi=t+1; string a0=sc.EndsWith("set")?null:"old", a1=sc=="rebuild-change"||sc=="rebuild-set"?"new":sc=="rebuild-remove"?null:a0; pws=acks.Contains("RD")?new[]{a1}:acks.Contains("RS")?new[]{a0,a1}.Distinct().ToArray():new[]{a0}; }
 // classification of an image dir
 static string Verify(string dir,int lo,int hi,string[] pws,out string cls){ var f=dir+"/data.db"; cls=null; string last=null;
  if(!File.Exists(f)&&lo==0&&Directory.GetFiles(dir).Length==0) return null;
  foreach(var guarded in new[]{false,true}){ if(guarded){ if(last==null||!last.Contains("(139)")) break; cls="guarded"; var mk=dir+"/data-rebuild.db"; // documented recovery: put original pair back
     var bk=dir+"/data-backup.db"; var bl=dir+"/data-log-backup.db"; var lg=dir+"/data-log.db"; if(File.Exists(bk)) File.Move(bk,f,true); if(File.Exists(bl)) File.Move(bl,lg,true); File.Delete(mk); }
   foreach(var pw in pws){ try{ int n; using(var db=H.Open(f,pw)){ n=H.Check(db); if(n<lo||n>hi) return $"LOST {(n<lo?"below":"above")} n={n} expected {lo}..{hi}"; H.Txn(db,n+1); H.Check(db);} using(var db=H.Open(f,pw)){ var m=H.Check(db); if(m!=n+1) return $"LOST2 n={m} expected {n+1}"; } cls??="ok"; return null; }catch(Exception e){ var s=H.Err(e); if(s.Contains("MODEL")) return s; if(pws.Length>1&&(s.Contains("(216)")||s.Contains("(217)"))) { last??=s; continue;} last=s; if(s.Contains("(139)")) break; } } }
  return last; }
 static bool Has(byte[] b)=>b!=null&&b.AsSpan().IndexOf("PLAINCANARY"u8)>=0;
 static int Main(string[] a){ switch(a[0]){
  case "work": return Work(a[1],a[2]);
  case "scan": { foreach(var g in Load(a[1]).Where(o=>o.K==1&&o.P!="ACK").GroupBy(o=>o.P)) Console.WriteLine($"{g.Key}: writes={g.Count()} bytes={g.Sum(o=>o.Len)} plaintext={g.Count(o=>Has(o.D))}"); return 0; }
  case "ops": { var i=0; foreach(var o in Load(a[1])) Console.WriteLine($"{i++} {"?,write,trunc,sync,rename,unlink,create,falloc,link".Split(',')[o.K]} {o.P} {o.Q} off={o.Off} len={o.Len}"+(o.P=="ACK"&&o.D!=null?" "+Encoding.ASCII.GetString(o.D).Trim():"")); return 0; }
  case "crash": { // crash trace scenario workdir mode seeds
   var ops=Load(a[1]); var sc=a[2]; var mode=a[4]; var seeds=mode=="kill"?1:int.Parse(a[5]); var res=new System.Collections.Concurrent.ConcurrentDictionary<string,(int c,string ex)>(); var step=int.Parse(Environment.GetEnvironmentVariable("STEP")??"1"); int done=0;
   var img=new Img(); if(Environment.GetEnvironmentVariable("BASE") is string bd) foreach(var x in Directory.GetFiles(bd)) img.F[Path.GetFileName(x)]=File.ReadAllBytes(x); var full=new List<Img>{img.Clone()}; var mutant=Environment.GetEnvironmentVariable("MUTANT")!=null; var blo=int.Parse(Environment.GetEnvironmentVariable("BASEN")??"0"); foreach(var o in ops){ img.Do(o); full.Add(img.Clone()); }
   Parallel.For(0,(ops.Count+step)/step,new ParallelOptions{MaxDegreeOfParallelism=4},idx=>{ var k=Math.Min(idx*step,ops.Count); if(k>0&&k<ops.Count&&ops[k-1].P=="ACK") return; for(var s=0;s<seeds;s++){ Img im; string tag;
     if(mode=="kill"){ im=full[k]; tag="kill"; } else { // power loss: per file, ops after its last sync are dropped/kept at random, with sector tears; names follow ordered metadata
       var rnd=new Random(k*1000+s); im=full[0].Clone(); var lastSync=new Dictionary<string,int>(); var nameAt=-1; for(var i=0;i<k;i++) if(ops[i].K==3){ if(ops[i].P!="") lastSync[ops[i].P]=i; nameAt=i; }
       // follow renames: a sync belongs to the inode, map names back
       var id=new Dictionary<string,int>(); var inode=new int[k]; var nx=0; var syncOf=new Dictionary<int,int>(); for(var i=0;i<k;i++){ var o=ops[i]; if(o.K==6) id[o.P]=++nx; if(!id.TryGetValue(o.P,out var q)&&o.K!=6) id[o.P]=q=++nx; if(o.K==6) q=id[o.P]; inode[i]=q; if(o.K==4){ id.Remove(o.P); id[o.Q]=q;} if(o.K==5) id.Remove(o.P); if(o.K==3) syncOf[q]=i; }
       var cutNames=nameAt<k-1?rnd.Next(nameAt+1,k+1):k; if(s==0) cutNames=k; var pKeep=s==0?0.0:s==1?0.5:rnd.NextDouble(); var stop=false;
       for(var i=0;i<k;i++){ var o=ops[i]; if(o.P=="ACK") continue; if(o.K is 4 or 5 or 6 or 8){ if(i>=cutNames) stop=true; if(!stop||o.K==6) im.Do(o); continue; } if(o.K==3) continue; var synced=!mutant&&syncOf.TryGetValue(inode[i],out var sy)&&sy>i; if(stop&&!im.F.ContainsKey(o.P)){ continue; } if(synced){ im.Do(o); continue; }
         if(o.K==2||o.K==7){ if(rnd.NextDouble()<Math.Max(pKeep,.0)) im.Do(o); continue; } if(rnd.NextDouble()>=pKeep){ continue; } if(rnd.Next(3)==0&&o.D.Length>512){ var c=(int)((o.Off+rnd.Next(1,o.D.Length))/512*512-o.Off); if(c>0) im.Do(new Op{K=1,P=o.P,Off=o.Off,Len=c,D=o.D[..c]}); } else im.Do(o); }
       tag="power"; }
     var ackb=full[k].F.TryGetValue("ACK",out var ab)?Encoding.ASCII.GetString(ab).Split('\n',StringSplitOptions.RemoveEmptyEntries):new string[0]; Expect(ackb,sc,out var lo,out var hi,out var pws); if(lo<blo){lo=blo;hi=blo+1;} var d=$"{a[3]}/i{k}-{s}"; im.Write(d); string r,cls; try{ r=Verify(d,lo,hi,pws,out cls);}catch(Exception e){r="HARNESS "+H.Err(e);cls=null;} var key=r??("fine/"+cls); if(r!=null){ im.Write(d);} else Directory.Delete(d,true); key=System.Text.RegularExpressions.Regex.Replace(key,@"\d{3,}|n=\d+|/tmp\S+|ids=.*|\d+\.\.\d+","#"); res.AddOrUpdate(key,(1,d),(_,v)=>(v.c+1,v.ex)); Interlocked.Increment(ref done);} });
   Console.WriteLine($"{sc} {mode}: ops={ops.Count} images={done}"); foreach(var r in res.OrderByDescending(x=>x.Value.c)) Console.WriteLine($"  {r.Value.c,6}  {r.Key}   [{r.Value.ex}]"); return 0; }
  case "peek": { using var db=H.Open(a[1]+"/data.db",a[2]=="-"?null:a[2]); Console.WriteLine("n="+H.Check(db)); return 0; }
  case "image": { var im=new Img(); foreach(var o in Load(a[1]).Take(int.Parse(a[2]))) im.Do(o); var n=im.F.TryGetValue("ACK",out var ab)?Encoding.ASCII.GetString(ab).Split('\n').Where(x=>x.StartsWith("T")).Select(x=>int.Parse(x[1..])).DefaultIfEmpty(0).Max():0; im.Write(a[3]); Console.WriteLine(n); return 0; }
  case "after": { // verify a real dir after a fault run
   var acks=File.ReadAllLines(a[2]+"/ACK"); Expect(acks,a[1],out var lo,out var hi,out var pws); var r=Verify(a[2],lo,hi,pws,out var cls); Console.WriteLine(r??("fine/"+cls)); return r==null?0:1; }
  } return Q.Main2(a); } }
