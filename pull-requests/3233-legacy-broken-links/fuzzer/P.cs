using System; using System.Collections.Generic; using System.Collections.Concurrent; using System.IO; using System.IO.Compression; using System.Linq; using System.Text; using System.Threading; using System.Diagnostics;
using LiteDB; using LiteDB.Engine; using LiteDB.Tests;
namespace LiteDB.Tests { static class V7Image { public const int PageSize=4096,PrevPage=5,NextPage=9,ItemCount=13; public const uint None=uint.MaxValue; } }
static partial class P {
  static byte[] corpus;
  static BsonDocument Doc(int i,string from,int size)=>new BsonDocument{["_id"]=i,["from"]=from,["text"]=new string('x',size)};
  static BsonValue Key(int kind,int i,int len){ switch(kind){case 0:return i;case 1:return i.ToString("0000")+new string('k',len);case 2:return i+0.5;case 3:return new BsonDocument{["a"]=i,["b"]=new string('q',len)};case 5:return (long)i*100000000000L;case 6:return i==1?decimal.MaxValue:i==2?decimal.MinValue:(decimal)i/3;case 7:return i==1?double.NaN:i==2?7.9228162514264338E28:i==3?-7.9228162514264338E28:i==4?double.PositiveInfinity:i==5?1e300:i*1.1;case 8:return new DateTime(i==1?0:i==2?DateTime.MaxValue.Ticks/10000*10000:638000000000000000+i*10000000L*1800,DateTimeKind.Utc);case 9:return Enumerable.Repeat((byte)i,12+len/2).ToArray();case 10:return new Guid(Enumerable.Repeat((byte)i,16).ToArray());case 11:return new BsonArray{i,new BsonArray{new string('z',len/2)},new BsonDocument{["A"]=1,["b"]=BsonValue.Null}};case 12:return new BsonDocument{["a"]=new BsonDocument{["b"]=new BsonDocument{["c"]=new BsonArray{i}}}};default:return i%2==0?(BsonValue)i:i.ToString("0000")+new string('k',len*(i%5)/4);} }
  static byte[] Base(Random r){
    if(corpus!=null&&r.Next(25)==0) return (byte[])corpus.Clone();
    var b=new V7Builder{Rnd=r,IsOrdered=r.Next(4)==0}; if(r.Next(5)==0)b.SecondIndex="name=$.from"; if(r.Next(8)==0)b.Leftover=9999;
    int cols=r.Next(1,4);
    for(int c=0;c<cols;c++){ int n=r.Next(3)==0?r.Next(0,6):r.Next(8,70), kind=r.Next(14), len=r.Next(3)==0?r.Next(0,30):r.Next(200,480), size=r.Next(4)==0?r.Next(0,3000):r.Next(0,60), big=r.Next(5)==0?1:r.Next(2,30);
      b.Add(c==0&&r.Next(10)==0?"_chunks":"c"+c, Enumerable.Range(1,n).Select(i=>new BsonDocument{["_id"]=Key(kind,i,len),["from"]="c"+c,["text"]=new string('x', i%big==0 ? (r.Next(2)==0? 4071*r.Next(1,3)-60-len+r.Next(140) : r.Next(4000,13000)):size)}).ToArray()); }
    b.Build(); return b.ToArray(); }
  static void S(byte[] f,int o,uint v)=>BitConverter.GetBytes(v).CopyTo(f,o);
  static void S2(byte[] f,int o,int v)=>BitConverter.GetBytes((ushort)v).CopyTo(f,o);
  static ushort U2(byte[] f,int o)=>BitConverter.ToUInt16(f,o); static uint U4(byte[] f,int o)=>BitConverter.ToUInt32(f,o);
  static uint RandPage(Random r,int pages)=> r.Next(6) switch{0=>uint.MaxValue,1=>(uint)r.Next(),2=>0,3=>(uint)(pages-1+r.Next(3)),_=>(uint)r.Next(pages)};
  static int Ext(Random r)=>r.Next(7) switch{0=>0,1=>0xffff,2=>r.Next(4030,4100),3=>r.Next(500,520),4=>r.Next(1,8),5=>r.Next(65536),_=>r.Next(0,4096)};
  // item starts
  static List<int> Items(byte[] f,int p){ var l=new List<int>(); int t=f[p+4],n=U2(f,p+13),o=25; for(int i=0;i<n&&o+19<4096;i++){ l.Add(o); if(t==3)o+=19+U2(f,p+o+16)+6+f[p+o+2]*12; else if(t==4)o+=8+U2(f,p+o+6); else break;} l.Add(Math.Min(o,4090)); return l;}
  static string Damage(Random r,byte[] f,int page){ int p=page*4096,t=f[p+4],pages=f.Length/4096; var it=(t==3||t==4)?Items(f,p):new List<int>{25}; int o=r.Next(2)==0?it[r.Next(Math.Max(1,it.Count-1))]:it[r.Next(3)==0?Math.Max(0,it.Count-2):0];
    int a=r.Next(24); 
    switch(a){
      case 0: Array.Clear(f,p,r.Next(3)==0?r.Next(1,60):25); break;
      case 1: f[p+4]=(byte)(r.Next(4)==0?r.Next(256):r.Next(7)); break;
      case 2: S2(f,p+13,r.Next(3)==0?Ext(r):U2(f,p+13)+r.Next(-2,3)); break;
      case 3: S(f,p,RandPage(r,pages)); break;
      case 4: case 5: case 6: if(t==3){ if(r.Next(2)==0)f[p+o+2]=(byte)(new[]{0,1,2,31,32,33,255,r.Next(256)}[r.Next(8)]); if(r.Next(3)>0)S2(f,p+o+16,Ext(r)); if(r.Next(4)==0)f[p+o+18]=(byte)r.Next(256);} else if(t==4){ if(r.Next(2)==0)S2(f,p+o+6,Ext(r)); if(r.Next(3)==0&&o<4080)S(f,p+o+8,(uint)Ext(r)); if(r.Next(3)==0)S(f,p+o+2,RandPage(r,pages)); if(r.Next(4)==0)S2(f,p+o,r.Next(4)); } else if(t==2){ S(f,p+25,(uint)(r.Next(2)==0?r.Next(0,300):r.Next())); } else {S(f,p+5+4*r.Next(2),RandPage(r,pages));} break;
      case 7: { int n=r.Next(1,40); for(int i=0;i<n;i++) f[p+4095-i]=(byte)r.Next(256); break; } // tail random
      case 8: { int n=r.Next(1,30); var v=(byte)(r.Next(2)==0?255:r.Next(256)); for(int i=0;i<n;i++) f[p+4095-i]=v; if(r.Next(2)==0)f[p+4095-r.Next(n)]=(byte)r.Next(3); if(r.Next(2)==0)f[p+4095-r.Next(Math.Min(n,4))]=0; break; }
      case 9: { int s=r.Next(8)*512; if(r.Next(2)==0)Array.Clear(f,p+s,512); else for(int i=0;i<512;i++)f[p+s+i]=(byte)r.Next(256); break; }
      case 10: { int s=r.Next(256)*16; for(int i=0;i<16;i++)f[p+s+i]=(byte)r.Next(256); break; }
      case 11: { int q=r.Next(2,Math.Max(3,pages)); if(q<pages){ int s=r.Next(2)==0?0:r.Next(8)*512, n=r.Next(2)==0?4096-s:512; Buffer.BlockCopy(f,q*4096+s,f,p+s,n);} break; }
      case 12: { int q=r.Next(2,Math.Max(3,pages)); if(q<pages){ var x=new byte[4096]; Buffer.BlockCopy(f,p,x,0,4096); Buffer.BlockCopy(f,q*4096,f,p,4096); Buffer.BlockCopy(x,0,f,q*4096,4096);} break; }
      case 13: case 14: if(t==3&&o<4000){ int k=o+19+U2(f,p+o+16)+6*r.Next(3); if(k<4090){S(f,p+k,RandPage(r,pages)); if(r.Next(2)==0)S2(f,p+k+4,r.Next(3)==0?r.Next(65536):r.Next(12));}} else if(t==5) S(f,p+5+4*r.Next(2),RandPage(r,pages)); else if(t==2){ int nl=(int)Math.Min(240,U4(f,p+25)); int s=25+4+nl+12+4+3+1+6*r.Next(2); S(f,p+s,RandPage(r,pages)); if(r.Next(2)==0)S2(f,p+s+4,r.Next(6)); } else f[p+r.Next(4096)]=(byte)r.Next(256); break;
      case 15: { int e=it[^1]; for(int i=0;i<r.Next(1,30)&&e+i<4096;i++) f[p+e+i]=(byte)r.Next(256); break; } // behind last
      case 16: { int d=r.Next(1,30), s=r.Next(25,4000); if(r.Next(2)==0)Buffer.BlockCopy(f,p+s,f,p+s+d,4096-s-d); else Buffer.BlockCopy(f,p+s+d,f,p+s,4096-s-d); break; } // shift
      case 20: { int o2=t==4?it[^1]:r.Next(4060,4090); if(o2+6<4096){S2(f,p+o2,r.Next(12)); S(f,p+o2+2,r.Next(3)>0?uint.MaxValue:RandPage(r,pages)); if(o2+8<=4096)S2(f,p+o2+6,r.Next(3)==0?Ext(r):r.Next(0,12)); if(o2+12<=4096&&r.Next(2)==0)S(f,p+o2+8,(uint)r.Next(12));} break; }
      case 21: case 22: { var xs=Enumerable.Range(2,pages-2).Where(x=>f[x*4096+4]==5&&U2(f,x*4096+13)<(a==21?150:5000)).ToList(); if(xs.Count==0)break; int x=xs[r.Next(xs.Count)]; f[x*4096+4]=(byte)r.Next(0,7); int c=r.Next(2,5); if(c<pages&&f[c*4096+4]==2&&r.Next(3)>0){ int nl=(int)Math.Min(240,U4(f,c*4096+25)); S(f,c*4096+25+4+nl+12+4+3+1+6*r.Next(2),(uint)x);} else if(t==3&&o<4000){int k=o+19+U2(f,p+o+16)+6*r.Next(3); if(k<4090)S(f,p+k,(uint)x);} break; }
      case 23: { int q=r.Next(2,6); if(q<pages&&f[q*4096+4]==2){ for(int i=0;i<r.Next(4,30);i++)f[q*4096+25+i]=(byte)r.Next(256); if(r.Next(2)==0)S(f,59,(uint)Math.Max(1,q-1)); else if(r.Next(2)==0)f[101]=0; } break; }
      case 17: f[p+r.Next(4096)]^=(byte)(1<<r.Next(8)); break;
      case 18: for(int i=0;i<4;i++) f[p+25+r.Next(80)]=(byte)r.Next(256); break;
      default: { int s=r.Next(3); if(s==0)Array.Clear(f,p,4096); else if(s==1) for(int i=0;i<25;i++)f[p+i]=(byte)r.Next(256); else Array.Clear(f,p+r.Next(4096/2),2000); break; }
    } return page+"/"+t+":"+a; }
  public static byte[] Make(int seed,out string what){ var r=new Random(seed); var f=Base(r); int pages=f.Length/4096; int n=r.Next(1,5); var d=new List<string>();
    int mode=r.Next(3); int start=r.Next(2,pages); var type=0; if(mode==1){ var ix=Enumerable.Range(2,pages-2).Where(x=>f[x*4096+4]==3).ToList(); if(ix.Count>0)start=ix[r.Next(ix.Count)]; type=3; }
    for(int i=0;i<n;i++){ int pg=mode==2?r.Next(2,pages):Math.Min(pages-1,start+i*(r.Next(4)==0?2:1)); d.Add(Damage(r,f,pg)); }
    int h=r.Next(14); if(h==0){S(f,59,RandPage(r,pages)); d.Add("last");} if(h==1){S(f,59,(uint)Math.Max(0,pages-1-r.Next(1,6))); d.Add("lastlow");} if(h==2){f[4095]=1;d.Add("flag");} if(h==3){ f[25+27+1+12+36+r.Next(80)]=(byte)r.Next(256); d.Add("hdr"); } if(h==4){ // journal
      int k=r.Next(1,6); var g=new byte[f.Length+(k+1)*4096]; f.CopyTo(g,0); var ids=Enumerable.Range(0,k).Select(_=>r.Next(2,pages)).OrderByDescending(x=>x).ToList(); ids.Add(0); for(int i=0;i<=k;i++)Buffer.BlockCopy(f,ids[i]*4096,g,f.Length+i*4096,4096); if(r.Next(2)==0)g[4095]=1; if(r.Next(3)==0)S(g,f.Length+r.Next(k+1)*4096,RandPage(r,pages)); if(r.Next(3)==0)S(g,59,(uint)r.Next(pages+4)); f=g; d.Add("journal"); }
    if(h==5){ Array.Resize(ref f,f.Length-4096*r.Next(1,Math.Min(5,pages-2)>1?Math.Min(5,pages-2):2)); d.Add("trunc"); }
    what=string.Join(" ",d); return f; }
  public static (int docs,List<FileReaderError> errs) Read(byte[] f){ var e=new List<FileReaderError>(); int n=0; using var s=new MemoryStream(f); using var rd=new FileReaderV7(new EngineSettings{DataStream=s},e); rd.Open(); rd.GetPragmas(); foreach(var c in rd.GetCollections()){ foreach(var i in rd.GetIndexes(c)){} foreach(var d in rd.GetDocuments(c)){n++; BsonSerializer.Serialize(d);} } return (n,e); }
  static byte[] Up(byte[] f,out string res){ var dir=Directory.CreateTempSubdirectory("r22b").FullName; try{ var p=dir+"/o.db"; File.WriteAllBytes(p,f); using var db=new LiteDatabase(new ConnectionString{Filename=p,Upgrade=true}); res="";var nm=db.GetCollectionNames().ToList(); res+="n="+nm.Count+" "+new FileInfo(p).Length+" "; res+=string.Join(",",db.GetCollectionNames().Select(x=>x+"="+db.GetCollection(x).Count())); foreach(var x in db.GetCollection("_rebuild_errors").FindAll().Take(8)) res+="\n   "+x["message"].AsString; return null; } finally{Directory.Delete(dir,true);} }
  static void Report(string n,byte[] f){ foreach(var up in new[]{false,true}){ try{ if(up){Up(f,out var s);Console.WriteLine($"{n} upgrade ok {s}");} else {var x=Read(f);Console.WriteLine($"{n} reader ok docs={x.docs} errs={x.errs.Count}");} }catch(Exception ex){Console.WriteLine($"{n} {(up?"UPGRADE":"READER")} THROWS "+string.Join("\n",ex.ToString().Split('\n').Take(9)));} } }
  static void Directed(){
    // 1: data page, last 11 bytes damaged: index, FFFFFFFF, length 1..3
    foreach(var (pos,len) in new[]{(4085,3),(4085,1),(4086,2),(4087,1),(4088,0),(4084,3)}){ var b=new V7Builder(); 
      var d0=Doc(1,"c",0); int pad=pos-25-8-BsonSerializer.Serialize(d0).Length; var rows=b.Add("rows",Doc(1,"c",pad),Doc(2,"c",10),Doc(3,"c",10)); b.Build(); var f=b.ToArray(); int p=(int)rows[0].Page*4096;
      Console.WriteLine("last block ends at "+(25+8+rows[0].Document.Length)); f[p+pos]=9;f[p+pos+1]=0; S(f,p+pos+2,uint.MaxValue); if(pos+8<=4096)S2(f,p+pos+6,len); Report($"tail {pos}/{len}",f); }
    // 2: tail link of collection leads to a one page extend remainder whose type became 3
    foreach(var sameCol in new[]{true,false}){ var b=new V7Builder(); int empty=BsonSerializer.Serialize(Doc(1,"c",0)).Length; var a=b.Add("a",Enumerable.Range(1,5).Select(i=>Doc(i,"c",i==2&&sameCol?4071-empty+50:10)).ToArray()); var c=b.Add("b",Enumerable.Range(1,5).Select(i=>Doc(i,"c",i==2?4071-empty+50:10)).ToArray()); b.Build(); var f=b.ToArray(); var e=(sameCol?a:c)[1]; uint second=U4(f,(int)e.Extend*4096+9);
      f[second*4096+4]=3; int cp=(int)b.CollectionPage(sameCol?0:1)*4096; int nl=(int)U4(f,cp+25); int tail=25+4+nl+12+4+3+1+6; S(f,cp+tail,second); Report("flip type3+tail link same="+sameCol,f); }
    // 3: last page number too low + collection page behind it with lost start
    { var h=new V7Builder(); h.Add("a",Doc(1,"a",10)); h.Build(); Report("healthy",h.ToArray()); var b=new V7Builder(); b.Add("a",Doc(1,"a",10)); b.Add("b",Doc(1,"b",10)); b.Build(headerEntries:1); var f=b.ToArray(); S(f,59,2); int cp=3*4096; for(int i=25;i<29;i++)f[cp+i]=0xEE; Report("lost name behind end (length only)",f); for(int i=25;i<41;i++)f[cp+i]=0xEE; Report("lost name behind end",f); }
  }
  static int Main(string[] a){ if(a[0][0]=='q') return QMain(a);  if(a[0]=="h"){ for(int i=0;i<3000;i++){ var f=Base(new Random(i)); var x=Read(f); if(x.errs.Any(e=>!e.Message.Contains("has no previous")&&!e.Message.Contains("has no next")))Console.WriteLine(i+" "+x.docs+" "+x.errs[0].Message);} return 0;} using(var z=ZipFile.OpenRead(Environment.GetEnvironmentVariable("LITEDB_ARTIFACTS_DIR")+"/compatibility/fixtures/litedb-4.1.4-plain.zip"))using(var s=z.Entries.Single().Open()){var m=new MemoryStream();s.CopyTo(m);corpus=m.ToArray();}
    Console.WriteLine("corpus pages "+corpus.Length/4096);
    if(a[0]=="d"){Directed();return 0;}
    if(a[0]=="one"){ var f=Make(int.Parse(a[1]),out var w); Console.WriteLine(w); Report("seed "+a[1],f); return 0; }
    int from=int.Parse(a[1]), secs=int.Parse(a[2]); long n=0,docs=0; int next=from; var sw=Stopwatch.StartNew(); var sigs=new ConcurrentDictionary<string,(int c,int seed,string w)>(); var slow=new ConcurrentBag<(long,int)>();
    var ts=Enumerable.Range(0,4).Select(_=>{var t=new Thread(()=>{ while(sw.Elapsed.TotalSeconds<secs){ int sd=Interlocked.Increment(ref next); string w="make"; var q=Stopwatch.StartNew(); try{ var f=Make(sd,out w); if(a[0]=="up")Up(f,out string _);else Interlocked.Add(ref docs,Read(f).docs);} catch(Exception ex){ var st=ex.StackTrace?.Split('\n').Where(x=>x.Contains("LiteDB")||x.Contains("at P.")).Take(3).Select(x=>x.Trim()); var k=ex.GetType().Name+" "+(ex is LiteException?ex.Message.Substring(0,Math.Min(50,ex.Message.Length)):"")+" | "+string.Join(" < ",st??new string[0]); sigs.AddOrUpdate(k,(1,sd,w),(_,o)=>(o.c+1,o.seed,o.w)); } Interlocked.Increment(ref n); if(q.ElapsedMilliseconds>5000)slow.Add((q.ElapsedMilliseconds,sd)); } },64<<20);t.Start();return t;}).ToList(); ts.ForEach(t=>t.Join());
    Console.WriteLine($"cases {n} docs {docs} seeds {from}..{next}"); foreach(var s in sigs.OrderByDescending(x=>x.Value.c))Console.WriteLine($"{s.Value.c}x seed {s.Value.seed} [{s.Value.w}] {s.Key}"); foreach(var s in slow.OrderByDescending(x=>x.Item1).Take(5))Console.WriteLine("slow "+s); return 0; }
}
