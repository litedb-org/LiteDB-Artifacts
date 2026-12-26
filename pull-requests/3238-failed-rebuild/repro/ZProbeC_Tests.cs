using System;using System.IO;using System.Linq;using System.Threading;using LiteDB.Engine;using LiteDB.Client.Shared;using Xunit;using Xunit.Abstractions;
namespace LiteDB.Tests.Engine{
[Collection("DirectProcessHost")]
public class ZProbeC_Tests:IDisposable{
 readonly ITestOutputHelper O; public ZProbeC_Tests(ITestOutputHelper o){O=o;Directory.CreateDirectory(D);}
 readonly string D=Path.Combine(DatabaseFileIdentity.CanonicalPath(Path.GetTempPath()),"zprobec-"+Guid.NewGuid().ToString("N"));
 string F=>Path.Combine(D,"data.db");
 public void Dispose(){RebuildService.SimulateInstallFailure=null;NativeFileSync.SimulateErrno=null;try{Directory.Delete(D,true);}catch{}}
 static BsonDocument Row(int i)=>new BsonDocument{["_id"]=i,["p"]=new string('x',5000)};
 static Thread Start(Action a){var t=new Thread(()=>a()){IsBackground=true};t.Start();return t;}

 // sync failure in the close before the rebuild
 [Theory]
 [InlineData("lease","data-log.db",1,5,true)][InlineData("lease","data.db",1,5,true)][InlineData("lease","data.db",2,5,true)]
 [InlineData("lease","data-log.db",1,28,true)][InlineData("lease","data.db",1,5,false)][InlineData("lease","data.db",2,5,false)]
 [InlineData("one","data-log.db",1,5,true)][InlineData("one","data.db",1,5,true)][InlineData("one","data.db",2,5,true)]
 [InlineData("one","data-log.db",1,28,true)][InlineData("one","data.db",1,28,true)][InlineData("one","data.db",1,5,false)]
 public void Sync(string mode,string file,int which,int errno,bool obstacle){
  LiteDatabase Open()=>new LiteDatabase(new ConnectionString{Filename=F,Connection=ConnectionType.Shared,SharedOneFile=mode=="one"});
  using(var db=Open()){ var other=Open();
   db.Pragma("CHECKPOINT",5); db.GetCollection("rows").Insert(Row(1));
   for(var i=2;i<30;i++)db.GetCollection("big").Insert(Row(i));db.GetCollection("rows").Insert(Row(2));
   var r=other.GetCollection("big").FindAll().GetEnumerator(); r.MoveNext();
   for(var i=3;i<40;i++)db.GetCollection("rows").Insert(Row(i));
   r.Dispose(); if(mode=="one")other.Dispose();
   if(obstacle)Directory.CreateDirectory(Path.Combine(D,"data-temp-log.db"));
   O.WriteLine("log "+(File.Exists(Path.Combine(D,"data-log.db"))?new FileInfo(Path.Combine(D,"data-log.db")).Length:-1));
   var n=0;string stack=null; NativeFileSync.SimulateErrno=p=>{ if(Path.GetFileName(p)==file&&Interlocked.Increment(ref n)==which){stack=Environment.StackTrace;return errno;}return 0;};
   var e=Record.Exception(()=>db.Rebuild()); NativeFileSync.SimulateErrno=null;
   O.WriteLine("syncs "+n+" inRebuild="+stack?.Contains("LiteEngine.Rebuild(")+" inClose="+stack?.Contains("LiteEngine.CloseOwned")+" inBuild="+stack?.Contains("RebuildService"));
   O.WriteLine("ERR "+e?.GetType().Name+": "+e?.Message+" | data: "+string.Join(",",e?.Data.Keys.Cast<object>().Select(k=>k+"="+e.Data[k].ToString().Split('\n')[0])??new string[0]));
   O.WriteLine("files "+string.Join(" ",Directory.GetFileSystemEntries(D).Select(Path.GetFileName)));
   if(obstacle)Directory.Delete(Path.Combine(D,"data-temp-log.db"));
   for(var k=0;k<2;k++)O.WriteLine("next "+(Record.Exception(()=>db.GetCollection("rows").Insert(Row(100+k)))?.ToString().Split('\n')[0]??"ok"));
   other.Dispose();O.WriteLine("count "+db.GetCollection("rows").Count());
   O.WriteLine("rebuild2 "+(Record.Exception(()=>db.Rebuild())?.Message??"ok"));
  }
  using(var c=new LiteDatabase(F))O.WriteLine("cold "+c.GetCollection("rows").Count());
 }

 sealed class Log:MemoryStream{ internal Action OnRead,OnAny; internal Thread M;
  internal void Load(byte[] b){base.Write(b,0,b.Length);}
  void C(){var a=OnAny;if(a!=null&&Thread.CurrentThread==M){OnAny=null;a();}}
  public override int Read(byte[] b,int o,int c){C(); var a=OnRead;if(a!=null&&Thread.CurrentThread!=M){OnRead=null;a();}return base.Read(b,o,c);}
  public override void Write(byte[] b,int o,int c){C();base.Write(b,o,c);} public override void Flush(){C();base.Flush();} public override void SetLength(long v){C();base.SetLength(v);} }

 // a reader's own callback disposes after a nested dispose of a checkpoint beside it
 [Fact] public void ReaderCallback(){
  var hang=0;var hit=0;
  for(var round=0;round<20&&hang==0;round++){
   var f=Path.Combine(D,"r"+round+".db"); var f2=Path.Combine(D,"c"+round+".db"); var l1=new Log();
   var e1=new LiteEngine(new EngineSettings{Filename=f,LogStream=l1}); e1.Pragma("CHECKPOINT",0);
   e1.Insert("rows",Enumerable.Range(1,300).Select(Row),BsonAutoId.Int32); 
   using(var s=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var t=File.Create(f2))s.CopyTo(t);
   var log=new Log();log.Load(l1.ToArray()); e1.Dispose();
   var e=new LiteEngine(new EngineSettings{Filename=f2,LogStream=log});
   var reader=e.Query("rows",new Query()); reader.Read();
   Thread t2=null; var returned=new ManualResetEventSlim(); var nested=new ManualResetEventSlim();
   var go=new ManualResetEventSlim();
   log.OnRead=null;
   t2=Start(()=>{ go.Wait(); Record.Exception(()=>{while(reader.Read());}); });
   var m=new Thread(()=>Record.Exception(()=>e.Checkpoint())){IsBackground=true}; log.M=m;
   log.OnAny=()=>{ log.OnRead=()=>{ hit++; e.Dispose(); returned.Set(); }; go.Set(); 
     SpinWait.SpinUntil(()=>(t2.ThreadState&ThreadState.WaitSleepJoin)!=0&&go.IsSet,2000); Thread.Sleep(30); e.Dispose(); nested.Set(); };
   m.Start(); var ok=m.Join(8000); var ok2=t2.Join(8000);
   O.WriteLine($"round {round} nested={nested.IsSet} hit={hit} checkpoint ended={ok} reader ended={ok2} returned={returned.IsSet}");
   if(!ok)hang++;
  }
  Assert.True(hit>0,"never hit"); Assert.Equal(0,hang);
 }
 // same, but the reader disposes from ReadTransform (no stream lock held)
 [Fact] public void TransformCallback(){
   var log=new Log(); LiteEngine e=null; Action onRow=null; Thread t2=null;
   var st=new EngineSettings{Filename=F,LogStream=log}; st.ReadTransform=(c,v)=>{ if(Thread.CurrentThread==t2){var a=onRow;onRow=null;a?.Invoke();} return v;};
   e=new LiteEngine(st); e.Pragma("CHECKPOINT",0); e.Insert("rows",Enumerable.Range(1,300).Select(Row),BsonAutoId.Int32);
   var reader=e.Query("rows",new Query()); reader.Read();
   var inside=new ManualResetEventSlim(); var go=new ManualResetEventSlim();
   onRow=()=>{ inside.Set(); go.Wait(4000); O.WriteLine("nested blocked while T in callback="+!go.IsSet); if(Environment.GetEnvironmentVariable("TD")!="0")e.Dispose(); };
   t2=Start(()=>Record.Exception(()=>{while(reader.Read());})); Assert.True(inside.Wait(10000));
   var m=new Thread(()=>Record.Exception(()=>e.Checkpoint())){IsBackground=true}; log.M=m;
   var nd=new ManualResetEventSlim();var stk=""; log.OnAny=()=>{ stk=Environment.StackTrace; e.Dispose(); nd.Set(); go.Set(); Thread.Sleep(200); };
   m.Start(); if(!m.Join(9000))O.WriteLine("CALLSITE "+stk); var ok=m.Join(15000); var ok2=t2.Join(15000);
   O.WriteLine($"m={ok} t={ok2} called={log.OnAny==null} nestedReturned={nd.IsSet}"); Assert.True(ok&&ok2&&log.OnAny==null);
 }

 [Theory][InlineData(true)][InlineData(false)] public void PlainDisposeBesideTransform(bool tDisposes){
   LiteEngine e=null; Action onRow=null; Thread t2=null;
   var st=new EngineSettings{Filename=F}; st.ReadTransform=(c,v)=>{ if(Thread.CurrentThread==t2){var a=onRow;onRow=null;a?.Invoke();} return v;};
   e=new LiteEngine(st); e.Insert("rows",Enumerable.Range(1,300).Select(Row),BsonAutoId.Int32);
   var reader=e.Query("rows",new Query()); reader.Read();
   var inside=new ManualResetEventSlim(); 
   Thread m=null; bool early=false;
   onRow=()=>{ inside.Set(); m=Start(()=>e.Dispose()); early=m.Join(1500); if(tDisposes)e.Dispose(); };
   t2=Start(()=>Record.Exception(()=>{while(reader.Read());})); 
   var ok2=t2.Join(8000); var ok=m.Join(8000);
   O.WriteLine($"plain tDisposes={tDisposes} dispose returned during callback={early} m={ok} t={ok2}");
 }
}}
