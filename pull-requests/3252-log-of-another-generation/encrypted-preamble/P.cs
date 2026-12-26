using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using LiteDB; using LiteDB.Engine;
const int PG=8192;
static LiteDatabase OpenF(string f,string pw,bool ro)=>new LiteDatabase(new LiteEngine(new EngineSettings{Filename=f,Password=pw,ReadOnly=ro}));
static LiteDatabase OpenS(Stream d,Stream l,string pw,bool ro=false,int syncs=4)=>new LiteDatabase(new LiteEngine(new EngineSettings{DataStream=d,LogStream=l,Password=pw,ReadOnly=ro,CheckpointSyncs=syncs,CheckpointSyncsExperimental=syncs!=4}));
static string Ids(LiteDatabase db)=>string.Join(",",db.GetCollection("r").FindAll().Select(x=>x["_id"].AsInt32).OrderBy(x=>x));
static BsonDocument Row(int i)=>new BsonDocument{["_id"]=i,["x"]=new string((char)('a'+i%26),6000)};
static string Err(Exception e)=>e is LiteException l?"E"+l.ErrorCode:e.GetType().Name;
static MemoryStream MS(byte[] b){var m=new MemoryStream();m.Write(b,0,b.Length);m.Position=0;return m;}
static (byte[] d,byte[] l) Pair(string pw,int a,int ck,int n){ var d=new MemoryStream();var l=new MemoryStream();using var db=OpenS(d,l,pw);db.CheckpointSize=0;
  for(int i=a;i<a+n;i++){ db.GetCollection("r").Insert(Row(i)); if(i-a+1==ck)db.Checkpoint(); } return (d.ToArray(),l.ToArray()); }
if(args[0]=="probe"){ var S=args[1]+"/"; var t=args[2]; Directory.CreateDirectory(t); var f=t+"/a.db"; var lf=t+"/a-log.db"; var ck=File.ReadAllBytes(S+"ck.d"); var ow=File.ReadAllBytes(S+"ck.l");
 foreach(var (nm,lg) in new[]{("chk5_0@8192",Cut2(ow,37,PG)),("salt0@8208",Cut2(ow,17,PG+16)),("wpw@8192",Cut2(File.ReadAllBytes(S+"wpw.l"),PG,PG)),("blank1",new byte[PG]),("blank3",new byte[3*PG]),("blank100",new byte[100]),("none",null)}){
  foreach(var x in Directory.GetFiles(t))File.Delete(x); File.WriteAllBytes(f,ck); File.SetUnixFileMode(f,(UnixFileMode)0x180); if(lg!=null){File.WriteAllBytes(lf,lg);File.SetUnixFileMode(lf,(UnixFileMode)0x180);}
  for(int i=0;i<2;i++){ try{ using var db=OpenF(f,"pw",false); db.CheckpointSize=0; db.GetCollection("r").Insert(Row(100+i)); byte[] lb; using(var fs=new FileStream(lf,System.IO.FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){lb=new byte[fs.Length];fs.ReadExactly(lb);} Console.WriteLine($"{nm} try{i} ids {Ids(db)} log={lb.Length} b0={lb[0]} plaintext={lb.AsSpan().IndexOf(Encoding.ASCII.GetBytes(new string((char)('a'+(100+i)%26),16)))} mode={File.GetUnixFileMode(lf)}"); }
   catch(Exception e){Console.WriteLine($"{nm} try{i} {Err(e)} dataSame={File.ReadAllBytes(f).AsSpan().SequenceEqual(ck)} log={(File.Exists(lf)?new FileInfo(lf).Length+"":"gone")}");} } } return; }
static byte[] Cut2(byte[] b,int k,int n){var r=new byte[n];Buffer.BlockCopy(b,0,r,0,k);return r;}
string mode=args[0], dir=args[1]; Directory.CreateDirectory(dir);
string B(string n)=>Path.Combine(dir,n);
if(mode=="prep"){
  void Save(string n,(byte[] d,byte[] l) p){File.WriteAllBytes(B(n+".d"),p.d);File.WriteAllBytes(B(n+".l"),p.l);}
  Save("ck",Pair("pw",1,2,4));   // checkpointed after 2, log has 3,4
  Save("new",Pair("pw",1,0,2));  // never checkpointed
  Save("all",Pair("pw",1,4,4));  // all checkpointed
  Save("oth",Pair("pw",50,2,4)); // same password, other db
  Save("wpw",Pair("zz",1,2,4)); Save("pla",Pair(null,1,2,4)); 
  foreach(var f in Directory.GetFiles(dir)) Console.WriteLine(f+" "+new FileInfo(f).Length); return; }
byte[] R(string n)=>File.ReadAllBytes(B(n));
static byte[] Cut(byte[] b,int n){var r=new byte[n];Buffer.BlockCopy(b,0,r,0,Math.Min(n,b.Length));return r;} // zero extended
static byte[] Trunc(byte[] b,int n)=>b.Take(n).ToArray();
if(mode=="matrix"){
  var bases=new[]{"ck","new","all"};
  var outp=new StreamWriter(args[2]); int n=0; var rnd=new Random(5); var rb=new byte[3*PG]; rnd.NextBytes(rb); int step=int.Parse(args[3]);
  var tmp=Path.Combine(dir,"t"+Environment.ProcessId); Directory.CreateDirectory(tmp); var f=Path.Combine(tmp,"a.db"); var lf=Path.Combine(tmp,"a-log.db");
  foreach(var bn in bases){ var d=R(bn+".d"); var own=R(bn+".l"); var oth=R("oth.l"); var wpw=R("wpw.l"); var pla=R("pla.l");
   byte[] pre(byte[] l,int k){var r=Trunc(l,Math.Min(k,PG));return r;}
   byte[] mark(byte v){var r=(byte[])rb.Clone(); r[0]=v; return r;}
   var kinds=new Dictionary<string,Func<int,byte[]>>{
    ["zero"]=L=>new byte[L], ["own"]=L=>Trunc(own,L), ["ownpre0"]=L=>Cut(pre(own,PG),L), ["salt0"]=L=>Cut(pre(own,17),L), ["saltpart0"]=L=>Cut(pre(own,9),L),
    ["marker0"]=L=>Cut(new byte[]{1},L), ["chk16_0"]=L=>Cut(pre(own,48),L), ["chk5_0"]=L=>Cut(pre(own,37),L),["chkbad"]=L=>{var r=Cut(pre(own,64),L); if(L>50)r[50]^=1; return r;},
    ["prebadunused"]=L=>{var r=Trunc(own,L); if(L>300)r[300]=7; return r;}, ["prezero_frames"]=L=>{var r=Trunc(own,L); Array.Clear(r,0,Math.Min(L,PG)); return r;},
    ["chkzero_frames"]=L=>{var r=Trunc(own,L); if(L>32)Array.Clear(r,32,Math.Min(L,64)-32); return r;},
    ["oth"]=L=>Trunc(oth,L), ["othpre0"]=L=>Cut(pre(oth,PG),L), ["wpw"]=L=>Trunc(wpw,L), ["wpwpre0"]=L=>Cut(pre(wpw,PG),L), ["plain"]=L=>Trunc(pla,L), ["rnd"]=L=>Trunc(rb,L), ["rnd1"]=L=>Trunc(mark(1),L), ["lastone"]=L=>{var r=new byte[L]; if(L>0)r[L-1]=1; return r;} };
   var lens=new SortedSet<int>(); for(int L=0;L<=3*PG;L+=step)lens.Add(L); foreach(var c in new[]{17,48,64,PG,PG+8224}) for(int j=-1;j<=1;j++) if(c+j>=0&&c+j<=3*PG) lens.Add(c+j);
   foreach(var c in new[]{0,1,5,32,37,50,500,PG+16,PG+8,2*PG,2*PG+1,3*PG})lens.Add(c);
   foreach(var k in kinds) foreach(var len in lens){ var l=k.Value(len); 
    foreach(var ro in new[]{false,true}) foreach(var file in new[]{true,false}){
      n++; string res; 
      if(file){ File.WriteAllBytes(f,d); File.WriteAllBytes(lf,l);
        try{ using(var db=OpenF(f,"pw",ro)){res=Ids(db); if(!ro){db.GetCollection("r").Insert(Row(99));}}
          if(!ro)using(var db=OpenF(f,"pw",false))res+="|"+Ids(db)+(File.Exists(lf)?"":""); }
        catch(Exception e){res=Err(e);} 
        var same=File.ReadAllBytes(f).AsSpan().SequenceEqual(d)&&File.Exists(lf)&&File.ReadAllBytes(lf).AsSpan().SequenceEqual(l);
        if(ro||res[0]=='E'||char.IsLetter(res[0])) res+=same?" same":" CHANGED"; if(File.Exists(lf))File.Delete(lf);
        foreach(var x in Directory.GetFiles(tmp)) if(x!=f){res+=" extra:"+Path.GetFileName(x);File.Delete(x);} }
      else { var ds=MS(d);var ls=MS(l); 
        try{ using(var db=OpenS(ds,ls,"pw",ro)){res=Ids(db); if(!ro)db.GetCollection("r").Insert(Row(99));}
          if(!ro)using(var db=OpenS(ds,ls,"pw"))res+="|"+Ids(db);} catch(Exception e){res=Err(e);}
        var same=ds.ToArray().AsSpan().SequenceEqual(d)&&ls.ToArray().AsSpan().SequenceEqual(l);
        if(ro||char.IsLetter(res[0])) res+=same?" same":" CHANGED"; }
      outp.WriteLine($"{bn} {k.Key} {len} {(ro?"ro":"rw")} {(file?"file":"stream")} => {res}"); } } }
  outp.Close(); Directory.Delete(tmp,true); Console.WriteLine(n+" cases"); return; }
if(mode=="kill"||mode=="fail"){
  // kill: at every device op, torn; power loss images. fail: sync k fails, engines go on, then power loss.
  var bases=args[4].Split(','); int every=int.Parse(args[5]); var until=DateTime.UtcNow.AddSeconds(int.Parse(args[6])); int sn=0; int left=0; long cases=0,bad=0; var rnd=new Random(int.Parse(args[2])); int images=int.Parse(args[3]); var msgs=new Dictionary<string,int>();
  void Bad(string s){bad++; msgs[s]=msgs.GetValueOrDefault(s)+1;}
  foreach(var bn in bases){ var d=R(bn+".d"); var own=R(bn+".l"); var expect=bn=="all"?new[]{1,2,3,4}:bn=="ck"?new[]{1,2}:new int[0];
   var starts=new List<(string,byte[],int[])>(); foreach(var L in new[]{0,1,100,PG-1,PG,PG+1,PG+8224,2*PG,3*PG}) starts.Add(("zero"+L,new byte[L],expect));
   foreach(var L in new[]{1,5,16,17,18,31,32,33,40,48,55,63,64,65,500,PG-1,PG}) starts.Add(("own"+L,Trunc(own,L),expect));
   foreach(var c in new[]{1,9,17,37,48,64}) foreach(var L in new[]{70,PG-1}) starts.Add(("pre"+c+"to"+L,Cut(Trunc(own,c),L),expect));
   starts.Add(("full",own,bn=="new"?new[]{1,2}:new[]{1,2,3,4}));
   foreach(var (name,l0,exp) in starts){ if(sn++%every!=0)continue; if(DateTime.UtcNow>until){left++;continue;}
    if(mode=="kill") { var seen=new HashSet<string>(); 
     void Round(byte[] dd,byte[] ll,int[] ex,int depth,string path){
      for(int k=1;;k++){ bool hit=false; foreach(var torn in depth==0?new[]{0,1,16,-1}:new[]{0,-1}){
        var c=new Clock{At=k,Torn=torn}; var ds=new Dev(dd,c);var ls=new Dev(ll,c); var conf=new List<int>(ex);
        int id=60+depth;
        try{ using(var db=OpenS(ds,ls,"pw")){ var got=Ids(db); if(!c.Dead&&ex.Except(got.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)).Any())Bad($"{bn} {name} lost at open {got}"); db.GetCollection("r").Insert(Row(id)); if(!c.Dead)conf.Add(id);
             db.GetCollection("r").Insert(Row(id+10)); if(!c.Dead)conf.Add(id+10);} }
        catch(Exception e){ if(!c.Dead){Bad($"{bn} {name} {path} refused {Err(e)} {e.Message}"); return;} }
        if(!c.Dead) break; hit=true;
        var imgs=new List<(byte[],byte[],string)>{(ds.ToArray(),ls.ToArray(),"kill")};
        for(int i=0;i<images;i++) imgs.Add((ds.Loss(rnd,i),ls.Loss(rnd,i),"loss"+i));
        foreach(var (a,b,w) in imgs){ cases++;
          if(depth<1){ var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b.Where((x,i)=>i<17||i>=PG||true).ToArray()))+b.Length; if(b.Length<=PG&&ls.Ops<8&&rnd.Next(6)==0&&seen.Count<4&&seen.Add(b.Length+w)) Round(a,b,conf.ToArray(),depth+1,path+$">k{k}t{torn}{w}"); }
          foreach(var pass in new[]{0,1}){ try{ var a2=MS(a);var b2=MS(b); string got; if(pass==1){using var r=OpenS(a2,b2,"pw",true);got=Ids(r);} else {using(var db=OpenS(a2,b2,"pw")){got=Ids(db);db.GetCollection("r").Insert(Row(90));} using var d3=OpenS(a2,b2,"pw"); if(Ids(d3)!=(got==""?"90":got+",90"))Bad("after insert");}
            var miss=conf.Except(got.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)).ToList(); if(miss.Count>0)Bad($"{bn} {name} {path} k{k} t{torn} {w} LOST {string.Join(",",miss)} got {got} pass{pass}"); }
           catch(Exception e){Bad($"{bn} {name} {path} k{k} t{torn} {w} op={c.What} loglen={b.Length} pass{pass} {Err(e)} {e.Message}");} } } }
        if(!hit)break; } }
     Round(d,l0,exp,0,""); }
    else foreach(var syncs in new[]{4}) for(int k=1;k<60;k++){ // fail
      var c=new Clock{FailAt=k}; var ds=new Dev(d,c);var ls=new Dev(l0,c); var conf=new List<int>(exp); LiteDatabase db=null; int errs=0;
      for(int i=60;i<67;i++){ try{ db??=OpenS(ds,ls,"pw",false,syncs); db.GetCollection("r").Insert(Row(i)); conf.Add(i); if(i==64){var o=db;db=null;o.Dispose();} }
        catch(Exception e){ errs++; try{db?.Dispose();}catch{} db=null; if(!(e is IOException)&&c.Syncs<k)Bad($"{bn} {name} s{syncs} f{k} {Err(e)} {e.Message}"); }
        cases++; try{ using var r=OpenS(MS(ds.Durable),MS(ls.Durable),"pw"); var got=Ids(r).Split(',',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse); var miss=conf.Except(got).ToList(); if(miss.Count>0)Bad($"{bn} {name} s{syncs} f{k} i{i} LOST {string.Join(",",miss)}"); }
        catch(Exception e){Bad($"{bn} {name} s{syncs} f{k} i{i} loglen={ls.Durable.Length} {Err(e)} {e.Message}");} }
      try{db?.Dispose();}catch{} if(errs>1)Bad($"{bn} {name} s{syncs} f{k} errs {errs}"); if(c.Syncs<k)break; }
   } Console.WriteLine($"{bn}: {cases} cases {bad} bad, {left} starts not reached"); }
  foreach(var m in msgs.OrderByDescending(x=>x.Value).Take(40))Console.WriteLine(m.Value+" x "+m.Key); return; }
class Clock{public int At=-1,Torn,N,FailAt=-1,Syncs;public bool Dead;public string What="";}
class Dev:MemoryStream,IDurableStream{ public Clock C;public byte[] Durable;public int Ops; bool ready; List<(long p,byte[] b,long len)> pend=new();
 public Dev(byte[] b,Clock c){C=c;base.Write(b,0,b.Length);Position=0;Durable=(byte[])b.Clone();ready=true;}
 bool Tick(string w){ if(C.Dead)throw new IOException("dead"); Ops++; if(++C.N==C.At){C.Dead=true;C.What=w;return true;} return false;}
 public void FlushToDisk(){ if(Tick("sync"))throw new IOException("killed"); if(++C.Syncs==C.FailAt){ var im=new byte[Length]; Buffer.BlockCopy(Durable,0,im,0,(int)Math.Min(Cutp(),Math.Min(Durable.Length,im.Length))); Durable=im; pend.Clear(); throw new IOException("failed"); }
   if(C.FailAt>0){ var s=MS2(Durable); foreach(var x in pend)App(s,x,99999999); s.SetLength(Length); Durable=s.ToArray(); } else Durable=ToArray(); pend.Clear(); }
 long Cutp(){long m=long.MaxValue;foreach(var x in pend)if(x.b==null)m=Math.Min(m,x.len);return m;}
 static MemoryStream MS2(byte[] b){var s=new MemoryStream();s.Write(b,0,b.Length);return s;}
 static void App(MemoryStream s,(long p,byte[] b,long len) x,int n){ if(x.b==null){s.SetLength(x.len);return;} if(s.Length<x.p)s.SetLength(x.p); s.Position=x.p;s.Write(x.b,0,Math.Min(n,x.b.Length)); }
 public byte[] Loss(Random r,int v){ var s=MS2(Durable); foreach(var x in pend){ int m=v==0?0:r.Next(5); if(x.b==null){ if(m!=0)App(s,x,0); continue;}
   if(m==0)continue; if(m==1){if(s.Length<x.p+x.b.Length)s.SetLength(x.p+x.b.Length);continue;} if(m==2){ if(s.Length<x.p+x.b.Length)s.SetLength(x.p+x.b.Length); App(s,x,(int)(512-(x.p%512)));continue;} App(s,x,99999999);} return s.ToArray(); }
 public override void Write(byte[] b,int o,int n){ if(!ready){base.Write(b,o,n);return;} if(Tick("write@"+Position+"+"+n)){ int t=C.Torn<0?n:Math.Min(n,C.Torn); if(t>0){pend.Add((Position,b.AsSpan(o,t).ToArray(),0));base.Write(b,o,t);} throw new IOException("killed"); }
   pend.Add((Position,b.AsSpan(o,n).ToArray(),0)); base.Write(b,o,n); }
 public override void Write(ReadOnlySpan<byte> b)=>Write(b.ToArray(),0,b.Length);
 public override void WriteByte(byte v)=>Write(new[]{v},0,1);
 public override void SetLength(long v){ if(Tick("setlength"+v)){ if(C.Torn!=0){pend.Add((0,null,v));base.SetLength(v);} throw new IOException("killed"); } pend.Add((0,null,v)); base.SetLength(v);} }
