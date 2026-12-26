// The loop of LiteDB's UninterruptedLock around a plain ReaderWriterLockSlim; 8 workers, random interrupts.
using System.Reflection; using System.Threading; using System; using System.Linq; using System.Diagnostics;
class P { static void Main(string[] a){
 bool interrupt = a.Length<2 || a[1]!="none"; int hangs=0, rounds=int.Parse(a[0]);
 for(int r=0;r<rounds;r++){ var l=new ReaderWriterLockSlim(); long stop=0; long ops=0;
  void Do(Action f){ while(true) try{ f(); return; } catch(ThreadInterruptedException){} }
  var ts=Enumerable.Range(0,8).Select(i=>new Thread(()=>{ var rnd=new Random(i+r*100); while(Volatile.Read(ref stop)==0){
    if(rnd.Next(4)==0){ Do(l.EnterWriteLock); Thread.SpinWait(200); Do(l.ExitWriteLock);} else { Do(l.EnterReadLock); Thread.SpinWait(100); Do(l.ExitReadLock);} Interlocked.Increment(ref ops);} }){IsBackground=true}).ToArray();
  foreach(var t in ts) t.Start(); var w=Stopwatch.StartNew(); var q=new Random(r);
  while(w.ElapsedMilliseconds<4000){ if(interrupt) ts[q.Next(8)].Interrupt(); Thread.Sleep(q.Next(2)); }
  Volatile.Write(ref stop,1); bool ok=ts.All(t=>t.Join(3000));
  if(!ok){ hangs++; object F(string n)=>typeof(ReaderWriterLockSlim).GetField(n,BindingFlags.NonPublic|BindingFlags.Instance)?.GetValue(l);
   Console.WriteLine($"HANG round {r} ops={ops} alive={ts.Count(t=>t.IsAlive)} owners=0x{F("_owners"):x} writeWaiters={F("_numWriteWaiters")} readWaiters={F("_numReadWaiters")} writer={F("_writeLockOwnerId")} state={F("_waiterStates")}"); }
 }
 Console.WriteLine($"{Environment.Version} interrupt={interrupt}: {hangs} hangs in {rounds} rounds"); } }
