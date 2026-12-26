using LiteDB;
switch(args[0]){
case "sort": { // concurrent big sorts, all results compared with LINQ
  var (extra,secs,seed)=(args[1],double.Parse(args[2]),int.Parse(args[3])); var dir=Directory.CreateTempSubdirectory("srt").FullName; var f=dir+"/x.db"; var r0=new Random(seed);
  var keys=Enumerable.Range(1,40000).Select(i=>(id:i,x:r0.Next(1000000)+new string('s',150+r0.Next(120)))).ToArray();
  using(var db=new LiteDatabase($"Filename={f}{(extra.Contains("assword")?";Password=p":"")};Collation=en-US/Ordinal")) db.GetCollection("d").InsertBulk(keys.Select(k=>new BsonDocument{["_id"]=k.id,["x"]=k.x}));
  var want=keys.Select(k=>k.x).OrderBy(x=>x,StringComparer.Ordinal).ToArray(); int bad=0,n=0; var end=DateTime.UtcNow.AddSeconds(secs);
  while(DateTime.UtcNow<end&&bad<5){ using var db=new LiteDatabase($"Filename={f};{extra}");
   var ts=Enumerable.Range(0,5).Select(t=>new Thread(()=>{ try{ for(int k=0;k<2;k++){ bool desc=t%2==1; var q=db.GetCollection("d").Query(); var got=(desc?q.OrderByDescending("x"):q.OrderBy("x")).Select("{x}").ToEnumerable();
      if(t==4){ got.Take(100).Count(); continue; } int i=0; foreach(var d in got){ var w=desc?want[^(i+1)]:want[i]; if(d["x"].AsString!=w){ Interlocked.Increment(ref bad); Console.WriteLine($"MISMATCH {extra} at {i}: {d["x"].AsString[..9]} want {w[..9]}"); break; } i++; }
      if(i!=want.Length){ bad++; Console.WriteLine($"COUNT {i}"); } Interlocked.Increment(ref n); } }catch(Exception e){ Interlocked.Increment(ref bad); Console.WriteLine("ERR "+e); } })).ToList(); ts.ForEach(t=>t.Start()); ts.ForEach(t=>t.Join()); }
  LiteDatabase.ReleaseAllIdle(); Console.WriteLine($"DONE sort {extra} sorts {n} bad {bad} left: {string.Join(",",Directory.GetFiles(dir).Select(Path.GetFileName))}"); Directory.Delete(dir,true); break; }
case "names": { foreach(var c in new[]{"direct","shared"}) for(int len=200;len<=255;len+=(len<205||len>214?1:1)){ var dir=Directory.CreateTempSubdirectory("nm").FullName; var f=dir+"/"+new string('n',len-3)+".db"; string step="open",res;
   try{ using(var db=new LiteDatabase($"Filename={f};Connection={c}")){ step="put"; for(int i=0;i<30;i++) db.GetCollection("d").Upsert(new BsonDocument{["_id"]=i,["x"]=new string('z',500)}); step="sort"; db.GetCollection("d").Query().OrderBy("x").ToList(); step="checkpoint"; db.Checkpoint(); step="rebuild"; db.Rebuild(); step="put2"; db.GetCollection("d").Upsert(new BsonDocument{["_id"]=99}); step="close"; } LiteDatabase.ReleaseAllIdle(); step="reopen"; using(var db=new LiteDatabase($"Filename={f};Connection={c}")) res="ok "+db.GetCollection("d").Count(); }
   catch(Exception e){ res=$"{step}: {e.GetType().Name} {e.Message.Replace(f,"F").Replace(dir,"D")}"; res=res[..Math.Min(170,res.Length)]; if(step!="open"){ try{ using var db=new LiteDatabase($"Filename={f};Connection={c}"); res+=" | reopen "+db.GetCollection("d").Count(); }catch(Exception x){ res+=" | REOPEN FAILS "+x.Message[..Math.Min(90,x.Message.Length)]; } } else res+=" | left "+Directory.GetFileSystemEntries(dir).Length; }
   LiteDatabase.ReleaseAllIdle(); Console.WriteLine($"{c} {len} {res}"); Directory.Delete(dir,true); } break; }
case "fullsort": { // sort on a full disk, then the engine must go on
  var (f,extra)=(args[1],args[2]); using var db=new LiteDatabase($"Filename={f};{extra}"); var c=db.GetCollection("d");
  Console.WriteLine("handles "+Directory.GetFiles("/proc/self/fd").Length+" free "+new DriveInfo(Path.GetDirectoryName(f)!).AvailableFreeSpace/1024+"k");
  for(int i=0;i<12;i++){ try{ Console.Write(c.Query().OrderBy("x").Select("{x}").ToEnumerable().Count()+" "); }catch(Exception e){ if(i<2) Console.WriteLine($"sort {i}: {e.GetType().Name} {e.Message[..Math.Min(90,e.Message.Length)]}"); } }
  Console.WriteLine(); Console.WriteLine("handles "+Directory.GetFiles("/proc/self/fd").Length+" deleted "+Directory.GetFiles("/proc/self/fd").Count(x=>(new FileInfo(x).LinkTarget??"").Contains("-tmp-"))+" free "+new DriveInfo(Path.GetDirectoryName(f)!).AvailableFreeSpace/1024+"k");
  try{ c.Upsert(new BsonDocument{["_id"]=-1,["x"]="after"}); Console.WriteLine("write after: ok, count "+c.Count()); }catch(Exception e){ Console.WriteLine("write after: "+e.GetType().Name+" "+e.Message); }
  System.Diagnostics.Process.Start("mount",new[]{"-o","remount,size=300m",Path.GetDirectoryName(f)!}).WaitForExit();
  try{ var l=c.Query().OrderBy("x").Select("{x}").ToEnumerable().Select(d=>d["x"].AsString).ToList(); Console.WriteLine($"with space: {l.Count} sorted {l.SequenceEqual(l.OrderBy(x=>x,StringComparer.Ordinal))}"); }catch(Exception e){ Console.WriteLine("with space: "+e.GetType().Name+" "+e.Message); } break; }
}
