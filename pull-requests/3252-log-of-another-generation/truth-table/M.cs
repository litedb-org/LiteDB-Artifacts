using System; using System.IO; using System.Linq; using System.Collections.Generic; using LiteDB; using LiteDB.Engine;
public static class M{
 static string D="/tmp/litedb-2785/w"+Environment.ProcessId; static string F=>D+"/t.db"; static string L=>D+"/t-log.db"; const int FS=8256,PS=8192;
 static byte[] R(string f){ if(!File.Exists(f)) return null; using var s=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete); var b=new byte[s.Length]; s.ReadExactly(b); return b; }
 static void Clean(){ if(Directory.Exists(D)) Directory.Delete(D,true); Directory.CreateDirectory(D); }
 static LiteDatabase Db(string pw=null,bool ro=false)=>new(new ConnectionString{Filename=F,Password=pw,ReadOnly=ro});
 static int NM=int.Parse(Environment.GetEnvironmentVariable("NUM")??"0");
 static void Ins(LiteDatabase db,int v,int n=20){ if(NM==0) db.GetCollection("docs").Upsert(Enumerable.Range(1,n).Select(i=>new BsonDocument{["_id"]=i,["value"]=v,["p"]=new string('x',700)}));
   else foreach(var i in Enumerable.Range(1,6)) db.GetCollection("docs").Upsert(new BsonDocument{["_id"]=i,["value"]=v,[new string('n',NM)]=Arr(8050,4,(v%5)+1)}); }
 static byte[] Entry(string z,string n){ using var s=System.IO.Compression.ZipFile.OpenRead(Environment.GetEnvironmentVariable("LITEDB_REPO")+"/LiteDB.Tests/Resources/"+z); using var e=s.GetEntry(n).Open(); var ms=new MemoryStream(); e.CopyTo(ms); return ms.ToArray(); }
 static bool Eq(byte[] a,byte[] b)=>(a==null||a.Length==0)&&(b==null||b.Length==0)||a!=null&&b!=null&&a.AsSpan().SequenceEqual(b);
 static string Vals(LiteDatabase db)=>string.Join("+",db.GetCollectionNames().OrderBy(x=>x).Select(c=>c+":"+db.GetCollection(c).Count()+(c=="t"?"=first byte "+string.Join("/",db.GetCollection(c).FindAll().Select(q=>q.Values.Last().AsBinary[0]).Distinct()):"")+(c=="docs"?"="+string.Join("/",db.GetCollection(c).FindAll().Select(q=>q["value"].ToString()).Distinct().Take(3)):"")));
 static string Try(byte[] d,byte[] l,string pw=null,bool ro=false){ Clean(); if(d!=null) File.WriteAllBytes(F,d); if(l!=null) File.WriteAllBytes(L,l); string r; try{ using var db=Db(pw,ro); r="OPEN "+Vals(db); }catch(Exception e){ r=(e is LiteException x?"ref"+x.ErrorCode:e.GetType().Name)+" "+Kind(e.Message); }
  bool ch=!Eq(R(F),d)||!Eq(R(L),l); return r+(r.StartsWith("OPEN")?(R(L) is {Length:>0}?"":" LOGCUT"):ch?" !!CHANGED":"")+(ro&&ch?" !!ROCHANGED":""); }
 static string Kind(string m)=>new[]{"not in this data file","is damaged, blank","of its own","5.x database","older copy","data file is missing","converted database","not encrypted","this password","cannot repair","continues in its own"}.FirstOrDefault(m.Contains) is {} k?"["+k+"]":"["+m[..Math.Min(90,m.Length)]+"]";
 static (byte[] old,byte[] pre,byte[] oldl,byte[] d,byte[] l,byte[] done) Gen(int b){ Clean(); using var db=Db(); db.CheckpointSize=0; Ins(db,b); db.Checkpoint(); var o=R(F); Ins(db,b+1); var pre=R(F); var ol=R(L); db.Checkpoint(); var done=R(F); for(int v=2;v<5;v++) Ins(db,b+v); return (o,pre,ol,R(F),R(L),done); }
 static byte[] Mut(byte[] x,Action<byte[]> a){ var m=(byte[])x.Clone(); a(m); return m; }
 static void Main(string[] a){ if(a.Length>0&&a[0]=="blob") Blob(); else if(a.Length>0) Pre(); else Matrix(); try{Directory.Delete(D,true);}catch{} }
 static void Matrix(){
  var A=Gen(10); var B=Gen(20); var ld=Entry("LegacyWalLarge_5_0_21.zip","plain.db"); var ll=Entry("LegacyWalLarge_5_0_21.zip","plain-log.db");
  // converted data of the 5.x file and its first v6 log
  Clean(); File.WriteAllBytes(F,ld); byte[] cd,cl; using(var db=Db()){ db.CheckpointSize=0; Ins(db,77); cd=R(F); cl=R(L); }
  Clean(); using(var db=Db("k")){ db.CheckpointSize=0; Ins(db,31); } 
  Clean(); byte[] ed,el; using(var db=Db("k")){ db.CheckpointSize=0; Ins(db,30); db.Checkpoint(); Ins(db,31); ed=R(F); el=R(L);} 
  var unconf=A.l[..((A.l.Length/FS-1)*FS)]; // last commit lacks its confirmation
  var one=A.oldl[..((A.oldl.Length/FS-1)*FS)]; // nothing confirmed
  var rnd=new byte[5*FS]; new Random(5).NextBytes(rnd);
  var rel=new byte[ll.Length]; ll.CopyTo(rel,0); for(int p=0;p<rel.Length;p+=PS) rel[p+18]=0;
  var logs=new (string,byte[])[]{("v6 own/new",A.l),("v6 last commit",A.oldl),("v6 no confirm",one),("v6 last unconf",unconf),("converted v6",cl),("5.x commits",ll),("5.x unconf",rel),("v6 database",B.d),("5.x database",ld),("encrypted",el),("zeros",new byte[4*FS]),("random",rnd),("none",null)};
  var datas=new (string,byte[])[]{("own",A.d),("older",A.old),("done(ckpt'd)",A.done),("other v6",B.done),("5.x own",ld),("converted",cd),("missing",null),("empty",new byte[0]),("cut 4096",A.d[..4096])};
  var firsts=new (string,Action<byte[]>)[]{("as is",x=>{}),("fmt=0",x=>x[31]=0),("sector0",x=>Array.Clear(x,0,512)),("page0",x=>Array.Clear(x,0,PS)),("frame0",x=>Array.Clear(x,0,Math.Min(x.Length,FS))),("garbage512",x=>Array.Copy(rnd,0,x,0,512)),("5.x 512",x=>Array.Copy(ll,0,x,0,512)),("5.x page",x=>Array.Copy(ll,0,x,0,PS)),("5.x frame",x=>Array.Copy(ll,0,x,0,Math.Min(x.Length,FS))),("payload",x=>x[4000]^=1),("trailer",x=>Array.Clear(x,PS,32))};
  Console.WriteLine($"frames: own {A.l.Length/(double)FS} first {A.oldl.Length/(double)FS}");
  foreach(var (ln,l) in logs) foreach(var (dn,d) in datas){ var g=firsts.Select(f=>(f.Item1,Try(d,l==null||l.Length<PS+40?l:Mut(l,f.Item2)))).GroupBy(x=>x.Item2).ToList(); foreach(var q in g) Console.WriteLine($"{ln} | {dn} | {(q.Count()==firsts.Length?"ALL":string.Join(",",q.Select(x=>x.Item1)))} | {q.Key}"); }
  int ro=0,bad=0; foreach(var (ln,l) in logs) foreach(var (dn,d) in datas) foreach(var f in firsts){ ro++; var m=l==null||l.Length<PS+40?l:Mut(l,f.Item2); var r=Try(d,m,null,true); if(r.Contains("!!")){bad++;Console.WriteLine("RO "+ln+"|"+dn+"|"+f.Item1+"|"+r);} } Console.WriteLine($"read-only cases {ro}, changed {bad}"); }
 // documents that fill a page and hold small 16/32-bit numbers
 static byte[] Arr(int n,int size,int v){ var b=new byte[n]; for(int i=0;i+size<=n;i+=size) b[i]=(byte)v; return b; }
 static void Blob(){ foreach(var nl in new[]{1,2,3,4}) foreach(var size in new[]{2,4}) foreach(var docs in new[]{2,10,40}) { int cut=0,refu=0,tot=0; string first=null; 
   for(int len=8060;len<=8100;len+=4){ Clean(); byte[] old,l,cur; void W(LiteDatabase db,int v){ db.GetCollection("t").Update(Enumerable.Range(1,docs).Select(i=>new BsonDocument{["_id"]=i,[new string('b',nl)]=Arr(len,size,v)})); }
     using(var db=Db()){ db.CheckpointSize=0; db.GetCollection("t").Insert(Enumerable.Range(1,docs).Select(i=>new BsonDocument{["_id"]=i,[new string('b',nl)]=Arr(len,size,2)})); db.Checkpoint(); W(db,4); db.Checkpoint(); old=R(F); W(db,3); db.Checkpoint(); W(db,1); cur=R(F); l=R(L); }
     var plain=Try(old,l); var m=Mut(l,x=>x[4000]^=1); if(docs==1) m=l[..0]; /* one flipped bit in frame 0 */ 
     var r=Try(old,m); tot++; if(r.StartsWith("OPEN")){ cut++; first??=$"len {len}, frames {l.Length/(double)FS}, undamaged: {plain}; damaged: {r}"; } else refu++; }
   Console.WriteLine($"name length {nl}, int{size*8} arrays, {docs} docs: {tot} lengths, refused {refu}, opened {cut}; {first}"); } }
 static void Pre(){ var ld=Entry("LegacyWal_5_0_21.zip","plain.db"); Clean(); File.WriteAllBytes(F,ld); byte[] cd,cl; using(var db=Db()){ db.CheckpointSize=0; Ins(db,77); Ins(db,78); cd=R(F); cl=R(L); }
  foreach(var ln in new[]{"LegacyWal_5_0_21.zip","LegacyWalLarge_5_0_21.zip"}){ var ll=Entry(ln,"plain-log.db"); foreach(var n in new[]{0,31,512,8192,8223,8224,8256,8704,16384,16896,24576}){ var m=Mut(cl,x=>Array.Copy(ll,0,x,0,Math.Min(n,Math.Min(ll.Length,x.Length)))); int ok=0; var fr=new byte[FS]; for(int i=0;i<m.Length/FS;i++){ Array.Copy(m,i*FS,fr,0,FS); if(WalChecksum.IsFrame(fr,i*(long)PS)) ok++; }
   var r=Try(ld,m); Console.WriteLine($"{ln} first {n} bytes 5.x, intact v6 frames left {ok}/{m.Length/FS}: {r}; log {m.Length}->{R(L)?.Length}, data {ld.Length}->{R(F)?.Length}"); } } }
}