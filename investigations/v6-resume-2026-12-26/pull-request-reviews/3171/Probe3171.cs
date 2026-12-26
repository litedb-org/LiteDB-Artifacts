using System; using System.IO; using System.Linq; using System.Threading; using System.Collections.Generic;
using LiteDB.Engine; using Xunit; using Xunit.Abstractions;
namespace LiteDB.Tests.Zz {
[Collection("IoSafety")]
public class Probe3171 {
  readonly ITestOutputHelper o; public Probe3171(ITestOutputHelper o){this.o=o;}
  static BsonDocument D(int i,int n)=>new BsonDocument{["_id"]=i,["k"]=$"{n-i:D7}-"+new string('a',900)};
  static void Fill(ILiteCollection<BsonDocument> c,int n){c.Insert(Enumerable.Range(1,n).Select(i=>D(i,n)));}
  string T(Action a){try{a();return "OK";}catch(Exception e){return e.GetType().Name+": "+e.Message.Replace("\n"," ") + (EngineState.IsSortScratchFailure(e)?" [scratch]":"");}}
  static bool Sorted(ILiteCollection<BsonDocument> c){var l=c.Query().OrderBy("k").ToList().Select(x=>x["k"].AsString).ToList();return l.Count==c.Count()&&l.SequenceEqual(l.OrderBy(x=>x,StringComparer.Ordinal));}
  static int Fds()=>Directory.GetFiles("/proc/self/fd").Length;

  [Theory][InlineData(null)][InlineData("pw")]
  public void A_DiskFull(string pw){
    var dir="/tmp/small"; foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
    var fn=dir+"/a.db"; var filler=dir+"/filler";
    using(var db=new LiteDatabase(new ConnectionString{Filename=fn,Password=pw})){
      var c=db.GetCollection("rows"); Fill(c,2000); db.Checkpoint();
      long free=new DriveInfo(dir).AvailableFreeSpace; File.WriteAllBytes(filler,new byte[Math.Max(0,free-1200*1024)]);
      o.WriteLine($"free before sort {new DriveInfo(dir).AvailableFreeSpace}");
      for(int i=0;i<3;i++) o.WriteLine("sort: "+T(()=>Sorted(c)));
      o.WriteLine($"free after sort {new DriveInfo(dir).AvailableFreeSpace} scratch={new FileInfo(dir+"/a-tmp.db").Length}");
      o.WriteLine("read: "+T(()=>c.FindById(1)));
      o.WriteLine("insert: "+T(()=>c.Insert(new BsonDocument{["_id"]=900001,["k"]="z"})));
      o.WriteLine("read after insert: "+T(()=>c.FindById(1)));
      File.Delete(filler);
      o.WriteLine("space freed; read: "+T(()=>c.FindById(1)));
      o.WriteLine("space freed; sort: "+T(()=>Assert.True(Sorted(c))));
    }
    o.WriteLine("scratch left: "+File.Exists(dir+"/a-tmp.db"));
    using(var db=new LiteDatabase(new ConnectionString{Filename=fn,Password=pw})) o.WriteLine("reopen count "+db.GetCollection("rows").Count());
  }
  // control: same free space, no sort before the insert
  [Fact] public void A_Control(){
    var dir="/tmp/small"; foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
    using(var db=new LiteDatabase(dir+"/a.db")){
      var c=db.GetCollection("rows"); Fill(c,2000); db.Checkpoint();
      long free=new DriveInfo(dir).AvailableFreeSpace; File.WriteAllBytes(dir+"/filler",new byte[Math.Max(0,free-1200*1024)]);
      o.WriteLine("insert with no sort first: "+T(()=>c.Insert(new BsonDocument{["_id"]=900001,["k"]="z"})));
    }
    foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
  }
  [Fact] public void B_TempStreamMigration(){
    var dir="/tmp/small"; foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
    var data=Path.GetTempFileName(); File.Delete(data);
    var ts=new TempStream(dir+"/scratch.tmp",2*1024*1024);
    long free=new DriveInfo(dir).AvailableFreeSpace; File.WriteAllBytes(dir+"/filler",new byte[free-1000*1024]);
    using(var db=new LiteDatabase(new LiteEngine(new EngineSettings{Filename=data,TempStream=ts}))){
      var c=db.GetCollection("rows"); Fill(c,4000);
      o.WriteLine("disk full; sort: "+T(()=>Sorted(c)));
      File.Delete(dir+"/filler"); o.WriteLine($"space freed: {new DriveInfo(dir).AvailableFreeSpace}");
      o.WriteLine("sort: "+T(()=>Sorted(c))); o.WriteLine("sort: "+T(()=>Sorted(c)));
      GC.Collect();GC.WaitForPendingFinalizers();
      o.WriteLine("after GC, sort: "+T(()=>Sorted(c)));
    }
    ts.Dispose();
    o.WriteLine("scratch file after everything is disposed: "+File.Exists(dir+"/scratch.tmp"));
    foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
  }
  [Fact] public void B2_TempDatabase(){
    var dir="/tmp/small"; foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
    var old=Environment.GetEnvironmentVariable("TMPDIR"); Environment.SetEnvironmentVariable("TMPDIR",dir);
    try{ File.WriteAllBytes(dir+"/filler",new byte[4*1024*1024]);
    using(var db=new LiteDatabase(":temp:")){
      var c=db.GetCollection("rows"); 
      // data and log stay below 10 MB of memory; scratch grows above it because several sorts run at once
      Fill(c,6000); o.WriteLine("files after fill: "+string.Join(",",Directory.GetFiles(dir)));
      var open=new List<IEnumerator<BsonDocument>>();
      o.WriteLine("disk nearly full; open 3 sorts: "+T(()=>{for(int i=0;i<3;i++){var e=c.Query().OrderBy("k").ToEnumerable().GetEnumerator();open.Add(e);e.MoveNext();}}));
      open.ForEach(e=>e.Dispose()); open.Clear();
      File.Delete(dir+"/filler"); foreach(var f in Directory.GetFiles(dir)) o.WriteLine(f+" "+new FileInfo(f).Length);
      o.WriteLine("read: "+T(()=>c.FindById(1)));
    }}finally{Environment.SetEnvironmentVariable("TMPDIR",old);}
    o.WriteLine("left: "+string.Join(",",Directory.GetFiles(dir))); foreach(var f in Directory.GetFiles(dir)) File.Delete(f);
  }
  [Fact] public void C_AccessDenied(){
    var data=Path.GetTempFileName(); File.Delete(data); var scratch=FileHelper.GetTempFile(data);
    using(var db=new LiteDatabase(data)){ var c=db.GetCollection("rows"); Fill(c,4000);
      Directory.CreateDirectory(scratch); o.WriteLine("blocked: "+T(()=>Sorted(c))); Directory.Delete(scratch);
      o.WriteLine("unblocked: "+T(()=>Sorted(c))); o.WriteLine("unblocked: "+T(()=>Sorted(c)));
      o.WriteLine("write: "+T(()=>c.Insert(D(99999,99999)))); }
    using(var db=new LiteDatabase(data)) o.WriteLine("after reopen: "+T(()=>Sorted(db.GetCollection("rows"))));
  }
  [Fact] public void E_ExplicitTx(){
    var data=Path.GetTempFileName(); File.Delete(data);
    using(var db=new LiteDatabase(data)){ var c=db.GetCollection("rows"); Fill(c,4000);
      db.BeginTrans(); c.Insert(D(50000,50000));
      EngineState.SimulateSortSpillFail=_=>throw new IOException("ENOSPC"); 
      try{o.WriteLine("sort in tx: "+T(()=>Sorted(c)));}finally{EngineState.SimulateSortSpillFail=null;}
      o.WriteLine("insert in tx: "+T(()=>c.Insert(D(50001,50001)))); o.WriteLine("commit: "+T(()=>o.WriteLine("ret "+db.Commit())));
      EngineState.SimulateSortSpillFail=_=>throw new IOException("ENOSPC"); 
      try{o.WriteLine("into: "+T(()=>db.Execute("SELECT $ INTO other FROM rows ORDER BY k").Dispose()));}finally{EngineState.SimulateSortSpillFail=null;}
      o.WriteLine("other count: "+db.GetCollection("other").Count()); 
    }
    using(var db=new LiteDatabase(data)) o.WriteLine($"reopen: {db.GetCollection("rows").Count()} other {db.GetCollection("other").Count()}");
  }
  [Fact] public void G_ConcurrentAndLeaks(){
    var data=Path.GetTempFileName(); File.Delete(data);
    using(var db=new LiteDatabase(data)){ var c=db.GetCollection("rows"); Fill(c,6000);
      var e=c.Query().OrderBy("k").ToEnumerable().GetEnumerator(); var got=new List<string>(); for(int i=0;i<10;i++){e.MoveNext();got.Add(e.Current["k"].AsString);}
      int before=Fds(); long max=-1; 
      for(int r=0;r<50;r++){int n=0; int failAt=r%5; EngineState.SimulateSortSpillFail=p=>{max=Math.Max(max,p); if(n++==failAt) throw new IOException("ENOSPC");}; T(()=>Sorted(c));}
      EngineState.SimulateSortSpillFail=null;
      o.WriteLine($"fds {before} -> {Fds()}, highest position {max}");
      while(e.MoveNext())got.Add(e.Current["k"].AsString); e.Dispose();
      o.WriteLine($"paused cursor: {got.Count} sorted={got.SequenceEqual(got.OrderBy(x=>x,StringComparer.Ordinal))}");
      o.WriteLine("later sort ok: "+Sorted(c));
    }
  }
  class FlushFail:FileStream{ public bool Fail; public FlushFail(string f):base(f,FileMode.Create,FileAccess.ReadWrite,FileShare.None,1<<20){} 
    public override void Flush(){ if(Fail){Fail=false; throw new IOException("ENOSPC");} base.Flush(); } }
  [Fact] public void K_HeldWriteCallerTempStream(){
    var data=Path.GetTempFileName(); File.Delete(data); var ts=new FlushFail(data+".scratch");
    using(var db=new LiteDatabase(new LiteEngine(new EngineSettings{Filename=data,TempStream=ts}))){ var c=db.GetCollection("rows"); Fill(c,4000);
      o.WriteLine("healthy: "+T(()=>Assert.True(Sorted(c))));
      ts.Fail=true; for(int i=0;i<3;i++) o.WriteLine($"sort {i}: "+T(()=>Assert.True(Sorted(c)))); }
    ts.Dispose();
  }
}}
