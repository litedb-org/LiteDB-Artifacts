using System;using System.Collections.Generic;using System.IO;using System.Linq;using LiteDB.Engine;using LiteDB.Tests.Regressions;using Xunit;
namespace LiteDB.Tests.Engine{
public partial class RepeatedLocalHour_Tests{
 internal static void V3Relink(LiteEngine e,string col,Func<BsonValue,BsonValue> map,int mode){
  InTransaction(e,t=>{var s=t.CreateSnapshot(LockMode.Write,col,false); if(s.CollectionPage==null) return true; var x=new IndexService(s,Collation.Default,uint.MaxValue);
   foreach(var ix in s.CollectionPage.GetCollectionIndexes().Where(i=>IndexExpressionIdentity.IsMemberPath(i.BsonExpr)).ToArray()){
    if(mode==1&&ix.Name!="_id"||mode==2&&ix.Name=="_id") continue;
    var nodes=x.FindAll(ix,1).ToArray(); var keys=nodes.Select(n=>map(n.Key)).ToArray();
    var rank=Enumerable.Range(0,nodes.Length).OrderBy(i=>keys[i],Collation.Default).ToArray(); 
    var sorted=rank.Select(i=>nodes[i]).ToArray();
    for(byte l=0;l<Constants.MAX_LEVEL_LENGTH;l++){ var prev=x.GetNode(ix.Head); foreach(var n in sorted.Where(q=>q.Levels>l).Concat(new[]{x.GetNode(ix.Tail)})){ prev.SetNext(l,n.Position); n.SetPrev(l,prev.Position); prev=n; } } }
   return true;}); }
}
[Collection(LocalZoneCollection.Collection)]
public class V3_Tests{
 static T Tx<T>(LiteEngine e,Func<TransactionService,T> f){ try{ return (T)typeof(LiteEngine).GetMethod("AutoTransaction",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).MakeGenericMethod(typeof(T)).Invoke(e,new object[]{f}); }catch(System.Reflection.TargetInvocationException x){ throw new Exception(x.InnerException.ToString()); } }
 static DateTime U(long t)=>new DateTime(t,DateTimeKind.Utc);
 [Fact] public void Twice()=>Run(false);
 [Fact] public void Undecodable()=>Run(true);
 // revision 3: the new service never examines an index
 [Theory][InlineData(false)][InlineData(true)] public void Current(bool ro){ using var z=new LocalZone("Europe/Moscow"); using var file=new TempFile();
  using(var e=new LiteEngine(file.Filename)){ e.EnsureIndex("rows","t","$.t",false); e.Insert("rows",Enumerable.Range(0,50).Select(i=>new BsonDocument{["_id"]=i==0?DateTime.MaxValue:new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).AddDays(i),["t"]=DateTime.MinValue}),BsonAutoId.Int32); e.Insert("refs",new[]{new BsonDocument{["_id"]=1,["r"]=new BsonDocument{["$id"]=DateTime.MaxValue,["$ref"]="rows"}}},BsonAutoId.Int32); e.Checkpoint(); }
  var before=File.ReadAllBytes(file.Filename);
  using(var en=new LiteEngine(new EngineSettings{Filename=file.Filename,ReadOnly=ro})) using(var db=new LiteDatabase(en)){ var rows=db.GetCollection("rows"); Assert.Equal(50,rows.Count("$.t = @0",DateTime.MinValue)); Assert.NotNull(rows.FindById(DateTime.MaxValue)); Assert.Equal(49,rows.Count("$._id < @0",DateTime.MaxValue)); db.GetCollection("refs").Query().Include("$.r").ToList();
   if(!ro){ rows.Update(new BsonDocument{["_id"]=DateTime.MaxValue,["t"]=1}); rows.Upsert(new BsonDocument{["_id"]=DateTime.MaxValue,["t"]=2}); rows.Insert(new BsonDocument{["_id"]=DateTime.MinValue}); rows.Delete(DateTime.MinValue); rows.DropIndex("t"); db.DropCollection("rows"); }
   var f=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance; var h=(HeaderPage)typeof(LiteEngine).GetField("_header",f).GetValue(en); Assert.Equal(3,(int)h.Pragmas.IndexOrderVersion); var st=typeof(IndexDateKeys).GetField("_states",f).GetValue(h.Pragmas.DateKeys); Assert.Equal(0,((System.Collections.ICollection)st).Count); }
  if(ro) Assert.Equal(before,File.ReadAllBytes(file.Filename)); }
 // power loss while a wrong order under right keys and wrong _ids are corrected
 [Theory][InlineData(1,null)][InlineData(2,null)][InlineData(2,"p")] public void Power(byte rev,string pw){ for(var seed=0;seed<2;seed++){ var r=new Random(7100+seed+rev); using var z=new LocalZone("Europe/Vienna"); var ny=TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); using var file=new TempFile(); var n=24;
  BsonValue Id(int i)=>i==0?new BsonValue(DateTime.MaxValue):i==1?new BsonValue(DateTime.MinValue):i%2==0?(BsonValue)new BsonDocument{["d"]=new DateTime(2020,11,1,4,0,0,DateTimeKind.Utc).AddMinutes(10*i)}:i<8?new BsonValue(new DateTime(9999,12,31,22,0,0,DateTimeKind.Utc).AddMinutes(i*9)):new BsonValue(i);
  using(var e=new LiteEngine(new EngineSettings{Filename=file.Filename,Password=pw})){ e.EnsureIndex("rows","t","$.t",false); e.EnsureIndex("rows","c","[$.t]",false); e.Insert("rows",Enumerable.Range(0,n).OrderBy(_=>r.Next()).Select(i=>new BsonDocument{["_id"]=Id(i),["t"]=Id(i),["n"]=i}),BsonAutoId.Int32);
   RepeatedLocalHour_Tests.V3Relink(e,"rows",k=>X3Run.V3Key(k,3,ny),0);
   Tx(e,t=>{var s=t.CreateSnapshot(LockMode.Write,"rows",false);var x=new IndexService(s,Collation.Default,uint.MaxValue); foreach(var q in x.FindAll(s.CollectionPage.PK,1).ToArray()) if(q.Key.IsDateTime) q.SetKeyOfSameLength(X3Run.V3Key(q.Key,3,ny)); return true;}); e.Checkpoint(); }
  OrderedIndexFixtures.SetRevision(file.Filename,pw,rev);
  void Mig(IndexMigrationCrashDevice d){ using var db=new LiteDatabase(new LiteEngine(ComputedIndexMigrationFaults_Tests.Settings(d.Data,d.Log,pw))); Good(db); d.Stage="checkpoint"; db.Checkpoint(); d.Armed=false; }
  void Good(LiteDatabase db){ Assert.False(OrderedIndexFixtures.Pending(db)); var rows=db.GetCollection("rows"); Assert.Equal(n,rows.Count()); for(var i=0;i<n;i++){ Assert.Equal(i,rows.FindById(Id(i))["n"].AsInt32); Assert.Equal(1,rows.Count("$.t = @0",Id(i))); Assert.Equal(1,rows.Count("[$.t] = @0",new BsonArray{Id(i)})); } }
  using var dev=new IndexMigrationCrashDevice(File.ReadAllBytes(file.Filename),Array.Empty<byte>()); Mig(dev); var c=0;
  foreach(var im in dev.Images){ using var rec=new IndexMigrationCrashDevice(im.Data,im.Log){FirstEventOnly=true}; Mig(rec); foreach(var y in rec.Images.Where(_=>r.Next(4)==0)){ using var a=new MemoryStream(); a.Write(y.Data,0,y.Data.Length); a.Position=0; using var b=new MemoryStream(); b.Write(y.Log,0,y.Log.Length); b.Position=0; using var db=new LiteDatabase(new LiteEngine(new EngineSettings{DataStream=a,LogStream=b,Password=pw})); Good(db); c++; } }
  Assert.True(c>10); File.AppendAllText(Path.Combine(Path.GetTempPath(),"power.txt"),$"rev {rev} pw {pw} images {dev.Images.Count} second {c}\n"); } }
 [Theory][InlineData(false,false)][InlineData(true,false)][InlineData(false,true)][InlineData(true,true)] public void Probe(bool wrong,bool length){ using var z=new LocalZone("UTC"); using var file=new TempFile();
  using(var e=new LiteEngine(new EngineSettings{Filename=file.Filename,CompactStorage=CompactStorageMode.Legacy})){ e.EnsureIndex("rows","n","$.n",false); e.Insert("rows",Enumerable.Range(1,9).Select(i=>new BsonDocument{["_id"]=i==9?new BsonValue(DateTime.MaxValue):i,["n"]=i,["s"]="abc"}),BsonAutoId.Int32);
   Tx(e,t=>{var s=t.CreateSnapshot(LockMode.Write,"rows",false);var x=new IndexService(s,Collation.Default,uint.MaxValue); var q=x.Find(s.CollectionPage.PK,2,false,1); var pg=s.GetPage<DataPage>(q.DataBlock.PageID); var bl=pg.GetBlock(q.DataBlock.Index); bl.Buffer[length?0:6]=0xFF; if(length) bl.Buffer[1]=0xFF; pg.IsDirty=true; if(wrong) x.Find(s.CollectionPage.PK,DateTime.MaxValue,false,1).SetKeyOfSameLength(X3Run.V3Key(DateTime.MaxValue,3,TimeZoneInfo.Utc)); return true;}); e.Checkpoint(); }
  OrderedIndexFixtures.SetRevision(file.Filename,null,2); using var db=new LiteDatabase(file.Filename); var rows=db.GetCollection("rows");
  string Try(Func<object> f){ try{ return f()?.ToString()??"null"; }catch(Exception x){ return x.GetType().Name+" "+x.Message; } }
  File.AppendAllText(Path.Combine(Path.GetTempPath(),"probe.txt"),$"wrong={wrong} length={length} pending={OrderedIndexFixtures.Pending(db)}\n  n=5: {Try(()=>rows.FindOne("$.n = 5")["n"])}\n  FindById(5): {Try(()=>rows.FindById(5)["n"])}\n  FindById(max): {Try(()=>rows.FindById(DateTime.MaxValue)["n"])}\n  n=5 again: {Try(()=>rows.FindOne("$.n = 5")["n"])}\n  insert: {Try(()=>rows.Insert(new BsonDocument{["_id"]=50}))}\n"); }
 void Run(bool damage){
  var from=int.Parse(Environment.GetEnvironmentVariable("X3_FROM")??"1"); var secs=double.Parse(Environment.GetEnvironmentVariable("X3_SECS")??"20"); var outp=(Environment.GetEnvironmentVariable("X3_OUT")??Path.Combine(Path.GetTempPath(),"o.txt"))+(damage?".dmg":".twice");
  var w=System.Diagnostics.Stopwatch.StartNew(); int seed=from,fails=0; var st=new SortedDictionary<string,int>();
  for(;w.Elapsed.TotalSeconds<secs&&fails<8;seed++){ var log=new List<string>(); try{ One(new Random(seed),damage,log,st);}catch(Exception e){fails++; File.AppendAllText(outp,$"### {seed}\n{string.Join("\n",log.Skip(Math.Max(0,log.Count-15)))}\n{e}\n\n");} }
  File.AppendAllText(outp,$"=== {from}..{seed-1} failures {fails} "+string.Join(" ",st.Select(x=>x.Key+"="+x.Value))+"\n"); Assert.Equal(0,fails); }
 static void One(Random r,bool damage,List<string> log,SortedDictionary<string,int> st){
  void S(string k){st.TryGetValue(k,out var c);st[k]=c+1;} void Ck(bool ok,string m){ if(!ok) throw new Exception("MISMATCH "+m); }
  using var z=new LocalZone(new[]{"UTC","Europe/Moscow","America/New_York","Europe/Vienna"}[r.Next(4)]);
  var zone=TimeZoneInfo.FindSystemTimeZoneById(new[]{"Europe/Moscow","America/New_York","Europe/Vienna"}[r.Next(3)]); var off=new[]{-11,-5,3,14}[r.Next(4)];
  DateTime D(){switch(r.Next(5)){case 0:return DateTime.MinValue;case 1:return DateTime.MaxValue;case 2:return U(r.Next(1,1600)*TimeSpan.TicksPerMinute);case 3:return new DateTime(9999,12,31,23,59,59,DateTimeKind.Utc).AddMinutes(-r.Next(1600));default:return new DateTime(2020,r.Next(2)==0?11:10,r.Next(2)==0?1:25,0,0,0,DateTimeKind.Utc).AddMinutes(10*r.Next(60));}}
  BsonValue Id(){switch(r.Next(4)){case 0:return r.Next(100000);case 1:return new BsonDocument{["d"]=D()};case 2:return new BsonArray{D(),1};default:return D();}}
  string T(BsonValue v)=>v.IsDateTime?"D"+v.UtcInstant.Ticks:v.IsDocument?"{"+string.Join(",",v.AsDocument.Select(x=>x.Key+T(x.Value)))+"}":v.IsArray?"["+string.Join(",",v.AsArray.Select(T))+"]":v.ToString();
  var cnt=r.Next(4,40); var ids=new Dictionary<string,BsonValue>(); while(ids.Count<cnt){var i=Id();ids[T(i)]=i;}
  var all=ids.Values.ToArray(); BsonDocument Doc(BsonValue id,int n,BsonValue t)=>new BsonDocument{["_id"]=id,["n"]=n,["t"]=t,["s"]="abc"};
  var docs=all.Select((x,i)=>Doc(x,i,D())).ToArray(); var bad=-1; var stale=r.Next(3)>0;
  // keys: a wrong key of the same length that no other uses
  var used=new HashSet<string>(ids.Keys); var keys=docs.Select(d=>{ if(!stale||r.Next(3)==0) return d["_id"]; var k=X3Run.V3Key(d["_id"],off,zone); return used.Add(T(k))?k:d["_id"]; }).ToArray();
  if(!damage) for(var k=r.Next(1,4);k>0;k--){ int a=r.Next(cnt),b=r.Next(cnt); if(a!=b&&all[a].Type==all[b].Type&&!all[a].IsNumber){ docs[a]["_id"]=docs[b]["_id"]; if(r.Next(2)==0) keys[a]=docs[b]["_id"]; } }
  using var file=new TempFile(); var inOrder=true;
  using(var e=new LiteEngine(new EngineSettings{Filename=file.Filename,CompactStorage=damage?CompactStorageMode.Legacy:CompactStorageMode.Auto})){
   e.EnsureIndex("rows","t","$.t",false); e.EnsureIndex("rows","n","$.n",true); e.Insert("rows",docs.Select((d,i)=>{var c=new BsonDocument(d);c["_id"]=all[i];return c;}),BsonAutoId.Int32);
   if(damage){ bad=r.Next(cnt);
    // the file must stay pending for reasons other than the damage in half of the runs
   }
   Tx(e,t=>{var s=t.CreateSnapshot(LockMode.Write,"rows",false);var x=new IndexService(s,Collation.Default,uint.MaxValue);var data=new DataService(s,uint.MaxValue);
    var nodes=all.Select(i=>x.Find(s.CollectionPage.PK,i,false,1)).ToArray();
    for(var i=0;i<cnt;i++){ data.Update(s.CollectionPage,nodes[i].DataBlock,docs[i]); nodes[i].SetKeyOfSameLength(keys[i]); }
    if(bad>=0){ var pg=s.GetPage<DataPage>(nodes[bad].DataBlock.PageID); var bl=pg.GetBlock(nodes[bad].DataBlock.Index); if(r.Next(2)==0) bl.Buffer[6]=0xFF; else bl.Buffer[r.Next(0,bl.Buffer.Count-1)]=(byte)r.Next(256); pg.IsDirty=true; }
    return true;});
   var re=r.Next(2)==0; RepeatedLocalHour_Tests.V3Relink(e,"rows",k=>re?X3Run.V3Key(k,off,zone):k,1); inOrder=Tx(e,t=>{var s=t.CreateSnapshot(LockMode.Read,"rows",false); return IndexDateKeys.IsInOrder(s,new IndexService(s,Collation.Default,uint.MaxValue),s.CollectionPage.PK,Collation.Default);}); e.Checkpoint(); }
  OrderedIndexFixtures.SetRevision(file.Filename,null,(byte)r.Next(1,3));
  if(damage){ // only when the decoder really refuses it
   using var db=new LiteDatabase(new ConnectionString{Filename=file.Filename,ReadOnly=true}); try{ db.GetCollection("rows").FindAll().ToList(); S("harmless"); return; }catch(Exception e){ S("dmg:"+e.GetType().Name); } }
  var anyWrong=keys.Where((k,i)=>T(k)!=T(docs[i]["_id"])).Any()||!inOrder; S("inOrder"+inOrder);
  var model=docs.Select((d,i)=>(d,i)).Where(x=>x.i!=bad).ToDictionary(x=>x.i,x=>x.d); var next=1000;
  log.Add("rows "+string.Join(" ; ",docs.Select((d,i)=>i+":"+T(d["_id"])+"/"+T(keys[i])))+" bad "+bad);
  bool Dup(BsonValue id)=>model.Values.Count(d=>T(d["_id"])==T(id))>1; bool Dups()=>model.Values.GroupBy(d=>T(d["_id"])).Any(g=>g.Count()>1);
  for(var open=0;open<3;open++){
   using var db=new LiteDatabase(file.Filename); var p=OrderedIndexFixtures.Pending(db); log.Add("open pending="+p); S("pending"+p); Ck(p==(damage?true:Dups()),"pending "+p);
   var rows=db.GetCollection("rows");
   void All(){ if(damage){ foreach(var d in model.Values){ var f=rows.FindOne("$.n = "+d["n"].AsInt32); Ck(f!=null&&T(f)==T(d),"find n "+T(d["_id"])); if(anyWrong) continue; try{ f=rows.FindById(d["_id"]); Ck(f!=null&&T(f)==T(d),"find "+T(d["_id"])); S("findOk"); }catch(Exception x) when(!x.Message.StartsWith("MISMATCH")){ S("findScanFails"); Ck(anyWrong,"FindById fails though the primary key is right: "+x.Message); } } return; }
    var got=rows.FindAll().Select(T).OrderBy(x=>x,StringComparer.Ordinal).ToArray(); Ck(got.SequenceEqual(model.Values.Select(T).OrderBy(x=>x,StringComparer.Ordinal)),"all rows");
    foreach(var d in model.Values){ var f=rows.FindById(d["_id"]); Ck(f!=null&&T(f["_id"])==T(d["_id"])&&(Dup(d["_id"])||T(f)==T(d)),"find "+T(d["_id"])); }
    var t=D(); Ck(rows.Count("$.t = @0",t)==model.Values.Count(d=>T(d["t"])==T(t)),"count t"); Ck(rows.Count("$.t >= @0",t)==model.Values.Count(d=>d["t"].UtcInstant>=t),"count t>="); 
    var q=model.Values.ElementAt(r.Next(model.Count))["_id"]; Ck(rows.Count("$._id = @0",q)==model.Values.Count(d=>T(d["_id"])==T(q)),"count _id"); }
   All();
   for(var i=r.Next(4,16);i>0&&model.Count>2;i--){ var kv=model.ElementAt(r.Next(model.Count)); var n=kv.Key; var id=kv.Value["_id"]; var dup=Dup(id);
    var trans=r.Next(4)==0; var saved=model.ToDictionary(x=>x.Key,x=>new BsonDocument(x.Value)); if(trans) db.BeginTrans(); var threw=false;
    try{ switch(r.Next(7)){
     case 0:{ log.Add("updateMany "+n+" "+T(id)); S("updateMany"); var t=D(); try{ Ck(rows.UpdateMany(BsonExpression.Create("{ t: @0 }",t),"$.n = "+n)==1,"updateMany"); model[n]["t"]=t; }catch(LiteException x) when(x.ErrorCode==LiteException.INDEX_DUPLICATE_KEY&&dup){ threw=true; } break; }
     case 1:{ log.Add("deleteMany "+n+" "+T(id)); S("deleteMany"); Ck(rows.DeleteMany("$.n = "+n)==1,"deleteMany"); model.Remove(n); break; }
     case 2:{ log.Add("delete "+n+" "+T(id)); S("delete"); if(dup) break; Ck(rows.Delete(id),"delete"); model.Remove(n); break; }
     case 3:{ log.Add("insert existing "+T(id)); S("insertDup"); try{ rows.Insert(Doc(id,next++,D())); Ck(false,"accepted duplicate"); }catch(LiteException x) when(x.ErrorCode==LiteException.INDEX_DUPLICATE_KEY){ threw=true; } break; }
     case 4:{ var d=Doc(id,n,D()); log.Add("update "+T(id)); S("update"); try{ Ck(rows.Update(d),"update"); Ck(!dup,"update chose"); model[n]=d; }catch(LiteException x) when(x.ErrorCode==LiteException.INDEX_DUPLICATE_KEY&&dup){ threw=true; } break; }
     case 5:{ var d=Doc(id,n,D()); log.Add("upsert "+T(id)); S("upsert"); try{ Ck(!rows.Upsert(d),"upsert"); Ck(!dup,"upsert chose"); model[n]=d; }catch(LiteException x) when(x.ErrorCode==LiteException.INDEX_DUPLICATE_KEY&&dup){ threw=true; } break; }
     default:{ var nid=Id(); if(model.Values.Any(d=>T(d["_id"])==T(nid))||bad>=0&&T(docs[bad]["_id"])==T(nid)) break; var d=Doc(nid,next,D()); log.Add("insert "+T(nid)); S("insert"); try{ rows.Insert(d); model[next]=d; }catch(LiteException x) when(p&&x.ErrorCode==LiteException.INDEX_DUPLICATE_KEY){ S("insertRefused"); threw=true; } next++; break; } }
    }catch(Exception x) when(!x.Message.StartsWith("MISMATCH")){ throw new Exception("op failed "+log.Last(),x); }
    if(trans){ if(threw||r.Next(2)==0){ log.Add("rollback"); db.Rollback(); model=saved; } else db.Commit(); }
    All(); }
   if(open==1&&!damage){ foreach(var g in model.Values.GroupBy(d=>T(d["_id"])).Where(g=>g.Count()>1).ToArray()) foreach(var d in g.Skip(1).ToArray()){ log.Add("clean "+d["n"]); Ck(rows.DeleteMany("$.n = "+d["n"].AsInt32)==1,"clean"); model.Remove(d["n"].AsInt32); } All(); }
  } }
}}
