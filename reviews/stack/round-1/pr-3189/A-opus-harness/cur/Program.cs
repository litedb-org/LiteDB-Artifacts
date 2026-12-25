using System; using System.IO; using System.Linq; using System.Collections.Generic; using LiteDB; using LiteDB.Engine;
static class P {
 static string CS(string f,string pw,string extra="") => $"filename={f};"+(string.IsNullOrEmpty(pw)?"":$"password={pw};")+extra;
 static void Cp(string src,string dst){ foreach(var x in new[]{dst,dst.Replace(".db","-log.db"),dst+"-shm"}) File.Delete(x); File.Copy(src,dst); var l=src.Replace(".db","-log.db"); if(File.Exists(l)) File.Copy(l,dst.Replace(".db","-log.db")); }
 static int Diff(string tag,string[] exp,List<string> got){ int n=0; for(int i=0;i<Math.Max(exp.Length,got.Count);i++){ var e=i<exp.Length?exp[i]:"-"; var g=i<got.Count?got[i]:"-"; if(e!=g){ n++; Console.WriteLine($"  [{tag}]\n    5: {(e.Length>250?e.Substring(0,250):e)}\n    6: {(g.Length>250?g.Substring(0,250):g)}"); } } return n; }
 static void Main(string[] a) {
  if(a[0]=="crash") { Crash(a[1],a.Length>2?a[2]:"",a.Length>3?a[3]:null); return; } if(a[0]=="after") { After(a[1],a[2],a[3]); return; }
  if(a[0]=="par") { var cs=a[1]; var ths=Enumerable.Range(0,3).Select(i=>new System.Threading.Thread(()=>{ System.Threading.Thread.Sleep(i*1500); var t=DateTime.Now; try { using var db=new LiteDatabase(cs); var n=db.GetCollection("a").Count(); db.GetCollection("ins").Insert(new BsonDocument{["p"]=i}); Console.WriteLine("thread "+i+" ok "+n+" "+(DateTime.Now-t).TotalMilliseconds.ToString("0")+"ms"); } catch(Exception e) { Console.WriteLine("thread "+i+" EXC "+(DateTime.Now-t).TotalMilliseconds.ToString("0")+"ms "+e.GetType().Name+" "+e.Message); } })).ToList(); ths.ForEach(t=>t.Start()); ths.ForEach(t=>t.Join()); return; }
  if(a[0]=="check") { using var db=new LiteDatabase(CS(a[1],a[2])); var got=Small.Check(db).Split((char)10).Where(l=>!l.StartsWith("ins:")); Console.WriteLine((string.Join("\n",got)==File.ReadAllText(a[3])?"CONTENT OK":"CONTENT BAD")+" ins="+db.GetCollection("ins").Count()); return; }
  if(a[0]=="dump") { using var db=new LiteDatabase(a[1]); foreach(var l in Common.Dump(db)) Console.WriteLine(l); return; }
  if(a[0]=="hold") { var t0=DateTime.Now; try { using var db=new LiteDatabase(a[1]); Console.WriteLine("opened "+(DateTime.Now-t0).TotalMilliseconds.ToString("0")); foreach(var c in a.Skip(2)) { var t=DateTime.Now; try { string r=c; if(c.StartsWith("sleep")) System.Threading.Thread.Sleep(int.Parse(c.Substring(5))); else if(c=="count") r="count "+db.GetCollection("a").Count(); else if(c=="ins") { db.GetCollection("ins").Insert(new BsonDocument{["p"]=Environment.ProcessId}); } else if(c=="wait") { Console.WriteLine("READY"); Console.ReadLine(); } else if(c=="long") { var en=db.GetCollection("a").FindAll().GetEnumerator(); en.MoveNext(); r="long open"; } Console.WriteLine(r+" ok "+(DateTime.Now-t).TotalMilliseconds.ToString("0")+"ms"); } catch(Exception e) { Console.WriteLine(c+" EXC after "+(DateTime.Now-t).TotalMilliseconds.ToString("0")+"ms "+e.GetType().Name+" "+e.Message); } } } catch(Exception e) { Console.WriteLine("OPEN EXC after "+(DateTime.Now-t0).TotalMilliseconds.ToString("0")+"ms "+e.GetType().Name+" "+e.Message); } return; }
  if(a[0]=="matrix") { var dir=a[1]; var w=Path.Combine(dir,"w"); Directory.CreateDirectory(w); var only=a.Length>2?a[2]:"";
   foreach(var d in Directory.GetFiles(dir,"*.dump").OrderBy(x=>x)) { var name=Path.GetFileNameWithoutExtension(d); if(!name.Contains(only)) continue; var pw=name.StartsWith("enc")?"pw":""; var exp=File.ReadAllLines(d);
    foreach(var variant in new[]{".db",".L.db"}) foreach(var mode in new[]{"readonly=true","readonly=true;connection=shared","","connection=shared","connection=shared;shared one file=false"}) {
     var f=Path.Combine(w,"t.db"); foreach(var x in Directory.GetFiles(w)) File.Delete(x); Cp(Path.Combine(dir,name+variant),f); var h0=Hash(f); var tag=name+variant+" {"+mode+"}";
     try { List<string> got; using(var db=new LiteDatabase(CS(f,pw,mode))) got=Common.Dump(db);
       if(variant==".db") {} int n=Diff(tag,exp,got); if(mode.StartsWith("readonly")&&Hash(f)!=h0) Console.WriteLine(tag+" FILE CHANGED");
       if(!mode.StartsWith("readonly")) { using(var db=new LiteDatabase(CS(f,pw,mode))) { var got2=Common.Dump(db); var m=Diff(tag+" reopen",got.ToArray(),got2); db.GetCollection("rows").Insert(Common.Row(5000)); db.Rebuild(); var got3=Common.Dump(db); } }
       Console.WriteLine(tag+" diffs="+n+" files="+string.Join(",",Directory.GetFiles(w).Select(Path.GetFileName))); }
     catch(Exception e) { Console.WriteLine(tag+" EXC "+e); } } } }
 }
 static LiteDatabase Mem(byte[] d, byte[] l, string pw, out MemoryStream ds, out MemoryStream ls, bool ro=false) { ds=new MemoryStream(); ds.Write(d); ls=new MemoryStream(); ls.Write(l); ds.Position=ls.Position=0; return new LiteDatabase(new LiteEngine(new EngineSettings{DataStream=ds,LogStream=ls,Password=pw==""?null:pw,ReadOnly=ro})); }
 static void Crash(string f,string pw,string outDir) {
   var data=File.ReadAllBytes(f); var lf=f.Replace(".db","-log.db"); var log=File.Exists(lf)?File.ReadAllBytes(lf):new byte[0]; var exp=File.ReadAllText(f+".txt");
   var ops=new List<Op>(); var ds=new Rec(data,0,ops); var ls=new Rec(log,1,ops); int opened;
   using(var db=new LiteDatabase(new LiteEngine(new EngineSettings{DataStream=ds,LogStream=ls,Password=pw==""?null:pw}))) { opened=ops.Count; var bl=Small.Check(db); if(bl!=exp) { File.WriteAllText("bl.txt",bl); File.WriteAllText("exp.txt",exp); throw new Exception("baseline"); } db.GetCollection("zz").Insert(new BsonDocument{["_id"]=1}); }
   Console.WriteLine(f+" ops="+ops.Count+" open="+opened+" flushes="+ops.Count(o=>o.Kind==2));
   int bad=0,okc=0; var seen=new Dictionary<string,int>(); if(outDir!=null) { Directory.CreateDirectory(outDir); }
   var rnd=new Random(1);
   for(int k=0;k<=ops.Count;k++) for(int v=0;v<4;v++) {
     // v0 exact prefix, v1 last write torn, v2/3 power loss: subset of unsynced writes
     if(v==1&&(k==0||ops[k-1].Kind!=0||ops[k-1].Bytes.Length<2)) continue;
     var st=new[]{new List<byte>(data),new List<byte>(log)}; var arr=new[]{(byte[])data.Clone(),(byte[])log.Clone()};
     int[] sync={0,0}; if(v>=2) for(int i=0;i<k;i++) if(ops[i].Kind==2) sync[ops[i].File]=i;
     if(v>=2&&sync[0]>=k-1&&sync[1]>=k-1) continue;
     for(int i=0;i<k;i++) { var o=ops[i]; if(o.Kind==2) continue; if(v>=2&&i>sync[o.File]&&rnd.Next(2)==0) continue; var b=o.Bytes; if(v==1&&i==k-1) b=b.Take(b.Length/2).ToArray(); arr[o.File]=Apply(arr[o.File],o,b); }
     try { using(var db=Mem(arr[0],arr[1],pw,out _,out _)) { var got=Small.Check(db); var g2=got.Replace("\nzz:{\"_id\":1}",""); if(g2!=exp) throw new Exception("CONTENT differs"); } okc++; }
     catch(Exception e) { bad++; var m="v"+v+" "+e.GetType().Name+" "+e.Message.Split('\n')[0]; if(!seen.ContainsKey(m)) Console.WriteLine("  first at op "+k+"/"+ops.Count+" ("+(k>0?ops[k-1].ToString():"")+") "+m); seen[m]=seen.TryGetValue(m,out var c)?c+1:1; }
     if(outDir!=null&&v<2) { var n=Path.Combine(outDir,k.ToString("0000")+"v"+v); File.WriteAllBytes(n+".db",arr[0]); if(arr[1].Length>0) File.WriteAllBytes(n+"-log.db",arr[1]); }
   }
   Console.WriteLine("  ok="+okc+" bad="+bad); foreach(var s in seen) Console.WriteLine("   "+s.Value+" x "+s.Key); }
 static byte[] Apply(byte[] a,Op o,byte[] b) { if(o.Kind==1) { Array.Resize(ref a,(int)o.Pos); return a; } if(a.Length<o.Pos+b.Length) Array.Resize(ref a,(int)o.Pos+b.Length); Buffer.BlockCopy(b,0,a,(int)o.Pos,b.Length); return a; }
 class Op { public int File,Kind; public long Pos; public byte[] Bytes; public override string ToString()=>(File==0?"data ":"log ")+(Kind==0?"write@"+Pos+"+"+Bytes.Length:Kind==1?"setlen "+Pos:"flush"); }
 class Rec : Stream { MemoryStream m=new MemoryStream(); int f; List<Op> ops; public Rec(byte[] d,int f,List<Op> ops){m.Write(d);m.Position=0;this.f=f;this.ops=ops;}
  public override bool CanRead=>true; public override bool CanSeek=>true; public override bool CanWrite=>true; public override long Length=>m.Length; public override long Position{get=>m.Position;set=>m.Position=value;}
  public override void Flush(){lock(ops)ops.Add(new Op{File=f,Kind=2});} public override int Read(byte[] b,int o,int c)=>m.Read(b,o,c); public override long Seek(long o,SeekOrigin r)=>m.Seek(o,r);
  public override void SetLength(long v){lock(ops)ops.Add(new Op{File=f,Kind=1,Pos=v}); m.SetLength(v);} public override void Write(byte[] b,int o,int c){lock(ops)ops.Add(new Op{File=f,Kind=0,Pos=m.Position,Bytes=b.AsSpan(o,c).ToArray()}); m.Write(b,o,c);} }
 // after 5.0.21 had each state: reopen with v6
 static void After(string dir,string pw,string expf) { var exp=File.ReadAllText(expf); int ok=0,n=0; var seen=new Dictionary<string,int>(); foreach(var f in Directory.GetFiles(dir,"*.db").Where(x=>!x.EndsWith("-log.db")).OrderBy(x=>x)) { n++; var res=File.ReadAllText(f+".res"); string r; try { if(res=="OK"&&File.ReadAllText(f+".old")!=exp) { var o=File.ReadAllText(f+".old").Replace("\nzz:{\"_id\":1}",""); if(o!=exp) Console.WriteLine("5.0.21 READ WRONG CONTENT "+f); } using var db=new LiteDatabase(CS(f,pw)); var got=Small.Check(db).Replace("\nzz:{\"_id\":1}",""); if(res=="OK"&&File.Exists(f+"2")) { if(!got.Contains("\nz:{\"_id\":1}")) throw new Exception("LOST 5.0.21 commit"); got=got.Replace("\nz:{\"_id\":1}",""); } if(got!=exp) throw new Exception("CONTENT"); ok++; r="ok(5.x "+res+")"; } catch(Exception e) { r="5.x="+res+" v6="+e.GetType().Name+" "+e.Message.Split('\n')[0]; } if(!seen.ContainsKey(r)) Console.WriteLine("first "+Path.GetFileName(f)+" "+r); seen[r]=seen.TryGetValue(r,out var c)?c+1:1; } Console.WriteLine(ok+"/"+n); foreach(var s in seen) Console.WriteLine("  "+s.Value+" x "+s.Key); }
 static string Hash(string f){ string h(string p)=>File.Exists(p)?Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))):"-"; return h(f)+h(f.Replace(".db","-log.db")); }
}
