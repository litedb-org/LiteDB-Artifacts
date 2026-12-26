using System.Diagnostics; using System.IO.MemoryMappedFiles; using LiteDB;
// usage: ft worker <conn> <ledger> <mmap> <slot> <seed> <threads> <ms> <mode>   |  ft verify <conn> <ledgerdir>  | ft init <conn>
unsafe static class P {
  const int Per=3, Groups=60; const int BigDocs=1300;
  static string Pay(long g,int i,long n){ var r=(uint)(g*7919+i*104729+n*31); r=r*2654435761u; int len=(r%10)==0?9000+(int)(r%5000):20+(int)(r%700);
    var c=new char[len]; for(int k=0;k<len;k++){ r=r*1664525u+1013904223u; c[k]=(char)('a'+(r>>24)%26);} return new string(c); }
  static void Init(LiteDatabase db){ 
    using var t=db.BeginTransaction(); var c=t.GetCollection("ctr"); if(c.FindById(1)==null) c.Insert(new BsonDocument{["_id"]=1,["n"]=0L});
    t.GetCollection("a").EnsureIndex("g","$.g"); t.GetCollection("a").EnsureIndex("x","$.x"); t.GetCollection("s").EnsureIndex("sl","$.sl"); t.GetCollection("j").EnsureIndex("u","$.u"); t.GetCollection("big").EnsureIndex("g","$.g"); t.Commit(); }
  static long* M; static readonly object LL=new(); static FileStream L; static Stopwatch SW=Stopwatch.StartNew();
  static void Log(string s){ var b=System.Text.Encoding.UTF8.GetBytes(s.Replace('\n',' ').Replace('\r',' ')+"\n"); lock(LL){ L.Write(b); L.Flush(); } }
  static void Bad(string s)=>Log("BAD\t"+DateTime.UtcNow.ToString("HH:mm:ss.fff")+"\t"+s);
  static void Max(long* p,long v){ while(true){ var o=Volatile.Read(ref *p); if(o>=v||Interlocked.CompareExchange(ref *p,v,o)==o) return; } }
  static string Check(BsonDocument d){ long g=d["g"].AsInt64; int i=d["i"].AsInt32; long n=d["n"].AsInt64; if(d["p"].AsString!=Pay(g,i,n)) return "payload"; if(d["x"].AsInt64!=(g*31+n*17+i)%1000) return "x"; return null; }
  static BsonDocument Mk(long g,int i,long n)=>new(){["_id"]=g*10+i,["g"]=g,["i"]=i,["n"]=n,["x"]=(g*31+n*17+i)%1000,["p"]=Pay(g,i,n)};

  static void Worker(string[] a){
    string conn=a[1]; L=new FileStream(a[2],FileMode.Append,FileAccess.Write,FileShare.ReadWrite,1); int slot=int.Parse(a[4]); int seed=int.Parse(a[5]); int T=int.Parse(a[6]); long ms=long.Parse(a[7]); string mode=a[8];
    var mm=MemoryMappedFile.CreateFromFile(a[3],FileMode.Open); var v=mm.CreateViewAccessor(); byte* bp=null; v.SafeMemoryMappedViewHandle.AcquirePointer(ref bp); M=(long*)bp;
    Log($"START\t{Environment.ProcessId}\t{conn}\t{mode}");
    if(mode.Contains("init")) while(SW.ElapsedMilliseconds<ms){ if(Op("init",()=>{ using var d=Open(conn); Init(d); })) break; Thread.Sleep(20);} if(SW.ElapsedMilliseconds>=ms) return;
    LiteDatabase db0=null; bool own=mode.Contains("own");
    if(!own) db0=Open(conn);
    var ths=Enumerable.Range(0,T).Select(t=>new Thread(()=>{ try{ Loop(own?null:db0,conn,slot*4+t,(long)seed*4+t,ms,mode);}catch(Exception e){ Bad("THREADDEATH "+e);} })).ToArray();
    foreach(var t in ths) t.Start(); foreach(var t in ths) t.Join();
    Op("dispose",()=>db0?.Dispose()); Log("END");
  }
  static LiteDatabase Open(string conn){ var w=Stopwatch.StartNew(); while(true){ try{ var d=new LiteDatabase(conn); if(w.ElapsedMilliseconds>5000) Log($"SLOW\topen\t{w.ElapsedMilliseconds}"); return d;}catch(Exception e){ Err("open",e,w); if(w.ElapsedMilliseconds>90000){ Bad("cannot open for 90s "+e); throw;} Thread.Sleep(50);} } }
  static void Err(string op,Exception e,Stopwatch w)=>Log($"ERR\t{DateTime.UtcNow:HH:mm:ss.fff}\t{op}\t{w.ElapsedMilliseconds}\t{e.GetType().Name}\t{(e as LiteException)?.ErrorCode}\t{e.Message}\t{(e.InnerException==null?"":e.InnerException.GetType().Name+": "+e.InnerException.Message)}\t{e.StackTrace}");
  static string LastErr0; [ThreadStatic] static string LastErr;
  static bool Op(string op,Action f){ var w=Stopwatch.StartNew(); try{ f(); if(w.ElapsedMilliseconds>5000) Log($"SLOW\t{op}\t{w.ElapsedMilliseconds}\t{DateTime.UtcNow:HH:mm:ss.fff}"); return true;}catch(Exception e){ LastErr=e.GetType().Name+" "+e.Message.Split('/')[0]+" "+(e.Message.Contains("-log")?"log":"data")+(e.StackTrace?.Contains("heckpoint")==true?" in-checkpoint":""); Err(op,e,w); return false;} }
  static void Loop(LiteDatabase db,string conn,int sid,long useed,long ms,string mode){
    var R=new Random((int)(useed*7919%int.MaxValue)); bool mine=db==null; if(mine) db=Open(conn); long seq=0; long uid=useed; bool ro=mode.Contains("ro"); long stats=0; long lastN=0;
    while(SW.ElapsedMilliseconds<ms){
      int k=R.Next(100); if(ro) k=50+R.Next(46); if(mode.Contains("quiet")) Thread.Sleep(R.Next(200)); stats++;
      if(k<25){ // autocommit insert
        long id=uid*1000000+(++seq); Log($"I\ts\t{id}");
        if(Op("insert",()=>db.GetCollection("s").Insert(new BsonDocument{["_id"]=id,["sl"]=sid,["p"]=Pay(id,1,1)}))){ Volatile.Write(ref M[16+sid],id); Log($"A\ts\t{id}"); } else { Log($"F\ts\t{id}\t{LastErr}"); Thread.Sleep(5);}
      } else if(k<50){ // txn
        long sq=++seq; bool big=!mode.Contains("nobig")&&R.Next(60)==0; bool rb=R.Next(8)==0; bool legacy=R.Next(3)==0; int ng=1+R.Next(4); var gs=Enumerable.Range(0,ng).Select(_=>(long)R.Next(Groups)).Distinct().ToArray(); long n=-1; bool committing=false;
        Log($"I\tt\t{uid}\t{sq}");
        ILiteTransaction tx=null; bool began=false;
        var ok=Op(big?"bigtxn":legacy?"ltxn":"txn",()=>{
          try{ Func<string,ILiteCollection<BsonDocument>> C;
          if(legacy){ if(!db.BeginTrans()) throw new Exception("BeginTrans false"); began=true; C=x=>db.GetCollection(x);} else { tx=db.BeginTransaction(); C=x=>tx.GetCollection(x);}
          var c=C("ctr").FindById(1); if(c==null){ Bad("ctr missing in txn"); throw new Exception("ctr"); }
          n=c["n"].AsInt64+1; var ack=Volatile.Read(ref M[0]); if(n<=ack) Bad($"LOSTACK txn reads ctr {n-1} but {ack} was acknowledged");
          c["n"]=n; if(!C("ctr").Update(c)) Bad("ctr update false");
          var eff=new BsonArray();
          foreach(var g in gs){ bool del=R.Next(5)==0; 
             if(del) { C("a").DeleteMany("$.g = @0",new BsonValue(g)); eff.Add(new BsonArray{g,-1L}); }
             else { for(int i=0;i<Per;i++) C("a").Upsert(Mk(g,i,n)); eff.Add(new BsonArray{g,n}); } }
          if(big){ long bg=R.Next(3); C("big").DeleteMany("$.g = @0",new BsonValue(bg)); 
             if(R.Next(3)!=0){ C("big").Insert(Enumerable.Range(0,BigDocs).Select(i=>new BsonDocument{["_id"]=bg*100000+i,["g"]=bg,["n"]=n,["p"]=new string((char)('a'+n%26),7800)})); eff.Add(new BsonArray{1000+bg,n}); } else eff.Add(new BsonArray{1000+bg,-1L}); }
          C("j").Insert(new BsonDocument{["_id"]=n,["u"]=uid,["s"]=sq,["e"]=eff});
          if(R.Next(10)==0) Thread.Sleep(R.Next(60));
          if(rb){ if(legacy) {if(!db.Rollback()) Bad("rollback false");} else tx.Rollback(); }
          else { committing=true; if(legacy){ if(!db.Commit()) Bad($"commit returned false n={n}"); } else tx.Commit(); }
          } catch { if(began) try{ db.Rollback(); }catch(Exception e2){ Err("rollback-after",e2,SW);} throw; } finally { try{ tx?.Dispose(); }catch(Exception e2){ Err("txdispose",e2,SW);} }
        });
        if(rb) Log($"R\tt\t{uid}\t{sq}\t{n}"); else if(ok){ Max(&M[0],n); Log($"A\tt\t{uid}\t{sq}\t{n}"); } else { Log($"{(committing?"U":"N")}\tt\t{uid}\t{sq}\t{n}"); Thread.Sleep(5);}
      } else if(k<62){ long ack=Volatile.Read(ref M[0]); int slow=R.Next(8)==0?1:0; // journal scan
        Op("scan-j",()=>{ long e=0; foreach(var d in db.GetCollection("j").FindAll()){ e++; if(d["_id"].AsInt64!=e){ Bad($"j gap: expected {e} got {d["_id"]}"); return;} if(slow==1&&e%50==0) Thread.Sleep(2);} if(e<ack) Bad($"STALE j ends {e}, acked {ack} before"); if(e<lastN) Bad($"BACKWARD j {e}<{lastN}"); lastN=Math.Max(e,lastN); });
      } else if(k<72){ Op("scan-a",()=>{ long g0=-1,n0=0; int c=0; bool slow=R.Next(6)==0; foreach(var d in db.GetCollection("a").Find(Query.All("g"))){ var er=Check(d); if(er!=null) {Bad($"a doc {d["_id"]} n {d["n"]}: {er}"); return;} long g=d["g"].AsInt64; if(g!=g0){ if(g0>=0&&c!=Per) {Bad($"group {g0} has {c}"); return;} if(g<g0) Bad("order"); g0=g;n0=d["n"].AsInt64;c=0;} c++; if(d["n"].AsInt64!=n0) {Bad($"group {g} mixes {n0} and {d["n"]}"); return;} if(slow) Thread.Sleep(1);} if(g0>=0&&c!=Per) Bad($"group {g0} has {c}"); });
      } else if(k<80){ int o=R.Next(128); long id=Volatile.Read(ref M[16+o]); if(id!=0) Op("find-s",()=>{ var d=db.GetCollection("s").FindById(id); if(d==null) Bad($"LOSTACK s {id} not found"); else if(d["p"].AsString!=Pay(id,1,1)) Bad($"s {id} payload"); });
      } else if(k<86){ long x=R.Next(1000); Op("find-x",()=>{ foreach(var d in db.GetCollection("a").Find(BsonExpression.Create("$.x >= @0 AND $.x < @1",new BsonValue(x),new BsonValue(x+40)))){ var er=Check(d); var y=d["x"].AsInt64; if(er!=null||y<x||y>=x+40) Bad($"find-x {er} {y} {x}"); } });
      } else if(k<90){ long ack=Volatile.Read(ref M[0]); Op("read-ctr",()=>{ var n=db.GetCollection("ctr").FindById(1)["n"].AsInt64; if(n<ack) Bad($"STALE ctr {n}, acked {ack}"); });
      } else if(k<92){ Op("scan-big",()=>{ var g=db.GetCollection("big").Query().Select("{g:$.g,n:$.n}").ToEnumerable().GroupBy(d=>d["g"].AsInt64).ToArray(); foreach(var q in g) if(q.Count()!=BigDocs||q.Select(z=>z["n"].AsInt64).Distinct().Count()!=1) Bad($"big group {q.Key} count {q.Count()} ns {string.Join(",",q.Select(z=>z["n"].AsInt64).Distinct())}"); });
      } else if(k<93){ if(!ro) Op("checkpoint",()=>db.Checkpoint());
      } else if(k<96&&mine){ Op("dispose",()=>db.Dispose()); if(R.Next(3)==0) Thread.Sleep(R.Next(300)); db=Open(conn);
      } else if(k>=96&&mode.Contains("rebuild")) Op("rebuild",()=>db.Rebuild());
    }
    if(mine) Op("dispose",()=>db.Dispose()); Log($"STATS\t{stats}");
  }
  static int Verify(string[] a){ int bad=0; void B(string s){ Console.WriteLine("VERIFY-BAD "+s); if(++bad>15) throw new Exception("many"); }
    var w=Stopwatch.StartNew(); using(var db=new LiteDatabase(a[1])){ var open=w.ElapsedMilliseconds;
      var j=db.GetCollection("j").FindAll().ToArray(); long e=0; var jk=new Dictionary<(long,long),long>(); var st=new Dictionary<long,long>();
      foreach(var d in j){ e++; if(d["_id"].AsInt64!=e) {B($"j gap at {e} got {d["_id"]}"); break;} if(!jk.TryAdd((d["u"].AsInt64,d["s"].AsInt64),e)) B("dup u/s"); foreach(var q in d["e"].AsArray){ st[q[0].AsInt64]=q[1].AsInt64; } }
      if(!db.CollectionExists("ctr")){ if(Directory.GetFiles(a[2],"*.led").SelectMany(File.ReadLines).Any(z=>z.StartsWith("A\t"))) B("empty database but acks"); Console.WriteLine($"ok={bad==0} EMPTY"); return bad==0?0:3; } var ctr=db.GetCollection("ctr").FindById(1)["n"].AsInt64; if(ctr!=e) B($"ctr {ctr} j {e}");
      var am=new Dictionary<long,List<BsonDocument>>(); foreach(var d in db.GetCollection("a").FindAll()){ var er=Check(d); if(er!=null) B($"a {d["_id"]} {er}"); var g=d["g"].AsInt64; if(!am.TryGetValue(g,out var l)) am[g]=l=new(); l.Add(d);} 
      for(long g=0;g<Groups;g++){ st.TryGetValue(g,out var n); if(n<=0){ if(am.ContainsKey(g)) B($"group {g} should be absent");} else if(!am.TryGetValue(g,out var l)||l.Count!=Per||l.Any(d=>d["n"].AsInt64!=n)) B($"group {g} expected n {n} has {(am.ContainsKey(g)?string.Join(",",am[g].Select(d=>d["n"].AsInt64)):"none")}"); }
      foreach(var ix in new[]{"g","x"}) { var c1=db.GetCollection("a").Find(Query.All(ix)).Select(d=>d["_id"].AsInt64).OrderBy(z=>z).ToArray(); var c2=am.Values.SelectMany(z=>z).Select(d=>d["_id"].AsInt64).OrderBy(z=>z).ToArray(); if(!c1.SequenceEqual(c2)) B($"index {ix} {c1.Length} vs {c2.Length}"); }
      foreach(var bg in new long[]{0,1,2}){ st.TryGetValue(1000+bg,out var n); var ds=db.GetCollection("big").Find(Query.EQ("g",new BsonValue(bg))).ToArray(); if(n<=0? ds.Length!=0 : ds.Length!=BigDocs||ds.Any(d=>d["n"].AsInt64!=n)) B($"big {bg} exp {n} count {ds.Length}"); }
      var s=new HashSet<long>(); foreach(var d in db.GetCollection("s").FindAll()){ var id=d["_id"].AsInt64; s.Add(id); if(d["p"].AsString!=Pay(id,1,1)) B($"s {id} payload"); } if(db.GetCollection("s").Find(Query.All("sl")).Count()!=s.Count) B("s index");
      int acks=0,unk=0; var fp=new Dictionary<string,int>(); var intents=new HashSet<long>();
      foreach(var f in Directory.GetFiles(a[2],"*.led")) foreach(var line in File.ReadLines(f)){ var p=line.Split('\t'); if(p.Length<3) continue;
        if(p[0]=="I"&&p[1]=="s") intents.Add(long.Parse(p[2])); else if(p[0]=="A"&&p[1]=="s"){ acks++; if(!s.Contains(long.Parse(p[2]))) B($"LOST acked s {p[2]} ({Path.GetFileName(f)})"); }
        else if(p[0]=="A"&&p[1]=="t"){ acks++; if(!jk.TryGetValue((long.Parse(p[2]),long.Parse(p[3])),out var n)||n!=long.Parse(p[4])) B($"LOST acked txn {line} ({Path.GetFileName(f)})"); }
        else if((p[0]=="R"||p[0]=="N")&&p[1]=="t"){ if(jk.ContainsKey((long.Parse(p[2]),long.Parse(p[3])))) B($"rolled back/failed txn present {line}"); } else if(p[0]=="U"){ unk++; } else if(p[0]=="F"&&s.Contains(long.Parse(p[2]))){ fp.TryGetValue(p[3],out var q0); fp[p[3]]=q0+1; } }
      foreach(var id in s) if(!intents.Contains(id)) B($"s {id} never intended");
      Console.WriteLine($"ok={bad==0} commits={e} s={s.Count} acks={acks} unk={unk} open={open}ms"); foreach(var q in fp) Console.WriteLine($"FAILED-BUT-PRESENT {q.Value}x {q.Key}"); }
    Console.WriteLine($"closed {w.ElapsedMilliseconds}ms"); return bad==0?0:3; }
  static void Repl(string conn){ LiteDatabase db=null; ILiteTransaction tx=null; IEnumerator<BsonDocument> cur=null; long last=0; string l;
    while((l=Console.ReadLine())!=null){ var p=l.Split(' '); var w=Stopwatch.StartNew(); string r=""; try{ switch(p[0]){
      case "open": db=new LiteDatabase(conn+(p.Length>1?";"+string.Join(" ",p[1..]):"")); break; case "close": db.Dispose(); db=null; break;
      case "ins": for(int i=0;i<int.Parse(p[2]);i++) db.GetCollection("k").Insert(new BsonDocument{["_id"]=long.Parse(p[1])+i,["p"]=new string('z',p.Length>3?int.Parse(p[3]):50)}); break;
      case "bulk": db.GetCollection("k").InsertBulk(Enumerable.Range(0,int.Parse(p[2])).Select(i=>new BsonDocument{["_id"]=long.Parse(p[1])+i,["p"]=new string('z',p.Length>3?int.Parse(p[3]):50)})); break;
      case "upd": r=""+db.GetCollection("k").UpdateMany("{p:'"+new string(p[1][0],int.Parse(p[2]))+"'}","_id>=0"); break;
      case "del": r=""+db.GetCollection("k").DeleteMany("_id>="+p[1]); break;
      case "count": r=""+db.GetCollection("k").Count(); break; case "get": r=db.GetCollection("k").FindById(long.Parse(p[1]))==null?"null":"found"; break; case "scan": { int n=0; string f=null; bool mix=false; foreach(var d in db.GetCollection("k").FindAll()){ n++; var c=d["p"].AsString; f??=c[..1]; if(c[..1]!=f) mix=true; } r=n+" "+f+(mix?" MIXED":""); break; }
      case "begin": tx=db.BeginTransaction(); break; case "tins": tx.GetCollection("k").Insert(new BsonDocument{["_id"]=long.Parse(p[1]),["p"]="z"}); break; case "commit": tx.Commit(); tx.Dispose(); break; case "rollback": tx.Rollback(); tx.Dispose(); break;
      case "lbegin": db.BeginTrans(); break; case "lcommit": r=""+db.Commit(); break;
      case "cur": cur=db.GetCollection("k").FindAll().GetEnumerator(); last=0; goto case "next"; case "next": { int n=int.Parse(p[1]); var f=new HashSet<char>(); bool e=true; while(n-->0&&(e=cur.MoveNext())){ last++; f.Add(cur.Current["p"].AsString[0]); } r=$"{last} {string.Join("",f)} {(e?"more":"end")}"; if(!e) cur.Dispose(); break; } case "curclose": cur.Dispose(); break;
      case "ckpt": db.Checkpoint(); break; case "timeout": db.Timeout=TimeSpan.FromSeconds(double.Parse(p[1])); break; case "rebuild": r=""+db.Rebuild(); break;
      case "fds": { var h=new List<IDisposable>(); try{ while(true) h.Add(File.OpenRead("/dev/null")); }catch{} int keep=int.Parse(p[1]); for(int i=0;i<keep&&i<h.Count;i++) h[i].Dispose(); Held=h; r=h.Count+" held"; break; } case "gc": for(int i=0;i<3;i++){GC.Collect();GC.WaitForPendingFinalizers();} break; case "freefds": foreach(var x in Held) x.Dispose(); break;
      case "status": r=db.Timeout.ToString(); break;
      } Console.WriteLine($"OK {w.ElapsedMilliseconds}ms {r}"); }catch(Exception e){ Console.WriteLine($"EX {w.ElapsedMilliseconds}ms {e.GetType().Name} {(e as LiteException)?.ErrorCode} {e.Message.Replace('\n',' ')} <- {e.InnerException?.GetType().Name} {e.InnerException?.Message}"); } Console.Out.Flush(); } db?.Dispose(); }
  static List<IDisposable> Held;
  static int Main(string[] a){ try{ switch(a[0]){ case "worker": Worker(a); return 0; case "init": using(var d=new LiteDatabase(a[1])) Init(d); return 0; case "verify": return Verify(a); case "repl": Repl(a[1]); return 0;} }catch(Exception e){ Console.WriteLine("FATAL "+e); return 4;} return 1; }
}
