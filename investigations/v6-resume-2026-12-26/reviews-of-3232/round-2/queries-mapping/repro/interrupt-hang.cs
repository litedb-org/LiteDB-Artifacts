using LiteDB; using System.Diagnostics;
int hangs=0; var total=Stopwatch.StartNew(); int rounds=0;
while(total.Elapsed.TotalSeconds<75 && hangs<2){ rounds++; var f=$"/tmp/intr{rounds}.db"; File.Delete(f); var db=new LiteDatabase(f); var c=db.GetCollection("d"); for(int i=0;i<50;i++) c.Insert(new BsonDocument{["_id"]=i,["v"]=0});
 int stop=0; long ops=0; var other=new System.Collections.Concurrent.ConcurrentDictionary<string,int>();
 var ts=Enumerable.Range(0,8).Select(k=>new Thread(()=>{var r=new Random(k); while(Volatile.Read(ref stop)==0){ try{ if(k<3) c.Upsert(new BsonDocument{["_id"]=r.Next(50),["v"]=k}); else c.FindById(r.Next(50)); Interlocked.Increment(ref ops);}catch(ThreadInterruptedException){}catch(Exception e){while(true)try{other.AddOrUpdate(e.GetType().Name,1,(a,b)=>b+1);break;}catch(ThreadInterruptedException){}} }}){IsBackground=true}).ToArray();
 foreach(var t in ts)t.Start(); var q=new Random(rounds); var w=Stopwatch.StartNew(); while(w.ElapsedMilliseconds<3000){ ts[q.Next(8)].Interrupt(); Thread.SpinWait(q.Next(20000)); }
 stop=1; bool ok=ts.All(t=>t.Join(4000)); long before=ops; 
 if(!ok){hangs++; var fresh=Task.Run(()=>c.Count()); Console.WriteLine($"HANG round {rounds}: ops={ops} threads alive={ts.Count(t=>t.IsAlive)} a new never-interrupted reader finished in 5 s: {fresh.Wait(5000)}");} else db.Dispose(); if(other.Count>0) Console.WriteLine(string.Join(",",other)); }
Console.WriteLine($"{hangs} hangs in {rounds} rounds"); Environment.Exit(0);
