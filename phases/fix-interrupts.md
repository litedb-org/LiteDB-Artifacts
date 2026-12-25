# Thread.Interrupt in LiteDB v6: every wait and what was decided

Branch `v6/review-fixes-interrupts`, base `15992ab07`. The rule comes from the orchestrator's brief and the
decision for each wait from the implementing agent. Nothing here is a decision of the owner.

Rule: an interrupt may make the interrupted call fail, or be handed back to its thread after the call finished.
It never leaves shared state behind, never makes another thread wait, and never stops the engine for others.

How a wait was decided:

1. The decision is made for each lock object. As soon as one release, publication, completion or close takes it,
   all uses take `UninterruptedLock`, except admissions and waits that are long on purpose. One lock with two
   forms would need a reason at every line.
2. A wait that may end by an interrupt has changed nothing yet, or its caller cleans up.
3. A lock that an interrupt reaches only when it is contended counts the same as a wait.
4. Events and semaphores of the runtime (`ManualResetEventSlim.Set`, `SemaphoreSlim.Release`, the exits of
   `ReaderWriterLockSlim`) take locks of their own and can throw as well: the helper repeats them.
5. A handler that ends every exception gives an interrupt back (`UninterruptedLock.HandBack`), where a wait that
   may be interrupted can be inside: opening a snapshot, the idle checkpoint, the log sweep, the coordinator's grant.
6. `ConcurrentBag` was replaced in `StreamPool` and `SortDisk`: its take holds a lock of its own that an
   interrupt can leave half done, and it cannot be wrapped from outside.

7. On Windows (net8.0, net10.0, durable commits) the log's writer is open for overlapped I/O. `FileStream` waits for that like for a
   lock, and an interrupt ended the wait inside a header journal, a cleared slot or an encrypted block: the engine stopped for
   everybody. `WalFileStream` now sends every read and write of that file through `WalFileWrite`, which waits in the system.

What stays open:

- `ReaderWriterLockSlim` keeps the counts of its waiters under a spin lock of its own. Two interrupts within one
  long spin of it could leave a count behind. That is in the runtime; the only effect we know of is a wake-up too many.
- `CancellationTokenSource.Cancel`, `ConcurrentDictionary` and `ThreadLocal` have short internal locks. A dictionary
  throws before it changes anything. The other two were not changed.
- Not checked: how the managed named mutexes of .NET 10 treat an interrupt inside their release.
- .NET Framework: an interrupt can end the load of an assembly with a `FileLoadException`, which is an `IOException`. The open now
  loads the assemblies of spans and pools; whether another assembly can be loaded late in a commit was not searched for.
- `Thread.Interrupt` is not supported by Native AOT on Windows (`PlatformNotSupportedException`), so nothing of this
  can happen there.

The lists name file and line on the branch's last commit.

Tests, and what they show on `15992ab07` (the product as it was, plus the test hook):

| Test | Without the fix |
| --- | --- |
| `A_reader_returns_its_lease_and_its_pin` (lease, pin) | 1 lease, 1 pin left |
| `A_rollback_finishes` (lease, pin, collection), `A_commit_finishes`, `A_checkpoint_opens_the_transaction_gate_again` | the next write: "Engine closed after a transaction completion failure" |
| `A_handle_call_ends_so_that_Dispose_returns` | the call stays registered |
| `A_failed_open_lets_the_next_open_of_the_file_go_on` | the next open still waits after 20 s |
| `An_open_publishes_its_engine_so_that_somebody_closes_it` | the file stays open |
| `A_statement_that_fails_before_its_pin_leaves_no_collection_locked` | lock timeout of the next write |
| `Dispose_waits_for_the_teardown_on_another_thread` | `Dispose` returns while the files are still open |
| `A_page_that_was_read_does_not_stay_in_state_loading` (2) | 1 loading page left |
| `A_commit_closes_the_engine_of_the_call` | an acknowledged commit of the other connection is lost |
| `A_call_gives_the_mutex_back` | the other connection still waits after 20 s |
| `A_waiter_that_gives_up_does_not_take_the_mutex` (6 rows) | 4 of 6 rows wait for ever; two-file `insert` and one-file `transaction` pass there too |
| `A_commit_succeeds_when_its_checkpoint_waits_for_a_reader` | the next write: engine closed |
| `InterruptStress_Tests` | Direct: a foreign exception (`KeyNotFoundException`); both Shared forms: a thread that waits for ever |
| `Interrupted_cap_eviction_still_closes_the_oldest` | the oldest stays in the idle set |

## Must finish (interrupt handed back afterwards) (472)


**LiteDB/Engine/Disk/DiskService.Checkpoint.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 38: `using (UninterruptedLock.Enter(stream))`
- 50: `using (UninterruptedLock.Enter(stream)) SyncLogBarrier(stream);`

**LiteDB/Engine/Disk/DiskService.Checksums.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 232: `using (UninterruptedLock.Enter(_writer.Value)) _checksums.Forget(transactionID);`

**LiteDB/Engine/Disk/DiskService.Dispose.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 60: `using (UninterruptedLock.Enter(writer))`

**LiteDB/Engine/Disk/DiskService.DurableFlush.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 38: `using (UninterruptedLock.Enter(data))`
- 106: `using (UninterruptedLock.Enter(stream))`
- 143: `using (UninterruptedLock.Enter(stream))`

**LiteDB/Engine/Disk/DiskService.FileVersion.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 44: `using (UninterruptedLock.Enter(writer))`
- 48: `using (UninterruptedLock.Enter(stream))`

**LiteDB/Engine/Disk/DiskService.Retirement.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 19: `private Stream WalWriter => _writer.IsValueCreated ? _writer.Value : UninterruptedLock.Finish(() => _writer.Value);`

**LiteDB/Engine/Disk/DiskService.SchemaCache.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 19: `using (UninterruptedLock.Enter(_schemaCacheLock))`
- 38: `using (UninterruptedLock.Enter(_schemaCacheLock))`
- 45: `using (UninterruptedLock.Enter(_schemaCacheLock))`
- 60: `using (UninterruptedLock.Enter(_schemaCacheLock))`

**LiteDB/Engine/Disk/DiskService.WalSlots.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 112: `using (UninterruptedLock.Enter(stream))`

**LiteDB/Engine/Disk/DiskService.WalWrite.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 53: `using (UninterruptedLock.Enter(stream))`

**LiteDB/Engine/Disk/DiskService.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 348: `using (UninterruptedLock.Enter(stream))`

**LiteDB/Engine/Disk/MemoryCache.Writable.cs**: publication, pin and release of pages. An interrupt left a page in state Loading (finding) or its pin

- 19: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Engine/Disk/MemoryCache.cs**: publication, pin and release of pages. An interrupt left a page in state Loading (finding) or its pin

- 72: `using (UninterruptedLock.Enter(_sync))`
- 117: `using (UninterruptedLock.Enter(_sync))`
- 132: `using (UninterruptedLock.Enter(_sync))`
- 159: `using (UninterruptedLock.Enter(_sync))`
- 171: `using (UninterruptedLock.Enter(_sync)) return this.PublishWritableLocked(page, false);`
- 176: `using (UninterruptedLock.Enter(_sync))`
- 211: `using (UninterruptedLock.Enter(_sync))`
- 222: `using (UninterruptedLock.Enter(_sync))`
- 315: `using (UninterruptedLock.Enter(_sync))`
- 335: `using (UninterruptedLock.Enter(_sync))`
- 351: `using (UninterruptedLock.Enter(_sync))`
- 372: `using (UninterruptedLock.Enter(_sync))`
- 437: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Engine/Disk/StreamFactory/SharedFileHandles.cs**: handle and position lists: a skipped return leaks a file handle or a sort area

- 93: `using (UninterruptedLock.Enter(_lock))`
- 105: `using (UninterruptedLock.Enter(_lock)) valid &= generation == _generation;`
- 113: `using (UninterruptedLock.Enter(_lock)) Invalidated++;`
- 121: `using (UninterruptedLock.Enter(_lock)) Opened++;`
- 125: `else using (UninterruptedLock.Enter(_lock)) Reused++;`
- 145: `using (UninterruptedLock.Enter(_lock))`
- 158: `using (UninterruptedLock.Enter(_lock))`
- 175: `using (UninterruptedLock.Enter(_lock))`

**LiteDB/Engine/Disk/StreamFactory/StreamFactory.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 70: `using (UninterruptedLock.Enter(_stream))`
- 112: `using (UninterruptedLock.Enter(_stream))`
- 143: `using (UninterruptedLock.Enter(_stream))`

**LiteDB/Engine/Disk/StreamFactory/StreamPool.cs**: `Lazy` keeps an exception of its factory: an interrupted open of the writer would refuse every later write. The factory waits only through the helper

- 37: `_writer = new Lazy<Stream>(() => this.CreateWriter(appendOnly), true);`

**LiteDB/Engine/Disk/StreamFactory/StreamPool.cs**: handle and position lists: a skipped return leaks a file handle or a sort area

- 75: `using (UninterruptedLock.Enter(_pool)) _pool.Push(stream);`
- 88: `using (UninterruptedLock.Enter(_pool))`
- 117: `using (UninterruptedLock.Enter(_openGate))`
- 134: `using (UninterruptedLock.Enter(_openGate))`
- 161: `using (UninterruptedLock.Enter(_openGate))`
- 162: `UninterruptedLock.WaitUntil(_openGate, () => !this.OpensByPath || _opening == 0);`

**LiteDB/Engine/Disk/Streams/ConcurrentStream.cs**: a write, flush or length change of the file that belongs to a commit, checkpoint or close; position and content of the shared stream

- 42: `using (UninterruptedLock.Enter(_stream))`
- 54: `using (UninterruptedLock.Enter(_stream))`
- 65: `using (UninterruptedLock.Enter(_stream))`
- 77: `using (UninterruptedLock.Enter(_stream))`
- 101: `using (UninterruptedLock.Enter(_stream))`
- 117: `using (UninterruptedLock.Enter(_stream))`
- 132: `using (UninterruptedLock.Enter(_stream))`

**LiteDB/Engine/DisposeElection.cs**: close: who disposes, and what the close waits for

- 37: `using (UninterruptedLock.Enter(_gate))`
- 39: `UninterruptedLock.WaitUntil(_gate, () => _completed || _owner == null || _owner == thread);`
- 48: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Engine/EngineState.cs**: close: who disposes, and what the close waits for

- 138: `else using (UninterruptedLock.Enter(_closeGate)) _closeReturnedEarly = true;`
- 153: `using (UninterruptedLock.Enter(_closeGate))`
- 168: `using (UninterruptedLock.Enter(_closeGate))`
- 185: `using (UninterruptedLock.Enter(_closeGate))`
- 186: `UninterruptedLock.WaitUntil(_closeGate, () => _closeFinished);`

**LiteDB/Engine/Pages/HeaderPage.cs**: publication of the header by commit, rollback and checkpoint

- 163: `using (UninterruptedLock.Enter(this.PublicationLock)) _collections = collections;`
- 226: `using (UninterruptedLock.Enter(this.PublicationLock))`
- 237: `using (UninterruptedLock.Enter(this.PublicationLock))`
- 249: `using (UninterruptedLock.Enter(this.PublicationLock)) _collections[name] = (int)pageID;`
- 259: `using (UninterruptedLock.Enter(this.PublicationLock)) _collections.Remove(name);`
- 269: `using (UninterruptedLock.Enter(this.PublicationLock))`
- 286: `using (UninterruptedLock.Enter(this.PublicationLock))`

**LiteDB/Engine/Services/CheckpointBackoff.cs**: end of a checkpoint

- 52: `using (UninterruptedLock.Enter(_sync))`
- 77: `using (UninterruptedLock.Enter(_sync))`
- 87: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Engine/Services/CollectionLock.cs**: release, and leaving the queue after a failed wait

- 72: `using (UninterruptedLock.Enter(_lock))`
- 86: `using (UninterruptedLock.Enter(_lock))`
- 98: `if (head != null) UninterruptedLock.Set(head.Value);`

**LiteDB/Engine/Services/SnapShot.cs**: commit, rollback and the end of a transaction; each step of the release runs

- 95: `using (UninterruptedLock.Enter(_header.PublicationLock))`

**LiteDB/Engine/Services/TransactionGate.cs**: release, and leaving the queue after a failed wait

- 32: `get { using (UninterruptedLock.Enter(_sync)) return _readers.ContainsKey(Thread.CurrentThread); }`
- 37: `get { using (UninterruptedLock.Enter(_sync)) return _writer == Thread.CurrentThread; }`
- 42: `get { using (UninterruptedLock.Enter(_sync)) return _readerCount; }`
- 49: `using (UninterruptedLock.Enter(_sync)) return _readers.TryGetValue(Thread.CurrentThread, out var count) ? count : 0;`
- 57: `using (UninterruptedLock.Enter(_sync)) return _readers.ContainsKey(owner);`
- 81: `using (UninterruptedLock.Enter(_sync))`
- 130: `using (UninterruptedLock.Enter(_sync))`
- 158: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Engine/Services/TransactionMonitor.cs**: commit, rollback and the end of a transaction; each step of the release runs

- 70: `private void DisposeExplicitAborted() => UninterruptedLock.Finish(_explicitAborted.Dispose);`
- 317: `UninterruptedLock.Finish(() => _explicitAborted.Value = true);`

**LiteDB/Engine/Services/TransactionService.Rollback.cs**: commit, rollback and the end of a transaction; each step of the release runs

- 64: `using (UninterruptedLock.Enter(_header))`

**LiteDB/Engine/Services/TransactionService.cs**: commit, rollback and the end of a transaction; each step of the release runs

- 54: `internal Snapshot[] CopySnapshots() { using (UninterruptedLock.Enter(_snapshots)) return this.Snapshots.ToArray(); }`
- 82: `using (UninterruptedLock.Enter(_openCursors))`
- 103: `public int OpenCursorCount { get { using (UninterruptedLock.Enter(_openCursors)) return _openCursors.Count; } }`
- 105: `public void AddCursor(CursorInfo cursor) { using (UninterruptedLock.Enter(_openCursors)) _openCursors.Add(cursor); }`
- 107: `public void RemoveCursor(CursorInfo cursor) { using (UninterruptedLock.Enter(_openCursors)) _openCursors.Remove(cursor);`
- 176: `using (UninterruptedLock.Enter(_snapshots))`
- 187: `using (UninterruptedLock.Enter(_snapshots)) _snapshots[collection] = snapshot;`
- 387: `using (UninterruptedLock.Enter(_header))`
- 394: `using (UninterruptedLock.Enter(_header.PublicationLock)) this.PersistAndConfirm();`
- 428: `using (UninterruptedLock.Enter(_snapshots))`

**LiteDB/Engine/Services/WalCommitGroup.cs**: the group and the index have to follow what the log already holds; release of read leases

- 69: `using (UninterruptedLock.Enter(header))`
- 92: `using (UninterruptedLock.Enter(_sync)) { }`
- 99: `using (UninterruptedLock.Enter(_sync))`
- 109: `using (UninterruptedLock.Enter(_disk.WalWriterLock))`
- 142: `using (UninterruptedLock.Enter(_disk.WalWriterLock))`
- 159: `using (UninterruptedLock.Enter(_disk.WalWriterLock)) ownsFailure = BeginStop(failure);`

**LiteDB/Engine/Services/WalIndexService.Checkpoint.cs**: the group and the index have to follow what the log already holds; release of read leases

- 30: `using (UninterruptedLock.EnterRead(_indexLock)) { return _index.Count == 0 || _backfillVersion >= _currentReadVersion; }`
- 36: `using (UninterruptedLock.EnterWrite(_indexLock))`
- 51: `using (UninterruptedLock.EnterWrite(_indexLock))`
- 207: `commit = UninterruptedLock.Enter(_getCommitLock());`
- 209: `index = UninterruptedLock.EnterWrite(_indexLock);`
- 210: `writer = UninterruptedLock.Enter(_disk.WalWriterLock);`

**LiteDB/Engine/Services/WalIndexService.OptOutRepair.cs**: the group and the index have to follow what the log already holds; release of read leases

- 25: `using (UninterruptedLock.EnterRead(_indexLock)) { version = _currentReadVersion; }`

**LiteDB/Engine/Services/WalIndexService.Reclamation.cs**: the group and the index have to follow what the log already holds; release of read leases

- 65: `using (UninterruptedLock.EnterRead(_indexLock))`

**LiteDB/Engine/Services/WalIndexService.Snapshot.cs**: the group and the index have to follow what the log already holds; release of read leases

- 43: `using (UninterruptedLock.EnterWrite(_indexLock))`
- 89: `using (UninterruptedLock.EnterRead(_indexLock))`

**LiteDB/Engine/Services/WalIndexService.cs**: the group and the index have to follow what the log already holds; release of read leases

- 61: `using (UninterruptedLock.EnterRead(_indexLock))`
- 82: `var index = UninterruptedLock.EnterWrite(_indexLock);`
- 132: `using (UninterruptedLock.EnterRead(_indexLock))`
- 176: `using (UninterruptedLock.EnterWrite(_indexLock))`

**LiteDB/Engine/Sort/SortDisk.cs**: handle and position lists: a skipped return leaks a file handle or a sort area

- 65: `using (UninterruptedLock.Enter(_freePositions)) _freePositions.Push(position);`
- 74: `using (UninterruptedLock.Enter(_freePositions))`

**LiteDB/Engine/Structures/HandleCallLifetime.cs**: end of a call: `Dispose` of the database waits for it

- 14: `internal bool Running { get { using (UninterruptedLock.Enter(_gate)) return _running; } }`
- 26: `using (UninterruptedLock.Enter(_gate)) { _running = false; Monitor.PulseAll(_gate); }`
- 28: `internal void Refuse() { using (UninterruptedLock.Enter(_gate)) _closing = true; }`
- 48: `using (UninterruptedLock.Enter(_calls)) { call.Exit(); _calls.Remove(call); Monitor.PulseAll(_calls); }`
- 50: `internal bool Running { get { using (UninterruptedLock.Enter(_calls)) return _calls.Count != 0; } }`
- 51: `internal void Refuse() { using (UninterruptedLock.Enter(_calls)) _closing = true; }`
- 54: `using (UninterruptedLock.Enter(_calls)) UninterruptedLock.WaitUntil(_calls, () => _calls.Count == 0);`

**LiteDB/Client/Coordinated/CoordinatedEngine.cs**: release, close, end of a session

- 143: `using (UninterruptedLock.Enter(_roleLock))`
- 300: `using (UninterruptedLock.Enter(_roleLock))`

**LiteDB/Client/Coordinated/CoordinatorClient.Snapshots.cs**: release, close, end of a session

- 339: `using (UninterruptedLock.Enter(_leaseLock))`

**LiteDB/Client/Coordinated/CoordinatorClient.cs**: release, close, end of a session

- 192: `using (UninterruptedLock.Enter(_leaseLock))`

**LiteDB/Client/Coordinated/CoordinatorGate.cs**: release, close, end of a session

- 43: `using (UninterruptedLock.Enter(_sync))`
- 75: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Coordinated/CoordinatorHost.cs**: release, close, end of a session

- 51: `get { using (UninterruptedLock.Enter(_sessions)) return _sessions.Count; }`
- 143: `using (UninterruptedLock.Enter(_sessions))`
- 178: `using (UninterruptedLock.Enter(_sessions)) _sessions.RemoveAll(session => ReferenceEquals(session.Stream, stream));`
- 248: `UninterruptedLock.Finish(_accept.Join);`
- 250: `using (UninterruptedLock.Enter(_sessions)) sessions = new List<(Thread, Stream)>(_sessions);`
- 252: `foreach (var session in sessions) UninterruptedLock.Finish(() => session.Thread.Join(TimeSpan.FromSeconds(10)));`

**LiteDB/Client/Coordinated/CoordinatorMutex.cs**: release, close, end of a session

- 59: `UninterruptedLock.Wait(ready);`
- 67: `UninterruptedLock.Finish(thread.Join);`
- 82: `UninterruptedLock.Set(_release);`
- 83: `UninterruptedLock.Finish(_owner.Join);`

**LiteDB/Client/Coordinated/CoordinatorSignals.cs**: release, close, end of a session

- 52: `UninterruptedLock.Set(_halt);`
- 53: `if (!ReferenceEquals(Thread.CurrentThread, _heartbeat)) UninterruptedLock.Finish(_heartbeat.Join);`
- 63: `using (UninterruptedLock.Enter(_sync))`
- 72: `using (UninterruptedLock.Enter(_sync))`
- 82: `using (UninterruptedLock.Enter(_sync))`
- 91: `using (UninterruptedLock.Enter(_sync))`
- 117: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Direct/DirectProcessHost.cs**: publication and teardown of an entry; an entry stayed in state Opening (finding)

- 109: `using (UninterruptedLock.Enter(Gate))`
- 170: `using (UninterruptedLock.Enter(Gate))`
- 183: `using (UninterruptedLock.Enter(Gate))`
- 211: `using (UninterruptedLock.Enter(_lifecycle))`
- 216: `using (UninterruptedLock.Enter(Gate))`
- 258: `using (UninterruptedLock.Enter(_lifecycle))`
- 261: `using (UninterruptedLock.Enter(Gate))`
- 300: `using (UninterruptedLock.Enter(Gate))`
- 328: `using (UninterruptedLock.Enter(Gate))`
- 345: `using (UninterruptedLock.Enter(Gate))`

**LiteDB/Client/Shared/NativeAdmission.PathFence.cs**: release of a path lock and of the lock files, and the bookkeeping that belongs to an acquired one

- 105: `using (UninterruptedLock.Enter(PathLocks))`
- 136: `using (UninterruptedLock.Enter(PathLocks))`
- 162: `using (UninterruptedLock.Enter(PathLocks)) PathLocks[path] = file;`

**LiteDB/Client/Shared/NativeAdmission.Replacement.cs**: release of a path lock and of the lock files, and the bookkeeping that belongs to an acquired one

- 54: `using (UninterruptedLock.Enter(Gate))`
- 117: `using (UninterruptedLock.Enter(Gate))`

**LiteDB/Client/Shared/NativeAdmission.Storage.cs**: release of a path lock and of the lock files, and the bookkeeping that belongs to an acquired one

- 126: `using (UninterruptedLock.Enter(Gate)) return OpenUnlocked(settings, reason);`

**LiteDB/Client/Shared/NativeAdmission.cs**: release of a path lock and of the lock files, and the bookkeeping that belongs to an acquired one

- 104: `using (UninterruptedLock.Enter(Gate))`
- 226: `using (UninterruptedLock.Enter(Gate))`
- 250: `using (UninterruptedLock.Enter(Gate))`
- 302: `using (UninterruptedLock.Enter(Gate))`
- 325: `using (UninterruptedLock.Enter(Gate))`
- 340: `using (UninterruptedLock.Enter(Gate))`
- 370: `using (UninterruptedLock.Enter(Gate))`

**LiteDB/Client/Shared/SharedConnectionLease.cs**: lease, reader slot, page or lock file that other connections see

- 207: `catch { UninterruptedLock.Set(_releaseDone); throw; }`
- 211: `finally { UninterruptedLock.Set(_releaseDone); }`
- 214: `UninterruptedLock.Set(_releaseDone);`
- 222: `if (!ReferenceEquals(_releaser, Thread.CurrentThread) && !UninterruptedLock.Wait(_releaseDone, SharedEngine.DisposeCallW`

**LiteDB/Client/Shared/SharedCoordinationPage.cs**: lease, reader slot, page or lock file that other connections see

- 102: `using (UninterruptedLock.Enter(_writeLock))`
- 120: `using (UninterruptedLock.Enter(_writeLock))`
- 127: `using (UninterruptedLock.Enter(_writeLock))`
- 138: `using (UninterruptedLock.Enter(_writeLock)) return this.TryReadCore(out status, checkRevocation: true);`
- 145: `using (UninterruptedLock.Enter(_writeLock)) return this.TryReadCore(out status, checkRevocation: false);`
- 178: `using (UninterruptedLock.Enter(_writeLock))`
- 190: `using (UninterruptedLock.Enter(_writeLock))`
- 200: `using (UninterruptedLock.Enter(_writeLock))`
- 211: `using (UninterruptedLock.Enter(_writeLock))`
- 224: `using (UninterruptedLock.Enter(_writeLock))`
- 234: `using (UninterruptedLock.Enter(_writeLock))`
- 300: `using (UninterruptedLock.Enter(_writeLock)) this.Close();`

**LiteDB/Client/Shared/SharedEngine.Calls.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 49: `using (UninterruptedLock.Enter(_useLock)) return _admitted.TryGetValue(Environment.CurrentManagedThreadId, out var depth`
- 262: `using (UninterruptedLock.Enter(_useLock))`
- 282: `using (UninterruptedLock.Enter(_useLock))`
- 284: `UninterruptedLock.WaitUntil(_useLock, DisposeCallWait, () =>`

**LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 28: `internal bool HasCachedSnapshot { get { using (UninterruptedLock.Enter(_snapshotGate)) return _cachedSnapshot != null; }`
- 143: `using (UninterruptedLock.Enter(_snapshotGate))`
- 162: `using (UninterruptedLock.Enter(_snapshotGate)) _readPacer.RecordDelay(delay, Stopwatch.GetTimestamp() - started);`
- 166: `using (UninterruptedLock.Enter(_snapshotGate))`
- 196: `using (UninterruptedLock.Enter(_useLock)) this.AdmitLocked();`
- 239: `using (UninterruptedLock.Enter(_snapshotGate))`
- 258: `using (UninterruptedLock.Enter(_snapshotGate))`
- 269: `using (UninterruptedLock.Enter(_snapshotGate)) _readPacer.RecordWork(ticks);`
- 293: `using (UninterruptedLock.Enter(_snapshotGate)) snapshot.HadStreamingReader = true;`
- 314: `using (UninterruptedLock.Enter(_snapshotGate))`
- 331: `using (UninterruptedLock.Enter(_snapshotGate))`
- 364: `using (UninterruptedLock.Enter(_snapshotGate))`

**LiteDB/Client/Shared/SharedEngine.Coordination.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 91: `using (UninterruptedLock.Enter(_snapshotGate))`
- 102: `using (UninterruptedLock.Enter(_snapshotGate))`

**LiteDB/Client/Shared/SharedEngine.Disposal.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 16: `using (UninterruptedLock.Enter(_useLock))`
- 36: `using (UninterruptedLock.Enter(_useLock))`
- 54: `using (UninterruptedLock.Enter(_useLock))`

**LiteDB/Client/Shared/SharedEngine.Handles.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 169: `using (UninterruptedLock.Enter(_shared._useLock))`

**LiteDB/Client/Shared/SharedEngine.Parking.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 62: `using (UninterruptedLock.Enter(_useLock))`
- 84: `using (UninterruptedLock.Enter(_useLock))`
- 96: `if (parking) using (UninterruptedLock.Enter(_useLock)) _parked = false;`
- 112: `using (UninterruptedLock.Enter(_localReaders)) if (_localReaders.Count != 0) return false;`
- 123: `using (UninterruptedLock.Enter(_useLock)) pins = new List<SharedMutexPin>(_endingPins);`
- 138: `using (UninterruptedLock.Enter(_transactionEnd)) _lost = null;`
- 140: `using (UninterruptedLock.Enter(_useLock)) _parked = false;`

**LiteDB/Client/Shared/SharedEngine.PinRelease.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 36: `using (UninterruptedLock.Enter(_useLock))`
- 47: `using (UninterruptedLock.Enter(_useLock))`
- 67: `internal int EndingPinCount { get { using (UninterruptedLock.Enter(_useLock)) return _endingPins.Count; } }`
- 98: `using (UninterruptedLock.Enter(_useLock))`
- 102: `overdue = !UninterruptedLock.WaitUntil(_useLock, DisposeCallWait - Waited(), () => !this.OthersAcquiring(current));`
- 146: `finally { UninterruptedLock.Set(_disposeDone); }`
- 168: `using (UninterruptedLock.Enter(_useLock)) if (_acquiring.ContainsKey(Thread.CurrentThread)) return;`
- 169: `UninterruptedLock.Wait(_disposeDone, DisposeCallWait);`

**LiteDB/Client/Shared/SharedEngine.Query.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 62: `using (UninterruptedLock.Enter(_useLock))`
- 78: `using (UninterruptedLock.Enter(_useLock))`
- 297: `using (UninterruptedLock.Enter(_useLock)) _mutexSnapshots.Add(locked);`
- 432: `using (UninterruptedLock.Enter(_useLock))`

**LiteDB/Client/Shared/SharedEngine.ReaderCleanupDiagnostics.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 22: `get { using (UninterruptedLock.Enter(_readerCleanup)) return string.Join("; ", _readerCleanup); }`
- 30: `using (UninterruptedLock.Enter(_readerCleanup))`

**LiteDB/Client/Shared/SharedEngine.Readers.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 43: `using (UninterruptedLock.Enter(_localReaders))`
- 53: `using (UninterruptedLock.Enter(_localReaders))`
- 77: `using (UninterruptedLock.Enter(_localReaders)) return _localReaders.ContainsKey(thread);`
- 118: `using (UninterruptedLock.Enter(_useLock)) this.AdmitLocked();`
- 178: `using (UninterruptedLock.Enter(_useLock))`
- 207: `using (UninterruptedLock.Enter(_useLock))`
- 334: `using (UninterruptedLock.Enter(_useLock))`
- 411: `UninterruptedLock.Finish(() => Thread.Sleep(10));`
- 428: `var entered = UninterruptedLock.Finish(() => _owner.TryEnter(out foundAbandoned, scoped: this.CanScope));`

**LiteDB/Client/Shared/SharedEngine.Transactions.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 52: `using (UninterruptedLock.Enter(_transactionEnd))`
- 67: `using (UninterruptedLock.Enter(_transactionEnd))`
- 126: `using (UninterruptedLock.Enter(_useLock))`
- 238: `using (UninterruptedLock.Enter(_transactionEnd)) claim = this.ClaimTransaction();`
- 319: `using (UninterruptedLock.Enter(_transactionEnd)) return this.RemoveLostLocked(Thread.CurrentThread);`
- 358: `using (UninterruptedLock.Enter(_transactionEnd))`
- 401: `using (UninterruptedLock.Enter(_useLock))`
- 407: `using (UninterruptedLock.Enter(_transactionEnd))`

**LiteDB/Client/Shared/SharedEngine.Waiters.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 34: `using (UninterruptedLock.Enter(_snapshotGate)) request = (MappedReads?.RequestWriterTurn(System.Environment.TickCount64)`
- 127: `using (UninterruptedLock.Enter(_waitersLock)) _mutexWaiters++;`
- 132: `using (UninterruptedLock.Enter(_waitersLock))`
- 141: `using (UninterruptedLock.Enter(_waitersLock))`

**LiteDB/Client/Shared/SharedEngine.cs**: start and end of a call, reader and transaction on the connection; the close waits for these counts

- 186: `using (UninterruptedLock.Enter(_useLock))`
- 268: `using (UninterruptedLock.Enter(_useLock))`
- 300: `using (UninterruptedLock.Enter(_useLock))`
- 437: `finally { if (!deferred) UninterruptedLock.Set(_disposeDone); }`
- 447: `using (UninterruptedLock.Enter(_useLock)) pin = _pin;`

**LiteDB/Client/Shared/SharedIdleTicker.cs**: registration and end of lingering connections; the close waits for the work it takes over

- 69: `using (UninterruptedLock.Enter(L))`
- 98: `using (UninterruptedLock.Enter(L))`
- 107: `internal static void DrainEnded() { using (UninterruptedLock.Enter(L)) _draining--; }`
- 112: `using (UninterruptedLock.Enter(L)) Set.RemoveAll(entry => ReferenceEquals(entry.Table, table));`
- 133: `using (UninterruptedLock.Enter(TickGate))`
- 139: `using (UninterruptedLock.Enter(L)) copy = Set.ToArray();`
- 163: `using (UninterruptedLock.Enter(L))`
- 188: `using (UninterruptedLock.Enter(L))`
- 198: `if (!victim.Table.EvictForCap(victim.Interval)) using (UninterruptedLock.Enter(L)) Set.Remove(victim);`
- 262: `using (UninterruptedLock.Enter(WorkGate))`
- 304: `using (UninterruptedLock.Enter(WorkGate))`
- 344: `using (UninterruptedLock.Enter(WorkGate))`
- 370: `using (UninterruptedLock.Enter(L)) _shutdown = true;`
- 381: `using (UninterruptedLock.Enter(L))`
- 389: `using (UninterruptedLock.Enter(WorkGate))`
- 390: `UninterruptedLock.WaitUntil(WorkGate, budget, () => _quickThread == null && _slowThread == null && _detached == 0);`
- 394: `internal static int Count { get { using (UninterruptedLock.Enter(L)) return Set.Count; } }`
- 395: `internal static bool Armed { get { using (UninterruptedLock.Enter(L)) return _armed; } }`
- 396: `internal static bool IsShutdown { get { using (UninterruptedLock.Enter(L)) return _shutdown; } }`
- 397: `internal static bool HasTimer { get { using (UninterruptedLock.Enter(L)) return _timer != null; } }`
- 398: `internal static bool WorkerRunning { get { using (UninterruptedLock.Enter(WorkGate)) return _quickThread != null || _slo`
- 399: `internal static int Draining { get { using (UninterruptedLock.Enter(L)) return _draining; } }`
- 402: `using (UninterruptedLock.Enter(L)) return Set.Exists(entry => ReferenceEquals(entry.Table, table));`

**LiteDB/Client/Shared/SharedLocalTransactionOwner.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 37: `using (UninterruptedLock.Enter(_gate))`
- 77: `using (UninterruptedLock.Enter(_gate))`
- 87: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Shared/SharedLockFile.cs**: lease, reader slot, page or lock file that other connections see

- 65: `get { using (UninterruptedLock.Enter(_sync)) return _holds > 0; }`
- 94: `using (UninterruptedLock.Enter(_sync))`
- 131: `using (UninterruptedLock.Enter(_sync))`
- 143: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Shared/SharedMemoryFinalClose.cs**: lease, reader slot, page or lock file that other connections see

- 62: `try { held = UninterruptedLock.Finish(() => bootstrap.WaitOne(0)); } catch (AbandonedMutexException) { held = true; }`
- 70: `mainHeld = UninterruptedLock.Finish(() =>`

**LiteDB/Client/Shared/SharedMemoryMap.cs**: lease, reader slot, page or lock file that other connections see

- 74: `using (UninterruptedLock.EnterWrite(_wakeLifetime))`
- 102: `using (UninterruptedLock.EnterRead(_wakeLifetime)) _wake.Wake();`
- 112: `using (UninterruptedLock.EnterRead(_wakeLifetime))`

**LiteDB/Client/Shared/SharedMemoryReaderTable.Linger.cs**: lease, reader slot, page or lock file that other connections see

- 109: `internal bool Idle { get { using (UninterruptedLock.Enter(_gate)) return _idle; } }`
- 117: `using (UninterruptedLock.Enter(_gate))`
- 132: `internal bool IdleCheckpointDue { get { using (UninterruptedLock.Enter(_gate)) return _facades == 1 && _versions.Count =`
- 138: `internal bool LastWritableFacade { get { using (UninterruptedLock.Enter(_gate)) return _writableFacades == 1; } }`
- 274: `using (UninterruptedLock.Enter(_gate))`
- 316: `using (UninterruptedLock.Enter(_gate))`
- 351: `using (UninterruptedLock.Enter(_gate))`
- 365: `using (UninterruptedLock.Enter(_gate)) requested = _requestedDrain;`
- 398: `using (UninterruptedLock.Enter(_gate))`
- 408: `using (UninterruptedLock.Enter(_gate)) if (--_inspecting == 0) Monitor.PulseAll(_gate);`
- 412: `internal long IdleInterval { get { using (UninterruptedLock.Enter(_gate)) return _idle ? _idleInterval : 0; } }`
- 455: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Shared/SharedMemoryReaderTable.Parking.cs**: lease, reader slot, page or lock file that other connections see

- 37: `using (UninterruptedLock.Enter(_gate))`
- 67: `using (UninterruptedLock.Enter(_gate))`
- 118: `using (UninterruptedLock.Enter(_gate)) if (!this.ParkableLocked()) return Refused("participant-in-use");`
- 129: `using (UninterruptedLock.Enter(_gate))`
- 154: `using (UninterruptedLock.Enter(_gate)) return _idle && _parked != null && _parkedFingerprint.Equals(fingerprint);`
- 167: `using (UninterruptedLock.Enter(_gate))`
- 199: `internal SharedEngine ParkedConnection { get { using (UninterruptedLock.Enter(_gate)) return _parked; } }`

**LiteDB/Client/Shared/SharedMemoryReaderTable.cs**: lease, reader slot, page or lock file that other connections see

- 48: `using (UninterruptedLock.Enter(_gate))`
- 62: `using (UninterruptedLock.Enter(_gate))`
- 71: `public int[] LocalReaders() { using (UninterruptedLock.Enter(_gate)) return _versions.Keys.ToArray(); }`
- 79: `using (UninterruptedLock.Enter(_gate))`
- 86: `internal bool EndMaintenance() { using (UninterruptedLock.Enter(_gate)) return --_maintenanceDepth == 0; }`
- 90: `internal bool Closed { get { using (UninterruptedLock.Enter(_gate)) return _references == 0 && !_closing; } }`
- 91: `internal bool HasReaders { get { using (UninterruptedLock.Enter(_gate)) return _versions.Count != 0; } }`
- 214: `using (UninterruptedLock.Enter(_gate))`
- 219: `UninterruptedLock.WaitUntil(_gate, () => _inspecting == 0);`
- 269: `using (UninterruptedLock.Enter(_gate))`
- 284: `using (UninterruptedLock.Enter(_gate))`
- 342: `get { using (UninterruptedLock.Enter(_gate)) return _references != 0 && _writer.OptedOutLeaseVisible; }`
- 363: `using (UninterruptedLock.Enter(_gate))`
- 380: `using (UninterruptedLock.Enter(_gate))`
- 392: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Shared/SharedMemoryTruncate.cs**: lease, reader slot, page or lock file that other connections see

- 41: `try { lease._held = UninterruptedLock.Finish(() => lease._bootstrap.WaitOne(0)); }`

**LiteDB/Client/Shared/SharedMemoryWriter.cs**: lease, reader slot, page or lock file that other connections see

- 37: `using (UninterruptedLock.Enter(_writerGate))`
- 42: `using (UninterruptedLock.Enter(_writerGate))`
- 50: `using (UninterruptedLock.Enter(_writerGate)) return SharedMemoryReaderTable.Scan(Authority, _writerDepth != 0 && !Fenced`
- 59: `using (UninterruptedLock.Enter(_writerGate))`
- 69: `using (UninterruptedLock.Enter(_writerGate)) { EnsureWriter(); _restorable = false; }`
- 73: `using (UninterruptedLock.Enter(_writerGate))`
- 92: `using (UninterruptedLock.Enter(_writerGate))`
- 113: `using (UninterruptedLock.Enter(_writerGate))`
- 129: `using (UninterruptedLock.Enter(_writerGate))`
- 149: `using (UninterruptedLock.Enter(_writerGate))`
- 180: `using (UninterruptedLock.Enter(_writerGate))`
- 236: `using (UninterruptedLock.Enter(_writerGate))`
- 288: `using (UninterruptedLock.Enter(_writerGate))`
- 300: `using (UninterruptedLock.Enter(_writerGate))`
- 357: `using (UninterruptedLock.Enter(_writerGate)) { EnsureWriter(); SetVersion(version); }`
- 380: `using (UninterruptedLock.Enter(_writerGate))`
- 395: `using (UninterruptedLock.Enter(_writerGate))`
- 414: `using (UninterruptedLock.Enter(_writerGate))`
- 429: `using (UninterruptedLock.Enter(_writerGate))`

**LiteDB/Client/Shared/SharedMutexOwner.Holder.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 18: `using (UninterruptedLock.Enter(_sync))`
- 69: `using (UninterruptedLock.Enter(_sync))`
- 81: `using (UninterruptedLock.Enter(_sync)) { UninterruptedLock.Release(_gate); UninterruptedLock.Set(_released); }`
- 83: `else UninterruptedLock.Set(_done);`
- 106: `using (UninterruptedLock.Enter(_sync))`
- 118: `using (UninterruptedLock.Enter(_sync))`
- 137: `using (UninterruptedLock.Enter(_sync)) { UninterruptedLock.Release(_gate); UninterruptedLock.Set(_released); }`

**LiteDB/Client/Shared/SharedMutexOwner.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 73: `get { using (UninterruptedLock.Enter(_sync)) return _owner != null && ReferenceEquals(_scope.Owner, Thread.CurrentThread`
- 80: `if (!_scope.Take(block, out abandoned)) { UninterruptedLock.Release(_gate); return false; }`
- 81: `using (UninterruptedLock.Enter(_sync))`
- 89: `catch { UninterruptedLock.Release(_gate); throw; }`
- 112: `get { using (UninterruptedLock.Enter(_sync)) return _holder != null; }`
- 117: `public int Generation { get { using (UninterruptedLock.Enter(_sync)) return _generation; } }`
- 121: `get { using (UninterruptedLock.Enter(_sync)) return ReferenceEquals(_owner, Thread.CurrentThread); }`
- 127: `get { using (UninterruptedLock.Enter(_sync)) return _owner != null; }`
- 177: `using (UninterruptedLock.Enter(_sync))`
- 212: `finally { UninterruptedLock.Release(_gate); }`
- 226: `using (UninterruptedLock.Enter(_sync))`
- 241: `finally { UninterruptedLock.Release(_gate); }`
- 249: `public void WaitForRelease() => UninterruptedLock.Wait(_released);`
- 253: `using (UninterruptedLock.Enter(_sync))`
- 267: `if (!this.Send(command)) { UninterruptedLock.Release(_gate); return false; }`
- 269: `using (UninterruptedLock.Enter(_sync))`
- 278: `UninterruptedLock.Release(_gate);`
- 291: `using (UninterruptedLock.Enter(_sync))`
- 310: `UninterruptedLock.Release(_gate);`
- 320: `using (UninterruptedLock.Enter(_send))`
- 322: `using (UninterruptedLock.Enter(_sync))`
- 331: `UninterruptedLock.Set(_posted);`
- 350: `using (UninterruptedLock.Enter(_send))`
- 362: `else UninterruptedLock.Wait(_done);`
- 369: `using (UninterruptedLock.Enter(_sync))`
- 378: `UninterruptedLock.Set(_posted);`
- 384: `using (UninterruptedLock.Enter(_sync))`
- 401: `UninterruptedLock.Wait(_done);`
- 408: `UninterruptedLock.Wait(_done);`

**LiteDB/Client/Shared/SharedMutexPin.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 88: `internal bool IsIdle { get { using (UninterruptedLock.Enter(_sync)) return _accepting && _operations == 0 && _holds == 0`
- 90: `internal bool Accepting { get { using (UninterruptedLock.Enter(_sync)) return _accepting; } }`
- 93: `internal bool WaiterSeen { get { using (UninterruptedLock.Enter(_sync)) return _waiterSeen; } }`
- 107: `using (UninterruptedLock.Enter(_sync))`
- 154: `UninterruptedLock.Wait(_released);`
- 189: `using (UninterruptedLock.Enter(_sync))`
- 199: `using (UninterruptedLock.Enter(_sync))`
- 208: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Shared/SharedMutexPin.cs**: `Set` of an operating system event does not wait

- 236: `_signal.Set();`

**LiteDB/Client/Shared/SharedMutexPin.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 267: `using (UninterruptedLock.Enter(_sync)) return _tenure != null && _operations == 0 && _holds == 0 && this.TryEnter();`
- 274: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Shared/SharedMutexPin.cs**: `Set` of an operating system event does not wait

- 291: `_signal.Set();`

**LiteDB/Client/Shared/SharedMutexPin.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 297: `using (UninterruptedLock.Enter(_sync))`
- 311: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Shared/SharedMutexPin.cs**: `Set` of an operating system event does not wait

- 321: `_signal.Set();`

**LiteDB/Client/Shared/SharedMutexPin.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 330: `using (UninterruptedLock.Enter(_sync))`
- 343: `using (UninterruptedLock.Enter(_sync)) return ReferenceEquals(thread, this.Owner) && _operations > 0;`
- 354: `public bool WaitEnded(TimeSpan timeout) => UninterruptedLock.Wait(_released, timeout);`
- 359: `UninterruptedLock.Wait(_released);`
- 382: `UninterruptedLock.Set(_acquired);`
- 383: `UninterruptedLock.Set(_released);`
- 388: `UninterruptedLock.Set(_acquired);`
- 398: `using (UninterruptedLock.Enter(_sync))`
- 423: `UninterruptedLock.Set(_released);`
- 432: `using (UninterruptedLock.Enter(_sync))`
- 457: `using (UninterruptedLock.Enter(_sync))`

**LiteDB/Client/Shared/SharedReaderCleanup.cs**: registration and end of lingering connections; the close waits for the work it takes over

- 42: `using (UninterruptedLock.Enter(TimerGate)) if (!TimerPaused) Drain();`

**LiteDB/Client/Shared/SharedReaderRegistry.cs**: lease, reader slot, page or lock file that other connections see

- 51: `using (UninterruptedLock.Enter(_gate)) if (_slots != null && !_disposed) return _slots.Lease(version);`
- 68: `using (UninterruptedLock.Enter(_gate))`
- 77: `internal System.IO.FileStream[] LeaseFiles { get { using (UninterruptedLock.Enter(_gate)) return _slots?.LeaseFiles; } }`
- 82: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Shared/SharedReaderSlots.cs**: lease, reader slot, page or lock file that other connections see

- 92: `using (UninterruptedLock.Enter(_gate))`
- 162: `using (UninterruptedLock.Enter(_gate))`
- 237: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Shared/SharedSnapshotCache.cs**: lease, reader slot, page or lock file that other connections see

- 36: `using (UninterruptedLock.Enter(Gate))`
- 66: `using (UninterruptedLock.Enter(Gate))`

**LiteDB/Client/Shared/SharedTransactionOwnership.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 40: `using (UninterruptedLock.Enter(Gate))`
- 56: `using (UninterruptedLock.Enter(Gate))`
- 76: `using (UninterruptedLock.Enter(Gate))`

**LiteDB/Client/Shared/SharedWriterRequests.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 23: `internal bool Pending { get { using (UninterruptedLock.Enter(_gate)) return _queue.Count != 0; } }`
- 30: `using (UninterruptedLock.Enter(_gate))`
- 49: `using (UninterruptedLock.Enter(_gate))`
- 125: `using (UninterruptedLock.Enter(_gate))`
- 181: `using (UninterruptedLock.Enter(_gate))`
- 208: `internal int WaitingCount { get { using (UninterruptedLock.Enter(_gate)) return _queue.Count; } }`

**LiteDB/Client/Shared/SharedWriterTenure.cs**: hand-over and release of the writer mutex; withdrawal of a request

- 43: `using (UninterruptedLock.Enter(_gate))`
- 56: `using (UninterruptedLock.Enter(_gate)) _queued = true;`
- 62: `using (UninterruptedLock.Enter(_gate))`
- 90: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Client/Transactions/LiteTransaction.cs**: end of a call: `Dispose` of the database waits for it

- 51: `get { using (UninterruptedLock.Enter(_gate)) return ReferenceEquals(_executing, Thread.CurrentThread); }`
- 57: `get { using (UninterruptedLock.Enter(_gate)) return _executing != null; }`
- 63: `using (UninterruptedLock.Enter(_gate)) if (_executing != null) Monitor.Wait(_gate, milliseconds);`
- 69: `using (UninterruptedLock.Enter(_gate)) _closing = true;`
- 76: `using (UninterruptedLock.Enter(_gate))`
- 124: `using (UninterruptedLock.Enter(_gate)) _disposed = true;`
- 152: `using (UninterruptedLock.Enter(_gate))`
- 176: `using (UninterruptedLock.Enter(_gate))`
- 196: `using (UninterruptedLock.Enter(_gate)) { pending = _deferred; _deferred = null; }`
- 235: `using (UninterruptedLock.Enter(_gate))`
- 270: `using (UninterruptedLock.Enter(_gate)) _deferred = null;`
- 427: `using (UninterruptedLock.Enter(_gate))`
- 442: `using (UninterruptedLock.Enter(_gate))`
- 456: `using (UninterruptedLock.Enter(_gate))`
- 459: `UninterruptedLock.WaitUntil(_gate, () => _executing == null);`
- 471: `finally { using (UninterruptedLock.Enter(_gate)) _disposed = true; }`

**LiteDB/Client/Transactions/TransactionHandles.cs**: end of a call: `Dispose` of the database waits for it

- 35: `internal int ActiveCount { get { using (UninterruptedLock.Enter(_gate)) return _active.Count; } }`
- 48: `using (UninterruptedLock.Enter(_gate))`
- 58: `using (UninterruptedLock.Enter(_gate))`
- 68: `using (UninterruptedLock.Enter(_gate))`
- 80: `using (UninterruptedLock.Enter(_gate)) _active.Remove(transaction);`
- 89: `using (UninterruptedLock.Enter(_gate))`
- 113: `using (UninterruptedLock.Enter(_gate))`
- 123: `if (!ReferenceEquals(finisher, Thread.CurrentThread) && !UninterruptedLock.Wait(_finished, CloseCallWait))`
- 140: `using (UninterruptedLock.Enter(_gate))`
- 155: `finally { UninterruptedLock.Set(_finished); }`
- 171: `using (UninterruptedLock.Enter(_gate))`
- 172: `if (!UninterruptedLock.WaitUntil(_gate, CloseCallWait - clock.Elapsed, () => run.Settled))`
- 209: `using (UninterruptedLock.Enter(_gate))`

**LiteDB/Utils/Extensions/IOExceptionExtensions.cs**: short retry of an operation on a file that is being released

- 39: `UninterruptedLock.Finish(() => System.Threading.Thread.Sleep(timerInMilliseconds));`

**LiteDB/Utils/UninterruptedLock.cs**: the helper itself

- 33: `Monitor.TryEnter(gate) ? new UninterruptedLock(gate, Mode.Monitor, false) : Wait(gate, Mode.Monitor);`
- 46: `if (mode == Mode.Monitor) Monitor.Enter(gate);`
- 47: `else if (mode == Mode.Read) ((ReaderWriterLockSlim)gate).EnterReadLock();`
- 48: `else ((ReaderWriterLockSlim)gate).EnterWriteLock();`
- 130: `signal.Set();`
- 146: `gate.Release();`
- 164: `if (limit == Timeout.InfiniteTimeSpan) return signal.Wait(limit);`
- 166: `return signal.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero);`
- 187: `try { Monitor.Wait(gate, left); }`

## May end by an interrupt (129)


**LiteDB/Engine/Disk/DiskReader.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 42: `_dataStream = new Lazy<Stream>(() => _dataPool.Rent());`
- 43: `_logStream = new Lazy<Stream>(() => _logPool.Rent());`

**LiteDB/Engine/Disk/MemoryCache.Writable.cs**: waits for another reader that loads the page; nothing taken yet. The writable form also waits before it takes anything

- 24: `Monitor.Wait(_sync);`

**LiteDB/Engine/Disk/MemoryCache.cs**: waits for another reader that loads the page; nothing taken yet. The writable form also waits before it takes anything

- 85: `Monitor.Wait(_sync);`
- 87: `LoadingWaiterResuming?.Invoke(() => Monitor.Wait(_sync));`

**LiteDB/Engine/Disk/MemoryCache.cs**: statistics for `$database` and tests; they change nothing

- 393: `public int PagesInUse { get { lock (_sync) return _pinnedPages; } }`
- 394: `public int PinnedPages { get { lock (_sync) return _pinnedPages; } }`
- 395: `public int FreePages { get { lock (_sync) return _pool.FreePages; } }`
- 396: `public int ExtendSegments { get { lock (_sync) return _pool.Segments.Count; } }`
- 398: `public int ExtendPages { get { lock (_sync) return _pool.TotalPages; } }`
- 400: `public long AllocatedBytes { get { lock (_sync) return _pool.TotalPages * (long)PAGE_SIZE; } }`
- 401: `public int WritablePages { get { lock (_sync) return _writablePages; } }`
- 402: `public int LoadingPages { get { lock (_sync) return _loadingPages; } }`
- 403: `public int ReadablePages { get { lock (_sync) return _readablePages; } }`
- 404: `public int IdleReadablePages { get { lock (_sync) return _idleReadablePages; } }`
- 405: `public long EvictedPages { get { lock (_sync) return _evictedPages; } }`
- 406: `public long ReleasedSegments { get { lock (_sync) return _pool.ReleasedSegments; } }`
- 407: `public long OverflowSegments { get { lock (_sync) return _pool.OverflowSegments; } }`
- 408: `public long FramesExamined { get { lock (_sync) return _reclaimer.FramesExamined; } }`
- 409: `public long BudgetExceeded { get { lock (_sync) return _reclaimer.BudgetExceeded; } }`
- 411: `public long Misses { get { lock (_sync) return _misses; } }`
- 416: `lock (_sync)`
- 423: `public int RetainedBySegments { get { lock (_sync) return _pool.RetainedBySegments; } }`
- 427: `lock (_sync) return _index.Values.ToArray();`
- 432: `lock (_sync) return _pool.Segments.Select(x => new WeakReference(x.Buffer)).ToArray();`

**LiteDB/Engine/Engine/DirectHost.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 23: `_systemCollections = new Lazy<System.Collections.Generic.Dictionary<string, SystemCollection>>(this.CreateSystemCollecti`

**LiteDB/Engine/LiteEngine.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 160: `_systemCollections = new Lazy<Dictionary<string, SystemCollection>>(this.CreateSystemCollections);`

**LiteDB/Engine/Services/CollectionLock.cs**: acquisition; the `finally` that leaves the queue uses the helper

- 32: `lock (_lock)`
- 49: `lock (_lock)`
- 67: `TransactionWaitBudget.Wait(request.Value, remaining);`

**LiteDB/Engine/Services/ConversionWait.cs**: pause before a try; no lock taken by it. The drain ends early and gives the interrupt back

- 100: `TransactionWaitBudget.Block(() => Thread.Sleep(pause));`

**LiteDB/Engine/Services/LockService.cs**: acquisition of the transaction gate; it leaves the waiter lists through the helper

- 70: `if (_transaction.TryEnterReadLock(timeout, owner) == false)`
- 137: `if (_transaction.TryEnterWriteLock(timeout) == false) throw LiteException.LockTimeout("exclusive", timeout);`
- 170: `if (_transaction.TryEnterWriteLock(milliseconds) == false) return false;`

**LiteDB/Engine/Services/MappedRebuildRecovery.cs**: a try of the bootstrap mutex before anything is held

- 76: `try { held = bootstrap.WaitOne(0); } catch (System.Threading.AbandonedMutexException) { held = true; }`

**LiteDB/Engine/Services/SnapShot.cs**: inside a statement; the statement fails and its transaction rolls back

- 382: `lock (_header)`

**LiteDB/Engine/Services/Snapshot.FileVersion.cs**: inside a statement; the statement fails and its transaction rolls back

- 18: `lock (_header)`

**LiteDB/Engine/Services/Snapshot.VectorScan.cs**: inside a statement; the statement fails and its transaction rolls back

- 17: `lock (_header)`

**LiteDB/Engine/Services/TransactionGate.cs**: acquisition; a waiter leaves the queue through the helper

- 65: `lock (_sync)`
- 97: `lock (_sync)`
- 146: `TransactionWaitBudget.Wait(_sync, remaining);`

**LiteDB/Engine/Services/TransactionWaitBudget.cs**: the shared form of the long waits (writer, mutex, pin); each caller cleans up

- 77: `Monitor.Wait(gate, remaining);`
- 101: `!ready.Wait(TimeSpan.FromMilliseconds(Math.Ceiling(remaining.TotalMilliseconds))))`
- 122: `Block(() => acquired = gate.Wait(remaining < poll ? remaining : poll));`

**LiteDB/Engine/Services/WalIndexService.Drain.cs**: pause before a try; no lock taken by it. The drain ends early and gives the interrupt back

- 52: `try { Thread.Sleep(1); }`
- 91: `TransactionWaitBudget.Block(() => Thread.Sleep((int)Math.Min(hold - elapsed, elapsed < 20 ? 1 : 10)));`

**LiteDB/Engine/Sort/SortDisk.cs**: writes a private sort area; the statement fails

- 93: `lock(writer)`

**LiteDB/Engine/Sort/SortService.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 58: `_reader = new Lazy<Stream>(() => _disk.GetReader());`

**LiteDB/Engine/Structures/HandleCallLifetime.cs**: admission of a call: nothing is counted before the lock is taken

- 17: `lock (_gate)`
- 39: `lock (_calls)`

**LiteDB/Client/Coordinated/CoordinatedEngine.cs**: `_roleLock` covers an election, which may take seconds. `Lost` and `Dispose` use the helper

- 56: `lock (_roleLock) this.Elect();`
- 62: `get { lock (_roleLock) return _host != null; }`
- 74: `get { lock (_roleLock) return _client; }`
- 79: `get { lock (_roleLock) return _host; }`
- 91: `lock (_roleLock)`

**LiteDB/Client/Coordinated/CoordinatedEngine.cs**: retry of an election or a session, before anything is held

- 127: `Thread.Sleep(20);`

**LiteDB/Client/Coordinated/CoordinatedEngine.cs**: `_roleLock` covers an election, which may take seconds. `Lost` and `Dispose` use the helper

- 133: `lock (_roleLock)`

**LiteDB/Client/Coordinated/CoordinatorClient.Snapshots.cs**: a try or a getter; the release of the lease uses the helper

- 54: `get { lock (_leaseLock) return _current != null; }`
- 64: `lock (_leaseLock)`
- 357: `lock (_leaseLock)`

**LiteDB/Client/Coordinated/CoordinatorGate.cs**: admission; `Exit` and `Open` use the helper

- 32: `lock (_sync)`
- 34: `while (_closed) Monitor.Wait(_sync);`
- 61: `lock (_sync)`
- 66: `if (remaining <= TimeSpan.Zero || !Monitor.Wait(_sync, remaining)) return false;`

**LiteDB/Client/Coordinated/CoordinatorHost.cs**: takeover at open, or the heartbeat thread; a failed takeover gives its marker back

- 125: `Thread.Sleep(20);`

**LiteDB/Client/Coordinated/CoordinatorSignals.cs**: takeover at open, or the heartbeat thread; a failed takeover gives its marker back

- 42: `while (!_halt.Wait(CoordinatorStatusPage.HeartbeatPeriodMilliseconds)) _page.Beat();`

**LiteDB/Client/Coordinated/CoordinatorStatusPage.cs**: takeover at open, or the heartbeat thread; a failed takeover gives its marker back

- 249: `Thread.Sleep(HeartbeatTimeoutMilliseconds + 2 * HeartbeatPeriodMilliseconds);`

**LiteDB/Client/Direct/DirectProcessHost.cs**: an open waits for another open or teardown of the file; it owns no entry yet (`Maintain`: no state)

- 147: `Monitor.Wait(Gate);`
- 192: `if (waiting != null) lock (waiting._lifecycle) { }`
- 326: `lock (_lifecycle)`

**LiteDB/Client/Mapper/Linq/LinqBindingEvaluator.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 27: `return new Lazy<Func<List<Expression>, object>>(() => lambda.Compile(preferInterpretation: true));`

**LiteDB/Client/Mapper/Linq/LinqExpressionCache.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 119: `_evaluators = new Lazy<Func<List<Expression>, object>>[slots.Length];`

**LiteDB/Client/Shared/DatabaseCoordinationLock.cs**: retry while a lock file is opened; the constructor closes the handle

- 47: `System.Threading.Thread.Sleep(WindowsProbeDelayMilliseconds);`

**LiteDB/Client/Shared/DatabaseFileIdentity.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 202: `private static readonly Lazy<bool> _arm32 = new Lazy<bool>(DatabaseUnixNative.ResolvesLargeFileAbi);`

**LiteDB/Client/Shared/DatabaseFileLock.cs**: retry while a lock file is opened; the constructor closes the handle

- 192: `error.HResult == unchecked((int)0x80070021)) { Thread.Sleep(1 + attempt); }`
- 202: `Thread.Sleep(1 + attempt);`

**LiteDB/Client/Shared/NativeAdmission.PathFence.cs**: acquisition; an interrupted wait gives its reference and the path lock back

- 50: `try { if (!SharedNamedMutexWait.WaitOne(_mutex, PathTimeout)) throw PathBusy(); }`

**LiteDB/Client/Shared/SharedCoordinationFile.cs**: retry while a lock file is opened; the constructor closes the handle

- 70: `{ Thread.Sleep(10); }`

**LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs**: pause between tries of an open

- 160: `if (delay != 0) Thread.Sleep(delay);`

**LiteDB/Client/Shared/SharedEngine.Readers.cs**: `Dispose` of a handed-out read waits for its own calls

- 212: `while (_retainedReads != 0) Monitor.Wait(_useLock);`

**LiteDB/Client/Shared/SharedEngine.Waiters.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 147: `Engine.TransactionWaitBudget.Wait(_waitersLock, remaining);`

**LiteDB/Client/Shared/SharedEngine.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 235: `Thread.Sleep(20);`

**LiteDB/Client/Shared/SharedExclusiveRequest.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 169: `Thread.Sleep(RetryMilliseconds);`
- 192: `Thread.Sleep(RetryMilliseconds);`
- 275: `internal static bool WaitForBootstrap(Mutex bootstrap, TimeSpan wait) => SharedNamedMutexWait.WaitOne(bootstrap, wait);`

**LiteDB/Client/Shared/SharedExclusiveRequestView.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 79: `Thread.Sleep(SharedExclusiveRequest.RetryMilliseconds);`

**LiteDB/Client/Shared/SharedLocalTransactionOwner.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 55: `TransactionWaitBudget.Wait(_gate, remaining < TimeSpan.FromMilliseconds(100) ? remaining : TimeSpan.FromMilliseconds(100`

**LiteDB/Client/Shared/SharedLockFile.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 121: `Thread.Sleep(wait < left ? wait : left);`

**LiteDB/Client/Shared/SharedLogSweep.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 139: `internal static bool WaitForBootstrap(Mutex bootstrap, TimeSpan wait) => SharedNamedMutexWait.WaitOne(bootstrap, wait);`

**LiteDB/Client/Shared/SharedMainMutex.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 37: `try { held = SharedNamedMutexWait.WaitOne(_main, timeout); }`

**LiteDB/Client/Shared/SharedMemoryAuthority.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 119: `try { held = SharedNamedMutexWait.WaitOne(bootstrap, TimeSpan.FromSeconds(5)); }`
- 266: `Thread.Sleep(1);`

**LiteDB/Client/Shared/SharedMemoryMaintenance.cs**: a try of the bootstrap mutex before anything is held

- 55: `try { _held = _bootstrap.WaitOne(0); } catch (AbandonedMutexException) { _held = true; }`

**LiteDB/Client/Shared/SharedMemoryReaderTable.Linger.cs**: a read waits for a slot that is just parked or adopted, before it owns one

- 289: `Monitor.Wait(_gate, TimeSpan.FromMilliseconds(remaining));`
- 292: `Monitor.Wait(_gate);`

**LiteDB/Client/Shared/SharedMemoryReaderTable.Parking.cs**: a read waits for a slot that is just parked or adopted, before it owns one

- 43: `Monitor.Wait(_gate);`
- 172: `Monitor.Wait(_gate);`

**LiteDB/Client/Shared/SharedMemoryWriter.cs**: wait for the writer of this process, before ownership

- 183: `Monitor.Wait(_writerGate);`

**LiteDB/Client/Shared/SharedMutexOwner.cs**: a try

- 157: `if (!_gate.Wait(0))`
- 163: `if (!_gate.Wait(0)) return false;`

**LiteDB/Client/Shared/SharedMutexOwner.cs**: wait for another writer; a request that gives up is withdrawn (`Withdraw`), so the holder does not take the mutex for nobody (#3218)

- 355: `try { Engine.TransactionWaitBudget.Block(() => _done.Wait()); }`

**LiteDB/Client/Shared/SharedMutexPin.cs**: wait for another writer; a pin that gives up is marked (`_givenUp`) and released by its holder (#3218)

- 133: `try { TransactionWaitBudget.Block(() => pin._acquired.Wait()); }`

**LiteDB/Client/Shared/SharedMutexPin.cs**: the acquisition failed already; the holder ends by itself

- 141: `holder.Join();`

**LiteDB/Client/Shared/SharedMutexPin.cs**: wait for another writer; a pin that gives up is marked (`_givenUp`) and released by its holder (#3218)

- 166: `try { TransactionWaitBudget.Block(() => pin._acquired.Wait()); }`

**LiteDB/Client/Shared/SharedMutexPin.cs**: the acquisition failed already; the holder ends by itself

- 174: `holder.Join();`

**LiteDB/Client/Shared/SharedMutexTurnstile.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 115: `try { queued = SharedNamedMutexWait.WaitOne(_turn, timeout, this.Polls); }`
- 125: `try { if (!SharedNamedMutexWait.WaitOne(mutex, remaining > System.TimeSpan.Zero ? remaining : System.TimeSpan.Zero, this`
- 142: `try { if (!_turn.WaitOne(0)) return false; }`
- 147: `try { if (!mutex.WaitOne(0)) return false; }`
- 216: `if (!_turn.WaitOne(0)) return true;`
- 243: `return timeout.HasValue ? SharedNamedMutexWait.WaitOne(mutex, timeout.Value, this.Polls) : mutex.WaitOne();`
- 251: `if (mutex.WaitOne(0)) return true;`
- 259: `if (mutex.WaitOne(slice)) return true;`
- 267: `Thread.Sleep(rest.HasValue && rest.Value < pause ? rest.Value : pause);`

**LiteDB/Client/Shared/SharedNamedMutexWait.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 56: `return mutex.WaitOne(timeout);`
- 61: `if (mutex.WaitOne(0)) return true;`
- 65: `Thread.Sleep(pause < remaining ? pause : remaining);`
- 85: `if (mutex.WaitOne(slice)) return;`
- 90: `while (!mutex.WaitOne(0))`
- 93: `Thread.Sleep(PauseMilliseconds(clock.ElapsedMilliseconds));`

**LiteDB/Client/Shared/SharedParticipantRegistry.cs**: opens or tries a participant file; no entry is changed before the lock is taken

- 47: `lock (entry.Gate)`
- 145: `lock (entry.Gate)`

**LiteDB/Client/Shared/SharedRangeLocks.cs**: wait for another process at open or conversion; the catch blocks close the descriptors and give the mutex back

- 71: `Thread.Sleep(1);`
- 118: `Thread.Sleep(1);`
- 146: `if (!abandonedOwner || !System.Threading.SpinWait.SpinUntil(`

**LiteDB/Client/Shared/SharedWakeSignal.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 33: `_darwin = new Lazy<IntPtr>(() => OpenDarwin(authority));`

**LiteDB/Client/Shared/SharedWriterRequests.cs**: wait for another writer: long on purpose. The caller withdraws its request and gives the turnstile, mutex and lease back

- 38: `TransactionWaitBudget.Wait(_gate, remaining < TimeSpan.FromMilliseconds(20) ? remaining : TimeSpan.FromMilliseconds(20))`
- 65: `TransactionWaitBudget.Block(() => Thread.Sleep(1));`

**LiteDB/Client/SqlParser/SqlParser.cs**: no wait inside the factory that an interrupt can end (the pools take `UninterruptedLock`); owned by one call or computed once

- 29: `_collation = new Lazy<Collation>(() => new Collation(_engine.Pragma(Pragmas.COLLATION)));`

## Pure caches, unchanged (14)


**LiteDB/Engine/Services/VectorIndexService.cs**: random numbers

- 589: `lock (_random)`

**LiteDB/Client/Mapper/BsonMapper.Attributes.cs**: cache of values that are computed again

- 30: `lock (_attributeMappingsLock)`
- 85: `lock (_attributeMappingsLock)`
- 111: `lock (_attributeMappingsLock)`

**LiteDB/Client/Mapper/BsonMapper.ConstructorScope.cs**: cache of values that are computed again

- 86: `lock (_sync)`
- 97: `lock (_sync)`

**LiteDB/Client/Mapper/EntityMapper.cs**: cache of values that are computed again

- 93: `if (!_initializationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))`

**LiteDB/Client/Mapper/Reflection/Reflection.cs**: cache of values that are computed again

- 50: `lock (_cacheCtor)`
- 298: `lock (_cacheName)`

**LiteDB/Client/SqlParser/SqlQueryCache.cs**: cache of values that are computed again

- 17: `lock (_entries)`
- 36: `lock (_entries)`

**LiteDB/Utils/NativeLibc.cs**: cache of values that are computed again

- 89: `lock (_gate)`

**LiteDB/Utils/Randomizer.cs**: random numbers

- 16: `lock (_random)`
- 24: `lock (_random)`

## Threads the application cannot interrupt, unchanged (12)


**LiteDB/Client/Coordinated/CoordinatorMutex.cs**: runs on the holder thread, which the application cannot reach

- 39: `try { acquired = mutex.WaitOne(0); }`
- 43: `ready.Set();`
- 49: `result._release.Wait();`

**LiteDB/Client/Shared/SharedMemoryMap.cs**: wait and wake on holder threads, which the application cannot reach; `Set` of an operating system event does not wait

- 120: `_wake.Wait(milliseconds);`

**LiteDB/Client/Shared/SharedMutexOwner.Holder.cs**: holder thread

- 15: `var signaled = _posted.Wait(Poll);`

**LiteDB/Client/Shared/SharedMutexPin.cs**: holder thread

- 403: `_signal.WaitOne(Poll);`
- 467: `if (_tenure != null) _tenure.Wait();`
- 470: `_signal.WaitOne(Poll);`

**LiteDB/Client/Shared/SharedWakeSignal.cs**: wait and wake on holder threads, which the application cannot reach; `Set` of an operating system event does not wait

- 82: `_windows.Set();`
- 93: `_windows.WaitOne(milliseconds);`
- 122: `if (timer.Dispose(drained)) drained.WaitOne();`

**LiteDB/Client/Transactions/TransactionHandles.cs**: the thread that settles a closed database

- 214: `Monitor.Wait(_gate, left);`
