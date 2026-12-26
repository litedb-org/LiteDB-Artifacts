using System; using System.IO; using System.Linq; using System.Text; using System.Collections.Generic; using LiteDB;
class Doc { public string Col, Own; public byte[] Bytes; public BsonValue Id; public string IdText; public int V;
 public uint Page; public int Off, Len, Index; public List<uint> Ext=new(); public List<(uint p,int o,int l,int slot)> Nodes=new(); }
class Src { public string Name; public byte[] B, Old; public List<Doc> Docs=new(); public List<(string c,string f)> Ix=new(); public Dictionary<string,Doc> ByOwn;
 public List<(uint p,int o,int idx)> Blocks=new(); public List<(uint p,int o,int lv,int kl,int dbo)> Nodes=new(); public List<uint>[] Types=Enumerable.Range(0,6).Select(x=>new List<uint>()).ToArray(); public int Pages; 
 public byte T(uint p)=>B[p*4096+4]; public uint U(long o)=>BitConverter.ToUInt32(B,(int)o); public ushort S(long o)=>BitConverter.ToUInt16(B,(int)o);
 public Src(string f){ Name=Path.GetFileNameWithoutExtension(f); B=File.ReadAllBytes(f); Old=File.ReadAllBytes(f+".old"); Pages=B.Length/4096;
  foreach(var l in File.ReadAllLines(f+".truth")){ var x=l.Split('\t'); if(x[0][0]=='#'){ Ix.Add((x[0][1..],x[1])); continue; } var b=Convert.FromBase64String(x[1]); var d=BsonSerializer.Deserialize(b,true); Docs.Add(new Doc{Col=x[0],Bytes=b,Id=d["_id"],Own=d["own"].AsString,V=d["v"].AsInt32}); }
  ByOwn=Docs.ToDictionary(x=>x.Own); var by=Docs.ToDictionary(x=>Convert.ToBase64String(x.Bytes)); var addr=new Dictionary<(uint,int),Doc>();
  for(uint p=0;p<Pages;p++){ if(p==1)continue; if(T(p)<6)Types[T(p)].Add(p); int o=(int)p*4096+25; if(T(p)==4) for(int i=S(p*4096+13);i>0;i--){ int idx=S(o); var e=U(o+2); int len=S(o+6); Blocks.Add((p,o-(int)p*4096,idx)); var ms=new MemoryStream(); var ext=new List<uint>(); if(e==uint.MaxValue) ms.Write(B,o+8,len); else for(;e!=uint.MaxValue;e=U(e*4096L+9)){ ext.Add(e); ms.Write(B,(int)e*4096+25,S(e*4096L+13)); }
     if(by.TryGetValue(Convert.ToBase64String(ms.ToArray()),out var d)){ d.Page=p; d.Off=o-(int)p*4096; d.Len=8+len; d.Index=idx; d.Ext=ext; addr[(p,idx)]=d; } else Console.WriteLine("?? block without doc "+Name+" "+p+":"+idx); o+=8+len; }
   if(T(p)==3) for(int i=S(p*4096+13);i>0;i--){ int lv=B[o+2], kl=S(o+16); Nodes.Add((p,o-(int)p*4096,lv,kl,19+kl)); o+=19+kl+6+12*lv; } }
  foreach(var n in Nodes){ long a=n.p*4096L+n.o+n.dbo; if(addr.TryGetValue((U(a),S(a+4)),out var d)) d.Nodes.Add((n.p,n.o,n.dbo+6+12*n.lv,B[n.p*4096L+n.o+3])); }
  if(Docs.Any(x=>x.Page==0||x.Nodes.Count==0)) Console.WriteLine("?? unplaced docs "+Name); }
}
class P {
 static string dir="/dev/shm/r23c-"+Environment.ProcessId;
 static (Dictionary<string,List<BsonDocument>> d,List<string> ix,string err) Up(byte[] b){ var f=dir+"/x.db"; foreach(var x in Directory.GetFiles(dir)) File.Delete(x); File.WriteAllBytes(f,b);
  try{ using var db=new LiteDatabase(new ConnectionString{Filename=f,Upgrade=true}); var res=db.GetCollectionNames().ToDictionary(x=>x,x=>db.GetCollection(x).FindAll().ToList()); var ix=db.GetCollection("$indexes").FindAll().Select(x=>x["collection"].AsString+"."+x["name"].AsString).ToList(); return (res,ix,null); }
  catch(Exception e){ return (null,null,e.GetType().Name+": "+e.Message.Split('\n')[0]+" @"+(e.StackTrace??"").Split('\n').FirstOrDefault()?.Trim()); } }
 static uint RandPage(Src s,Random r)=>(uint)r.Next(s.Pages);
 static T Pick<T>(Random r,IList<T> l)=>l[r.Next(l.Count)];
 static uint Val(Src s,Random r,uint old){ switch(r.Next(6)){ case 0: return uint.MaxValue; case 1: return 0; case 2: return (uint)r.Next(); case 3: return old^(1u<<r.Next(32)); default: return RandPage(s,r);} }
 static void W4(byte[] b,long o,uint v)=>BitConverter.GetBytes(v).CopyTo(b,(int)o); static void W2(byte[] b,long o,int v)=>BitConverter.GetBytes((ushort)v).CopyTo(b,(int)o);
 static uint PickIn(Src s,Random r){ for(;;){ var l=s.Types[Pick(r,new[]{2,3,3,4,4,4,5,5})]; if(l.Count>0)return Pick(r,l);} }
 public const int K=24; static int Cut; static List<(uint p,int o,int idx)> FB; static List<(uint p,int o,int lv,int kl,int dbo)> FN;
 static uint LastP; static string Damage(Src s,Random r,ref byte[] b,int k,uint? same){ uint p=same??PickIn(s,r); LastP=p; if(same!=null&&k is 4 or 5 or 6 or 7 or 8){ var bs=s.Blocks.Where(x=>x.p==p).ToList(); var ns=s.Nodes.Where(x=>x.p==p).ToList(); if(bs.Count>0) FB=bs; if(ns.Count>0) FN=ns; } else { FB=s.Blocks; FN=s.Nodes; }  long a=p*4096L; int t=b[a+4];
  switch(k){
   case 0: { var v=r.Next(3)==0?r.Next(256):r.Next(6); b[a+4]=(byte)v; return $"type p{p} {t}->{v}"; }
   case 1: { int o=r.Next(2)==0?5:9; var v=Val(s,r,BitConverter.ToUInt32(b,(int)a+o)); W4(b,a+o,v); return $"pagelink p{p}(t{t})+{o}->{v}"; }
   case 2: { int c=BitConverter.ToUInt16(b,(int)a+13); int v=r.Next(4) switch{0=>c+1,1=>Math.Max(0,c-1),2=>r.Next(65536),_=>c^(1<<r.Next(16))}; W2(b,a+13,v); return $"count p{p}(t{t}) {c}->{v}"; }
   case 3: { int v=r.Next(65536); W2(b,a+15,v); return $"free p{p}->{v}"; }
   case 4: case 5: { var x=Pick(r,FB??s.Blocks); long o=x.p*4096L+x.o; int w=r.Next(3); if(w==0){ var v=r.Next(2)==0?Pick(r,s.Blocks).idx:r.Next(65536); W2(b,o,v); return $"blockidx {x}->{v}"; } if(w==1){ var v=r.Next(2)==0&&s.Types[5].Count>0?Pick(r,s.Types[5]):Val(s,r,s.U(o+2)); W4(b,o+2,v); return $"blockext {x} {s.U(o+2)}->{v}"; } { int c=s.S(o+6); var v=r.Next(3) switch{0=>c^(1<<r.Next(16)),1=>r.Next(4096),_=>c+r.Next(-9,10)}; W2(b,o+6,v); return $"blocklen {x} {c}->{(ushort)v}"; } }
   case 6: case 7: { var x=Pick(r,FN??s.Nodes); long o=x.p*4096L+x.o; int w=r.Next(8); if(w==0){ var v=r.Next(200); W2(b,o,v); return $"nodeidx {x}->{v}"; } if(w==1){ var v=(byte)r.Next(r.Next(2)==0?256:33); b[o+2]=v; return $"nodelv {x}->{v}"; } if(w==2){ var v=(byte)r.Next(r.Next(2)==0?256:4); b[o+3]=v; return $"nodeslot {x}->{v}"; } if(w==3){ var v=r.Next(2)==0?r.Next(65536):x.kl+r.Next(-3,4); W2(b,o+16,v); return $"nodekl {x}->{(ushort)v}"; } if(w==4){ var v=(byte)r.Next(r.Next(2)==0?256:14); b[o+18]=v; return $"nodekt {x}->{v}"; } if(w==5&&x.kl>0){ b[o+19+r.Next(x.kl)]^=(byte)(1<<r.Next(8)); return $"nodekey {x}"; }
      var y=Pick(r,s.Blocks); W4(b,o+x.dbo,y.p); W2(b,o+x.dbo+4,y.idx); return $"nodedata {x}->{y.p}:{y.idx}"; }
   case 8: { var x=Pick(r,FN??s.Nodes); var y=Pick(r,s.Nodes); long o=x.p*4096L+x.o+x.dbo+6+12*r.Next(x.lv)+6*r.Next(2); if(r.Next(3)==0) W4(b,o,Val(s,r,s.U(o))); else { W4(b,o,y.p); W2(b,o+4,s.S(y.p*4096L+y.o)); } return $"nodelink {x}+{o-x.p*4096L-x.o}->{y.p}"; }
   case 9: Array.Clear(b,(int)a,4096); return $"zero p{p}(t{t})";
   case 10: { int z=Pick(r,new[]{512,512,1024,2048}); int o=r.Next(4096/z)*z; Array.Clear(b,(int)a+o,z); return $"zerosec p{p}(t{t})+{o}/{z}"; }
   case 11: { var q=PickIn(s,r); var x=b.AsSpan((int)a,4096).ToArray(); Buffer.BlockCopy(b,(int)q*4096,b,(int)a,4096); x.CopyTo(b,(int)q*4096); return $"swap p{p}(t{t}) p{q}(t{b[a+4]})"; }
   case 12: { if((p+1)*4096L>s.Old.Length) goto case 13; Buffer.BlockCopy(s.Old,(int)a,b,(int)a,4096); return $"stale p{p}(t{t}->{b[a+4]})"; }
   case 13: { var q=PickIn(s,r); Buffer.BlockCopy(b,(int)q*4096,b,(int)a,4096); if(r.Next(40)==0){ W4(b,a,p); return $"dupren p{p}(t{t}) from p{q}(t{b[a+4]})"; } return $"dup p{p}(t{t}) from p{q}(t{b[a+4]})"; }
   case 14: { int c=b[101]; int o=r.Next(4)==0?101:102+r.Next(c*10); b[o]^=(byte)(1<<r.Next(8)); return $"headerlist +{o}"; }
   case 15: { var q=Pick(r,s.Types[2]); int o=r.Next(25,25+14+6+r.Next(4)*30); b[q*4096+o]=r.Next(3)==0?(byte)r.Next(256):(byte)(b[q*4096+o]^(1<<r.Next(8))); return $"colpage p{q}+{o}"; }
   case 16: { int o=r.Next(256); var g=new byte[16]; r.NextBytes(g); g.CopyTo(b,(int)a+o*16); if(o<255) b[a+o*16+16+r.Next(16)]^=(byte)(1<<r.Next(8)); return $"garble p{p}(t{t})+{o*16}"; }
   case 17: { int o=r.Next(4096); b[a+o]^=(byte)(1<<r.Next(8)); return $"bit p{p}(t{t})+{o}"; }
   case 18: { int cut=r.Next(1,Math.Max(2,s.Pages/4)); Cut=cut; return $"trunc {cut}"; }
   case 19: { int x=r.Next(8)*512,y=r.Next(8)*512; var m=b.AsSpan((int)a+x,512).ToArray(); Buffer.BlockCopy(b,(int)a+y,b,(int)a+x,512); m.CopyTo(b,(int)a+y); return $"secswap p{p}(t{t}) {x} {y}"; }
   case 20: { if((p+1)*4096L>s.Old.Length) goto case 13; int x=r.Next(8)*512,z=r.Next(1,5)*512; z=Math.Min(z,4096-x); Buffer.BlockCopy(s.Old,(int)a+x,b,(int)a+x,z); return $"torn-old p{p}(t{t}->{s.Old[a+4]})+{x}/{z}"; }
   case 21: { Array.Clear(b,(int)a,25); return $"zerohead p{p}(t{t})"; }
   case 22: { if(s.Types[5].Count<2) goto case 1; var x=Pick(r,s.Types[5]); var y=Pick(r,s.Types[5]); W4(b,x*4096L+(r.Next(2)==0?5:9),y); return $"extlink p{x}->{y}"; }
   default: { var q=PickIn(s,r); int x=r.Next(8)*512; Buffer.BlockCopy(b,(int)q*4096+x,b,(int)a+x,512); return $"secdup p{p}(t{t})<-p{q}(t{s.T(q)})+{x}"; }
  } }
 static void Main(string[] a){ Directory.CreateDirectory(dir); try{ Run(a);} finally{ Directory.Delete(dir,true);} }
 static IEnumerable<(string,byte[])> Sys(Src s,Random r){ foreach(var t in new[]{3,4,5}) foreach(var p in s.Types[t].OrderBy(x=>r.Next()).Take(t==5?1:3)){ int a=(int)p*4096;
   byte[] N(Action<byte[]> f){ var b=(byte[])s.B.Clone(); f(b); return b; }
   for(int x=0;x<8;x++){ int X=x*512; yield return ($"zs p{p}(t{t})+{X}",N(b=>Array.Clear(b,a+X,512))); if(a+4096<=s.Old.Length) yield return ($"olds p{p}(t{t}<-{s.Old[a+4]})+{X}",N(b=>Buffer.BlockCopy(s.Old,a+X,b,a+X,512)));
     for(int k=0;k<4;k++){ int o=r.Next(512); yield return ($"tail p{p}(t{t})+{X+o}/{512-o}",N(b=>Array.Clear(b,a+X+o,512-o))); }
     for(int y=x+1;y<8;y++){ int Y=y*512; yield return ($"secswap1 p{p}(t{t}) {X} {Y}",N(b=>{ Buffer.BlockCopy(s.B,a+X,b,a+Y,512); Buffer.BlockCopy(s.B,a+Y,b,a+X,512); })); }
     yield return ($"zfrom p{p}(t{t})+{X}",N(b=>Array.Clear(b,a+X,4096-X))); yield return ($"zto p{p}(t{t})+{X}",N(b=>Array.Clear(b,a,X))); }
   for(int o=0;o<17;o++) for(int k=0;k<3;k++){ int bit=r.Next(8),O=o; yield return ($"hbit p{p}(t{t})+{o}^{bit}",N(b=>b[a+O]^=(byte)(1<<bit))); }
   for(int ty=0;ty<6;ty++){ int T=ty; if(ty!=t) yield return ($"type1 p{p}(t{t})->{ty}",N(b=>b[a+4]=(byte)T)); }
   for(int k=0;k<40;k++){ int o=r.Next(256),q=r.Next(16); var g=new byte[16]; r.NextBytes(g); yield return ($"garb p{p}(t{t})+{o*16}",N(b=>{ g.CopyTo(b,a+o*16); if(o<255) b[a+o*16+16+q]^=1; })); }
   foreach(var n in (t==4?s.Blocks.Where(x=>x.p==p).Select(x=>(x.o,8)):t==3?s.Nodes.Where(x=>x.p==p).Select(x=>(x.o,x.dbo+18)):new (int,int)[0]).OrderBy(x=>r.Next()).Take(25)){ int o=n.Item1+r.Next(n.Item2); int v=r.Next(3)==0?r.Next(256):s.B[a+o]^(1<<r.Next(8)); yield return ($"fld p{p}(t{t})+{n.Item1}+{o-n.Item1} {s.B[a+o]}->{v}",N(b=>b[a+o]=(byte)v)); }
  } }
 static IEnumerable<(string,byte[])> Torn(Src s){ foreach(var t in new[]{2,3,4}) foreach(var p in s.Types[t]){ int a=(int)p*4096; if(a+4096>s.Old.Length||s.Old[a+4]!=t) continue;
   byte[] N(int x,int l){ var b=(byte[])s.B.Clone(); Buffer.BlockCopy(s.Old,a+x,b,a+x,l); return b; }
   for(int x=0;x<8;x++){ yield return ($"stalesec p{p}(t{t})+{x*512}",N(x*512,512)); if(x>0){ yield return ($"tornto p{p}(t{t})+{x*512}",N(0,x*512)); if(x<7) yield return ($"tornfrom p{p}(t{t})+{x*512}",N(x*512,4096-x*512)); } } } }
 static bool verbose; static int only=-1;
 static void Run(string[] a){ var srcs=Directory.GetFiles(Environment.GetEnvironmentVariable("FILES") ?? "files","*.db").OrderBy(x=>x,StringComparer.Ordinal).Select(x=>new Src(x)).ToList(); int from=int.Parse(a[0]), to=int.Parse(a[1]); double secs=double.Parse(a[2]); verbose=a.Length>3; var sw=System.Diagnostics.Stopwatch.StartNew();
  if(from==-1){ foreach(var s in srcs){ var u=Up(s.B); var miss=u.d==null?-1:s.Docs.Count(x=>!u.d.TryGetValue(x.Col,out var l)||l.Count(d=>BsonSerializer.Serialize(d).SequenceEqual(x.Bytes))!=1); var tot=u.d?.Where(x=>x.Key!="_rebuild_errors").Sum(x=>x.Value.Count); Console.WriteLine($"{s.Name} err={u.err} miss={miss} total={tot}/{s.Docs.Count} rows={(u.d!=null&&u.d.ContainsKey("_rebuild_errors"))} ix={string.Join(",",s.Ix.Where(x=>u.ix!=null&&!u.ix.Contains(x.c+"."+x.f)))}"); if(u.d!=null&&u.d.TryGetValue("_rebuild_errors",out var e)) foreach(var x in e) Console.WriteLine("   "+x["message"].AsString); } return; }
  if(from>=1000000){ int sd=from-1000000; int num=0; for(int q=0;sw.Elapsed.TotalSeconds<secs;q++){ var r=new Random(sd*1000+q); var s=srcs[r.Next(srcs.Count)]; if(s.Pages>120) continue; foreach(var c in Sys(s,r)){ num++; if(a.Length>3&&a[3]!=num.ToString()) continue; if(c.Item2.AsSpan().SequenceEqual(s.B)) continue; Check(srcs,s,c.Item2,num,$"#{sd}.{num} {s.Name} [{c.Item1}]"); if(sw.Elapsed.TotalSeconds>secs) break; } } Console.WriteLine("done "+sw.Elapsed); return; }
  if(from==-2){ int num=0; foreach(var s in srcs.Where(x=>!x.Name.EndsWith("_22")&&!x.Name.EndsWith("_14")&&!x.Name.EndsWith("_6"))) foreach(var c in Torn(s)){ num++; if(a.Length>3&&a[3]!=num.ToString()) continue; if(!c.Item2.AsSpan().SequenceEqual(s.B)) Check(srcs,s,c.Item2,num,$"#T.{num} {s.Name} [{c.Item1}]"); if(sw.Elapsed.TotalSeconds>secs) break; } Console.WriteLine("done "+sw.Elapsed); return; }
  for(int n=from;n<to&&sw.Elapsed.TotalSeconds<secs;n++){ var r=new Random(n); var s=srcs[r.Next(srcs.Count)]; var b=(byte[])s.B.Clone(); int nd=r.Next(3)==0?1:2; var log=new List<string>(); 
   FB=s.Blocks;FN=s.Nodes; var rel=r.Next(2)==0; for(int i=0;i<nd;i++){ log.Add(Damage(s,r,ref b,r.Next(K),i>0&&rel?LastP:null)); }
   if(Cut>0){ b=b[..^(Cut*4096)]; Cut=0; } if(b.AsSpan().SequenceEqual(s.B)) continue;
   Check(srcs,s,b,n,$"#{n} {s.Name} [{string.Join(" + ",log)}]"); } Console.WriteLine("done "+sw.Elapsed); }
 static void Check(List<Src> srcs,Src s,byte[] b,int n,string desc){ { var u=Up(b); if(verbose) File.WriteAllBytes("case.db",b);
   if(u.err!=null){ Console.WriteLine($"ERR 0 {desc} {u.err}"); return; }
   var ch=new HashSet<int>(); bool Hit(long o,int l){ for(long i=o;i<o+l;i++) if(i>=b.Length||b[i]!=s.B[i]) return true; return false; }
   bool Touched(Doc d)=> d.Ext.Count==0?Hit(d.Page*4096L+d.Off+8,d.Len-8):d.Ext.Any(e=>Hit(e*4096L+25,s.S(e*4096L+13)));
   u.d.TryGetValue("_rebuild_errors",out var errs); var msgs=(errs??new()).Select(x=>(m:x["message"].AsString,c:x["collection"].IsNull?null:x["collection"].AsString)).ToList(); var all=string.Join("\n",msgs.Select(x=>x.m));
   var got=new HashSet<string>(); int good=0;
   foreach(var c in u.d) if(c.Key!="_rebuild_errors") foreach(var d in c.Value){ var own=d["own"].IsString?d["own"].AsString:"?"; var bytes=BsonSerializer.Serialize(d);
     if(!s.ByOwn.TryGetValue(own,out var t)){ var old=own.Split('/')[0]; var tc=s.Docs.Where(x=>x.Col==c.Key&&x.Id==d["_id"]).FirstOrDefault(); Console.WriteLine($"WRONG {(tc!=null&&Touched(tc)?"touched":own=="?"?"garbled":"RESURRECTED")} {desc} {c.Key} _id={d["_id"]} own={own} rows={msgs.Count} named={all.Contains("_id "+d["_id"].ToString()+")")}"); continue; }
     if(t.Col!=c.Key){ Console.WriteLine($"FOREIGN {(u.d.Keys.Contains(t.Col)?"":"(renamed?)")} {desc} {own} in {c.Key} rows={msgs.Count} named={all.Contains("_id "+d["_id"].ToString()+")")}"); if(!s.Docs.Any(x=>x.Col==c.Key)&&bytes.SequenceEqual(t.Bytes)){ got.Add(own); good++; } continue; }
     if(!bytes.SequenceEqual(t.Bytes)){ Console.WriteLine($"DIFF {(Touched(t)?"touched":"UNTOUCHED")} {desc} {own} v={d["v"]} rows={msgs.Count} idsame={d["_id"]==t.Id} named={all.Contains(t.Page+":"+t.Index)}"); got.Add(own); continue; }
     if(!got.Add(own)) Console.WriteLine($"DOUBLED {desc} {own}"); else good++; }
   var lost=s.Docs.Where(x=>!got.Contains(x.Own)).ToList(); int sil=0,cnt=0,intact=0; var ex=""; var cx="";
   foreach(var d in lost){ var id=d.Id.ToString(); bool named=System.Text.RegularExpressions.Regex.IsMatch(all,$@"(?<!\d){d.Page}:{d.Index}(?!\d)")|| (id.Length>3&&all.Contains(id.Trim('"'))) || d.Ext.Count>0&&System.Text.RegularExpressions.Regex.IsMatch(all,$@"first page of each:.*(?<!\d){d.Ext[0]}(?!\d)");
     named|=all.Contains("_id "+id+")"); bool counted=msgs.Any(x=>x.m.StartsWith("v4 counted")&&x.m.Contains("`"+d.Col+"`")); if(!named){ if(counted){ cnt++; bool dl=Hit(d.Page*4096L+d.Off,d.Len)||Hit(d.Page*4096L,25), nl=d.Nodes.Where(x=>x.slot==0).All(x=>Hit(x.p*4096L+x.o,x.l)||Hit(x.p*4096L,25)); if(!dl||!nl) cx+=$" {d.Own}@{d.Page}:{d.Index}(block {(dl?"hit":"ok")},node {d.Nodes[0].p}:{d.Nodes[0].o} {(nl?"hit":"ok")})"; } else { sil++; ex+=" "+d.Own+"@"+d.Page+":"+d.Index; } }
     bool ok=!Hit(d.Page*4096L+d.Off,d.Len)&&!Hit(d.Page*4096L,25)&&!d.Ext.Any(e=>Hit(e*4096L,4096))&&d.Nodes.Where(x=>x.slot==0).All(x=>!Hit(x.p*4096L+x.o,x.l)&&!Hit(x.p*4096L,25)); if(ok) intact++; }
   Console.WriteLine($"R {n} good={good} lost={lost.Count} intact={intact} count={cnt} {desc}");
   if(cx!="") Console.WriteLine($"COUNTONLY {desc} {cx}");
   if(sil>0) Console.WriteLine($"SILENT {sil} {desc} rows={msgs.Count} {ex}");
   foreach(var x in s.Ix) if(u.d.ContainsKey(x.c)&&!u.ix.Contains(x.c+"."+x.f)&&!all.Contains(x.f+"`")&&!all.Contains("ndex")) Console.WriteLine($"INDEXLOST {desc} {x}");
   if(verbose) foreach(var d in lost) Console.WriteLine($"   LOST {d.Own} {d.Page}:{d.Index} off {d.Off} len {d.Len} ext {string.Join(",",d.Ext)} nodes {string.Join(" ",d.Nodes)}");
   if(verbose) foreach(var m in msgs) Console.WriteLine("   "+m.c+" | "+m.m);
  } }
}
