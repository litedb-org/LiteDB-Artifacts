using LiteDB; using System; using System.IO; using System.Linq; using System.Collections.Generic;
class Crash:IOException{ public Crash():base("crash"){} }
class Disk:FileDiskService,IDiskService{ public int Left=int.MaxValue; public bool Dead; public int JPart=-1; public string At=""; public bool NoClear; long Start; string F; public string Trace="";
 public Disk(string f):base(f,new LiteDB.FileOptions{Journal=true}){F=f;}
 void Op(string n){ if(Dead) throw new Crash(); if(Left--<=0){ Dead=true; At=n; base.Flush(); throw new Crash(); } }
 void IDiskService.WritePage(uint id,byte[] b){ Op("page"+(id==0?(b[4095]==1?"H1":"H0"):"")); base.WritePage(id,b); }
 void IDiskService.WriteJournal(ICollection<byte[]> p,uint last){ Op("journal"); if(Left<int.MaxValue/2&&JPart>=0&&Left<=0&&p.Count>0){ base.WriteJournal(p.Take(JPart%p.Count).ToList(),last); /* length of the whole journal is set first */ SetLength((last+1L+p.Count)*4096); Dead=true; At="journalpart"; throw new Crash(); } base.WriteJournal(p,last); }
 void IDiskService.ClearJournal(uint last){ if(NoClear){ Dead=true; At="noclear"; base.Flush(); throw new Crash(); } Op("clear"); base.ClearJournal(last); }
}
static class P{ public static List<string> Dump(LiteEngine e){ var l=new List<string>(); foreach(var c in e.GetCollectionNames().OrderBy(x=>x,StringComparer.Ordinal)) foreach(var d in e.Find(c,Query.All()).ToList()) l.Add("D "+c+" "+Canon.S(d)); l.Sort(StringComparer.Ordinal); return l; }
 static BsonDocument Doc(Random r,int id){ int n=r.Next(8)==0?r.Next(3000,30000):r.Next(3)==0?r.Next(800,3500):r.Next(10,200); var b=new byte[n]; r.NextBytes(b); return new BsonDocument(new Dictionary<string,BsonValue>{["_id"]=id,["s"]="v"+r.Next(100000),["n"]=r.Next(50),["d"]=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(r.Next()),["data"]=b}); }
 static void Do(LiteEngine e,Random r,string[] cs){ var c=cs[r.Next(cs.Length)]; int k=r.Next(12); var ids=e.Find(c,Query.All()).Select(x=>x["_id"].AsInt32).ToList(); int mx=ids.Count==0?0:ids.Max();
  int m=new[]{1,3,20,60}[r.Next(4)];
  if(k<4||ids.Count<3){ e.Insert(c,Enumerable.Range(mx+1,m).Select(i=>Doc(r,i)).ToList()); }
  else if(k<8){ e.Update(c,ids.OrderBy(_=>r.Next()).Take(m).Select(i=>Doc(r,i)).ToList()); }
  else if(k<10){ var x=ids[r.Next(ids.Count)]; e.Delete(c,r.Next(2)==0?Query.EQ("_id",x):Query.LT("_id",x)); }
  else if(k==10){ if(!e.EnsureIndex(c,"n",false)) e.DropIndex(c,"n"); }
  else { if(r.Next(3)==0) e.DropCollection(c); else e.UserVersion=(ushort)r.Next(1000); } }
 static void Main0(string[] a){ var dir=a[0]; Directory.CreateDirectory(dir); int from=int.Parse(a[1]),to=int.Parse(a[2]); string mode=a[3]; var stat=new SortedDictionary<string,int>(); var sw=System.Diagnostics.Stopwatch.StartNew();
  for(int s0=from;s0<to;s0++){ int s=s0; var th=new System.Threading.Thread(()=>{ try{ One(s,dir,mode,stat); }catch(Exception x){ lock(stat) stat["seed failed "+x.GetType().Name]=stat.GetValueOrDefault("seed failed "+x.GetType().Name)+1; } },64<<20){IsBackground=true}; th.Start(); if(!th.Join(1500)) lock(stat) stat["seed hangs in v4"]=stat.GetValueOrDefault("seed hangs in v4")+1; if(stat.GetValueOrDefault("seed hangs in v4")>6) break; if(sw.Elapsed.TotalSeconds>45){ Console.WriteLine("up to "+s); break; } }
  foreach(var x in stat) Console.WriteLine(x); Environment.Exit(0); }
 static void One(int s,string dir,string mode,SortedDictionary<string,int> stat){ { var r=new Random(s); var f=dir+"/w"+s+".db"; File.Delete(f); string pw=mode!="chain"&&s%5==0?"pw":null; var cs=new[]{"aa","bb","cc"}.Take(r.Next(1,4)).ToArray();
   using(var e=new LiteEngine(new Disk(f),pw)) for(int i=r.Next(2,15);i>0;i--) Do(e,r,cs);
   int rounds=r.Next(1,5); string chain="";
   for(int q=0;q<rounds;q++){ var d=new Disk(f); LiteEngine e=null; List<string> prev=null; bool crashed=false; string err=null;
     try{ e=new LiteEngine(d,pw); prev=Dump(e); for(int i=q==0?0:r.Next(0,3);i>0;i--){ Do(e,r,cs); prev=Dump(e); } }catch(Exception x){ stat["v4 broken by earlier crash"]=stat.GetValueOrDefault("v4 broken by earlier crash")+1; try{e?.Dispose();}catch{} break; }
     int len=(int)(new FileInfo(f).Length/4096); 
     for(int t=0;t<20&&!crashed&&err==null;t++){ prev=Dump(e); if(mode=="chain"&&q==0){ d.NoClear=true; } else if(r.Next(4)==0){ d.JPart=r.Next(1000); d.Left=1; } else { d.JPart=-1; d.Left=r.Next(2)==0?r.Next(1,6):r.Next(1,60); }
       try{ Do(e,r,cs); d.Left=int.MaxValue; }catch(Crash){ crashed=true; }catch(Exception x){ if(d.Dead) crashed=true; else err=x.Message; } }
     try{e.Dispose();}catch{} if(err!=null){ stat["v4 error "+err]=stat.GetValueOrDefault("v4 error "+err)+1; break; } if(!crashed) break;
     chain+="+"+d.At; var o=$"{dir}/s{s:00000}_{q}.db"; File.Copy(f,o,true); File.WriteAllLines(o+".prev",prev); File.WriteAllText(o+".at",chain); if(pw!=null) File.WriteAllText(o+".pw",pw);
     var g=dir+"/v"+s+".db"; File.Copy(f,g,true); List<string> v4; try{ using var e2=new LiteEngine(new Disk(g),pw); v4=Dump(e2); }catch(Exception x){ v4=new List<string>{"THROW "+x.Message.Split('\n')[0]}; } File.WriteAllLines(o+".v4",v4);
     // the same version goes on: a file after its own repair
     if(v4.Count==0||!v4[0].StartsWith("THROW")) try{ using(var e3=new LiteEngine(new Disk(g),pw)){ Do(e3,r,cs); v4=Dump(e3);} var o2=$"{dir}/t{s:00000}_{q}.db"; File.Copy(g,o2,true); File.WriteAllLines(o2+".prev",v4); File.WriteAllLines(o2+".v4",v4); File.WriteAllText(o2+".at",chain+"+goeson"); if(pw!=null) File.WriteAllText(o2+".pw",pw); }catch(Exception x){}
   } }
 } }
