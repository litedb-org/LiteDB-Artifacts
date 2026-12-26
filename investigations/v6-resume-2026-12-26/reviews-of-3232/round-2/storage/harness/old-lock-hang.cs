// the PR's lock test, against the runtime's ReaderWriterLockSlim taken as the old UninterruptedLock did
int hung=0; for(int run=0;run<10;run++){ var g=new ReaderWriterLockSlim(); bool stop=false;
 void Do(Action a,ref bool i){ while(true) try{ a(); return; }catch(ThreadInterruptedException){ i=true; } }
 var ts=Enumerable.Range(0,8).Select(k=>new Thread(()=>{ while(!Volatile.Read(ref stop)) try{ bool i=false; if(k%2==0){ Do(g.EnterWriteLock,ref i); Thread.SpinWait(200); Do(g.ExitWriteLock,ref i);} else { Do(g.EnterReadLock,ref i); Thread.SpinWait(50); Do(g.ExitReadLock,ref i);} if(i) Thread.CurrentThread.Interrupt(); Thread.Sleep(0);}catch(ThreadInterruptedException){} }){IsBackground=true}).ToArray();
 foreach(var t in ts) t.Start(); var c=System.Diagnostics.Stopwatch.StartNew(); var r=new Random(run); while(c.ElapsedMilliseconds<1000) ts[r.Next(8)].Interrupt(); Volatile.Write(ref stop,true);
 int left=ts.Count(t=>!t.Join(1000)); if(left>0){ hung++; Console.WriteLine($"run {run}: {left} threads wait for ever, waiting writers {g.WaitingWriteCount}, held {g.IsWriteLockHeld} readers {g.CurrentReadCount}"); } }
Console.WriteLine($"hung {hung} of 10"); Environment.Exit(0);
