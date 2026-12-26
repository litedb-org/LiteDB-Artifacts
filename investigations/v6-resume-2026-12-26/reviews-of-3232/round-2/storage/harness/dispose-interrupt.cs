using LiteDB; using System.Collections.Concurrent;
// q <kind> <seconds> <seed> <interrupt 0/1> : Dispose beside running calls, optional Thread.Interrupt; every acknowledged commit must survive
string kind=args[0]; var end=DateTime.UtcNow.AddSeconds(double.Parse(args[1])); int seed=int.Parse(args[2]); bool intr=args[3]=="1"; int rounds=0,bad=0,acks=0; var errs=new ConcurrentDictionary<string,int>();
while(DateTime.UtcNow<end && bad<6){ var r=new Random(seed++); var dir=Directory.CreateTempSubdirectory("qq").FullName; var f=dir+"/x.db"; Stream ms=kind=="mem"?new MemoryStream():kind=="fs"?new FileStream(f,FileMode.Create,FileAccess.ReadWrite):null!; 
 var maybe=new ConcurrentDictionary<int,List<int>>(); var ack=new ConcurrentDictionary<int,int>();
 LiteDatabase Open()=>ms!=null?new LiteDatabase(ms):new LiteDatabase($"Filename={f};"+(kind=="enc"?"Password=p":kind=="cache"?"Durable Commits=false":kind=="shared"?"Connection=shared":""));
 bool ok=true;
 for(int life=0;life<4&&ok;life++){ var db=Open(); if(r.Next(2)==0) db.CheckpointSize=r.Next(1,60); bool explicitTx=r.Next(3)==0; int disposer=r.Next(3);
  var ts=Enumerable.Range(0,5).Select(t=>new Thread(()=>{ var rr=new Random(seed*50+life*7+t); var c=db.GetCollection("c"); 
    for(int i=0;i<400;i++){ int id=t*1000+rr.Next(40),v=rr.Next(1,int.MaxValue); 
     try{ if(t==4){ foreach(var d in c.Find(Query.All()).Take(rr.Next(60))) if(d["p"].AsString.Length!=d["v"].AsInt32%5000){bad++;Console.WriteLine("torn read");} continue; }
      lock(maybe) { if(!maybe.TryGetValue(id,out var l)) maybe[id]=l=new(); l.Add(v); }
      var doc=new BsonDocument{["_id"]=id,["v"]=v,["p"]=new string('k',v%5000)};
      if(explicitTx&&rr.Next(3)==0){ db.BeginTrans(); c.Upsert(doc); if(!db.Commit()) continue; } else c.Upsert(doc);
      while(true) try{ ack[id]=v; lock(maybe) maybe[id].Clear(); break; }catch(ThreadInterruptedException){} Interlocked.Increment(ref acks);
     }catch(ThreadInterruptedException){ Add(errs,"interrupted",1,(a,b)=>b+1); while(true) try{db.Rollback();break;}catch(ThreadInterruptedException){ if(Environment.GetEnvironmentVariable("NOROLL")!=null){Add(errs,"rollback left",1,(a,b)=>b+1);break;} Add(errs,"rollback interrupted",1,(a,b)=>b+1);}catch{break;} }
     catch(Exception e){ var k=e.GetType().Name+":"+(e as LiteException)?.ErrorCode+":"+e.Message.Split('\n')[0]; Add(errs,k[..Math.Min(150,k.Length)],1,(a,b)=>b+1); if(e is ObjectDisposedException||(e is LiteException)) { while(true) try{db.Rollback();break;}catch(ThreadInterruptedException){ if(Environment.GetEnvironmentVariable("NOROLL")!=null){Add(errs,"rollback left",1,(a,b)=>b+1);break;} Add(errs,"rollback interrupted",1,(a,b)=>b+1);}catch{break;} if(i>5) return; } else return; } } })).ToList();
  ts.ForEach(t=>t.Start()); var stop=DateTime.UtcNow.AddMilliseconds(r.Next(2,int.Parse(Environment.GetEnvironmentVariable("STOP")??"250")));
  while(DateTime.UtcNow<stop){ if(intr) ts[r.Next(5)].Interrupt(); Thread.Sleep(intr?r.Next(3):5); }
  var dt=new Thread(()=>{ try{db.Dispose();}catch(ThreadInterruptedException e){ Add(errs,"DISPOSE INTERRUPTED "+e.StackTrace,1,(a,b)=>b+1); }catch(Exception e){ Add(errs,"DISPOSE "+e.GetType().Name+e.Message.Split('\n')[0],1,(a,b)=>b+1);} }); dt.Start(); if(intr&&r.Next(2)==0) dt.Interrupt();
  if(!dt.Join(20000)){ Console.WriteLine($"HANG dispose seed {seed-1} life {life}"); bad++; ok=false; break; }
  foreach(var t in ts) if(!t.Join(20000)){ Console.WriteLine($"HANG worker {t.ManagedThreadId} seed {seed-1} life {life} pid {Environment.ProcessId} state {t.ThreadState}"); Console.Out.Flush(); if(args.Length>4) Thread.Sleep(600000); bad++; ok=false; break; }
  if(!ok) break;
  try{ using var v=Open(); var got=v.GetCollection("c").FindAll().ToDictionary(d=>d["_id"].AsInt32,d=>d["v"].AsInt32); 
   foreach(var k in ack.Keys.Union(maybe.Keys).Union(got.Keys)){ got.TryGetValue(k,out var g); ack.TryGetValue(k,out var a); maybe.TryGetValue(k,out var m); if(g!=a&&!(m?.Contains(g)??false)){ Console.WriteLine($"LOST {kind} seed {seed-1} life {life} id {k} got {g} ack {a} maybe {m?.Count}"); bad++; ok=false; break; } ack[k]=g; m?.Clear(); }
  }catch(Exception e){ Console.WriteLine($"REOPEN {kind} seed {seed-1} life {life} "+e.ToString()[..Math.Min(700,e.ToString().Length)]); bad++; ok=false; }
 }
 ms?.Dispose(); if(kind=="shared") LiteDatabase.ReleaseAllIdle(); if(ok) Directory.Delete(dir,true); rounds++; }
Console.WriteLine($"DONE {kind} intr={intr} rounds {rounds} acks {acks} bad {bad}"); foreach(var e in errs.OrderByDescending(x=>x.Value).Take(7)) Console.WriteLine($"   {e.Value} {e.Key}");
Environment.Exit(0);
static void Add(ConcurrentDictionary<string,int> d,string k,int n,Func<string,int,int> f){ while(true) try{ d.AddOrUpdate(k,n,f); return; }catch(ThreadInterruptedException){} }
