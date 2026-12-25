# Review C: PR 3174

Summary: 1 high documentation/data-safety finding and 1 low documentation/example finding. Base 5f71605a3, head 39a63f931; evaluated at stack tip 67b60845d (includes bce0a5431).

## Findings

### F1 — Copying the data file and WAL after Dispose can miss committed data while linger drains

Severity: high (documentation leads to an incomplete backup). Head: `docs/shared-one-file-linger.md:72`, `docs/release-notes.md:227`; top: `docs/shared-one-file-linger.md:72`, `docs/release-notes.md:299`.

Steps: one-file Shared, default linger, `DurableCommits=false`; insert and dispose. Copy `.db`, then the background linger expiry checkpoints and removes/truncates `-log`, then copy `-log` if present. The backup has neither the committed data nor its redo, although the original still contains the acknowledged write. The guide says copying both files needs no check, and the linger table says nothing changes them later without a peer commit. Q2 explicitly introduced a background write even without another process.

Expected: instructions must require stopping/draining lingering participants before an ordinary file copy, verifying checkpoint completion/empty WAL for a bare data copy, or obtaining one atomic filesystem snapshot of the matching pair. Merely copying both names sequentially is insufficient.

Evidence: `SharedEngine.IdleCheckpoint` defers a small opted-out WAL; `SharedMemoryReaderTable.TryPark` stamps that WAL; `SharedMemoryReaderTable.Tick` queues its drain; `SharedMemoryFinalClose.Run` opens writable storage for `idle.HasLog`, checkpoints, and releases it. Standalone reproduction in `C-sol-tests/Program.cs`, completed on Linux x64/ext4, .NET 10 (installed latest runtime10.0.11) / SDK10.0.400, Release, TestingEnabled=true, at 67b60845d. `C-sol-tests/run.log` ends:

```text
BACKUP before copy: log length=40960
BACKUP saved count=0
BACKUP original count=1
```

The reproduction copies the data file, waits 1500 ms for the ordinary default 1000 ms linger expiry, then copies the WAL if it still exists. No other writer, file fault or injected hook is involved.

Confidence: reproduced. Fix: qualify both backup instructions for Q2, explicitly require `ReleaseIdle`/`ReleaseAllIdle` and completion checks or an atomic snapshot, and remove the promise that the files cannot change after Dispose.

### F2 — The complete Shared migration example immediately deletes files still retained by default linger

Severity: low. Head: `docs/migration-v6.md:288` (Q2 program cleanup); top: `docs/migration-v6.md:414`.

The second complete C# program uses default Shared linger and executes `Directory.Delete(directory, true)` immediately after its two `using var` databases dispose. On qualified Windows .NET 8+, the last Dispose parks the participant and retains database/coordination handles for 1000 ms, so immediate cleanup can throw `IOException` while deleting the mapped sidecar/directory after printing PASS. It is also executed verbatim by `scripts/test-transaction-handle-compatibility.py:156`–169, whose runner requires exit success. This makes the documented complete program and its Windows compatibility invocation fail under the new default.

Expected: the full program runs and cleans up on every qualified platform. Evidence: default 1000 in `SharedProtocolDefaults`; `SharedConnectionLease.Dispose` -> `SharedEngine.ReleaseFromLease` -> `SharedMemoryReaderTable.TryPark`; the parked participant retains its `SharedMemoryAuthority` mapping and file handles (`SharedMemoryAuthority.Open`, `DatabaseFileIdentity.Open`); deleting the mapped `-shm` as part of the recursive directory deletion can be refused on Windows. No `ReleaseIdle` or linger override exists in the sample or extraction runner. Confidence: traced (Windows runtime unavailable). Fix: give the filename a scope available to finally and call `ReleaseIdle(filename)` after both facades dispose and before deleting; alternatively use `SharedLinger=0` in this example.

## Statement coverage and evidence (top of stack)

Repeated statements in the opening checklist, detailed sections and tables are grouped here. “Source” means inspected code, not a newly executed test. Existing test names identify coverage inspected or available, not a claim that I ran them. This is a library-user review, not a new storage qualification.

### migration-v6.md

| Guide statement(s) checked | Evidence / result |
| --- | --- |
| 5.0.21 file opens in place; writable open converts even if the application only reads; encrypted, read-only and caller-stream paths exist | `Engine/Engine/IndexMigration.cs:MigrateIndexOrdering`, `Disk/DiskService.Checksums.cs`, `LiteDatabase` constructors; `LegacyReadOnlyStream_Tests`, `LegacyWalSharedMigration_Tests`. Source matches; no whole-file forced rebuild in ordinary v5 migration. |
| Back up before conversion; 5.x cannot reopen converted files; rollback restores original backup | Checksum/header version gate and migration in `DiskService.Checksums.cs`, `FileReaderV8.Checksums.cs`, `Engine/IndexMigration.cs`; old/new format boundaries match. |
| Stop every 5.x process; no concurrent rolling upgrade; Unix old mutexes do not protect v6 files | `SharedMutexNameFactory`, `SharedMainMutex`, `NativeAdmission`; legacy executables do not take native admission bytes or the new Unix lock file. Correct warning. |
| Recompile referencing projects; 4.6.2 floor; 4.7.2 preferred; compiled packages may require binding redirect | `LiteDB.csproj` target frameworks; `ILiteQueryable.cs`, `EntityMapper`, `Query`, `BsonMapper.ResolveCollectionName`; `GitVersion.yml` and strong-name key configuration. CLR4 binding execution not available in this review. |
| Defaults: Direct, durable commits true, automatic one-file Shared only on qualified targets, Shared linger 1000, checkpoint syncs 4, experimental opt-in false | `ConnectionString.cs` initializers, `SharedProtocolDefaults`, `EngineSettings`, `SharedMemoryAuthority.IsPlatformQualified`, `SharedCoordinationPolicy.VolumeFailure`. Parser program confirms exposed defaults. |
| Many single writes slower; batch or InsertBulk; `durable commits=false` restores OS-cache acknowledgements | `DiskService.DurableFlush.cs`, `GroupCommit` path, transaction/InsertBulk API. Source contract matches. Historical benchmark numbers and hosted acceptance were not rerun or externally verified. |
| Group commit covers unencrypted file-backed Direct and mapped Shared; dependent operations wait for durability | `DiskService` group-commit configuration, `WalIndexService` publication/barrier paths; source checks, not a new concurrency campaign. |
| Unsupported sync falls back, real sync failures stop; encrypted WAL preamble requires sync | `DiskService.DurableFlush.cs`, `DiskService.Checksums.cs`, stream factory/AES initialization; source distinguishes unsupported sync from I/O failure. |
| Custom streams/memory/temp ignore device-sync promises; background checkpointing off; ordinary checkpoints remain | EngineSettings stream factories and `DiskService` flush path; `WalIndexService.Checkpoint.cs`. |
| Checkpoint modes 2/1 need opt-in and throw ArgumentException naming it; mode 1 only process-crash safe | `ConnectionString` parser; `EngineSettings.EffectiveCheckpointSyncs`, `CheckpointSyncsExperimentalRequired`; parser run confirms exact message. Physical power loss was not retested. |
| Checksums do not authenticate file identity; keep matching data/WAL/journal together | WAL frame CRC/generation validation and header journal bind redo, not every data page to a database. Matches explicitly limited threat model. |
| Compatible Direct facades share host; transactions facade-local; mapper facade-local unless Global intentionally shared | `DirectProcessHost`, `DirectHostSettings`, `UnboundEngine`, `LiteDatabase.ResolveMapper`. Source matches. |
| A second writable Direct process, or Direct/Shared mixture, refuses with IOException; read-only Direct peers coexist | `NativeAdmission` family/admission bytes, `DatabaseFileLock`; matches on native-supported storage, with documented platform/unsafe exceptions. |
| Host settings must match; pragmas affect host; close one facade leaves peers; no surviving Direct cursor host after final facade; maintenance needs sole facade | `DirectProcessHost`, `DirectHostSettings`, Direct lease and reader teardown. Source matches; no fresh multiprocess run. |
| Symlink spelling canonicalizes; hard-link/separate-WAL aliases refuse; memory/temp/custom data streams independent | `DatabaseFileIdentity.CanonicalPath`, `NativeAdmission.AliasHasSeparateLog`, Direct host admission classification. |
| Every supported local volume takes native admission; network/virtual/unknown storage refuses; unsafe admission opt-in removes protection and warns | `DatabaseVolumePolicy`, `NativeAdmission.Refusals`, `AdmissionMode`, `AdmissionDiagnostics`; `ConnectionString.ParseAdmission`. Parser run confirms option parsing/rendering. The deployment table is illustrative; no live cloud/container platform check. |
| macOS FAT/exFAT one writer per folder, same-process Shared exclusivity, refusal wording, move unsupported | `DatabaseFileLock.FolderKeyed`, `DatabaseLockFile.Folder`, `NativeAdmission` folder/path checks. Source inspected; no physical macOS FAT/exFAT run. |
| ARM32 native support versus x86/other Unix fallback; network-storage opt-in cannot enable mapped Shared or modes 1/2 | Unix native bindings/platform selection, `EngineSettings.EffectiveCheckpointSyncs`, `NativeAdmission.OpenShared`, mapped qualification policy. No cross-architecture execution. |
| `$database.nativeAdmission`, nativeAdmissionOff and warning event 1 | `Engine/SystemCollections/SysDatabase.cs`, admission diagnostics. Source names match. |
| `.litedb-admission/path-*.lock` persists; no deletion while participants exist; parent-directory permissions/ACL and read-only-directory exceptions | `NativeAdmissionPathMutex`, `DatabaseLockFile`, `DatabasePathLock`; source lifecycle checked. ACL behavior and per-OS permission edge cases not rerun. |
| ABI-2 `-shm` default target matrix; legacy fallback for tmpfs/overlay, Framework/netstandard/unqualified platforms; explicit true refuses unsupported | `SharedProtocolDefaults`, `SharedMemoryAuthority.IsPlatformQualified`, `SharedCoordinationPolicy`, `SharedEngine.OneFile`; source matches. |
| Shared One File=false opts out; same family/identity mandatory; automatic ReadOnly mismatch accepted, explicit override retains strict matching | `SharedParticipantRegistry.RequireCompatible`, `DirectHostSettings.RequireCompatible`, native family bytes. Source matches. |
| Offline rollout steps: stop all, preserve matching pair/snapshot, qualify runtime/volume, first writable retirement under native exclusion/DMS, retry without deleting unknown files | `SharedCoordinationFilesOfflineUpgrade`, `SharedMemoryAuthority`, `SharedCoordinationRemnants`; retirement separate from storage migration, revalidates remnants. Correct; F1 is the inconsistent shorter backup instruction elsewhere. |
| Read-only legacy remnants do not retire; explicit read-only mapped transition refuses; maintenance sole participant | `SharedEngine.OneFile` fallback, offline upgrade guards, `SharedMemoryMaintenance`. |
| BeginTrans/Commit/Rollback remain obsolete with CS0618; WarningsNotAsErrors bridge | Public declarations in `LiteDatabase.cs`, `ILiteDatabase.cs`; generic compatibility script checks exact obsolete declarations. |
| BeginTransaction handle collections must come from handle; ordinary db collections independent; custom provider capability/refusal | `LiteDatabase.Transactions.cs`, `ILiteTransactionProvider`, `UnboundEngine`, `TransactionContext`; source matches. |
| First complete program: sequential cross-thread commit and rollback-on-dispose | Extracted unchanged into `C-sol-tests/sample-1`; source methods `LiteTransaction.Commit`, `Dispose`, `State`. Execution results recorded below when available. |
| Active handles retained by live db, no inactivity rollback; dispose readers before commit; overlap/reentrancy/completed use refused; SQL/FileStorage/maintenance/pragmas outside handle | `TransactionHandles`, `LiteTransaction`, bound collection/reader wrappers and active-reader check. Matches. |
| Q1 immediate code 141 for same-thread legacy owner; independent handles cooperative waits/code120 | `TransactionGate`, owner token checks, `SharedEngine` writer reservation; handle tests named by guide establish relevant cases. |
| Q2 read-only work in a handle still reserves Shared writer; Timeout governs peer; next writer progresses after rollback | `SharedEngine.Handles`, `SharedHandleLease`; second extracted program exercises it on Linux; its Windows cleanup is F2. |
| Commit uncertainty/Indeterminate before completion or failed confirmation, recover/read back before retry, whole-transaction outcome | `LiteTransaction.Commit` state transitions and WAL confirmed-transaction recovery; matches contract. Not a new commit-cut test. |
| Linger keeps participant/parked connection, expires in 1000ms, ReleaseIdle/AllIdle or zero to release; Windows file-operation effects, mixed-runtime limitations | `SharedConnectionLease`, `SharedEngine.Parking`, `SharedMemoryReaderTable.Parking`, `SharedIdleTicker`; reproduced deferred WAL and expiry. `ReleaseIdle` canonicalizes path; both APIs are no-ops outside NET8_0_OR_GREATER. |
| Non-durable linger WAL synced at tenure end, small WAL defers checkpoint until drain; exceptions for peers/CHECKPOINT=0/foreign stamp/main/exclusive requester/killed holder | `IdleCheckpoint`, `TryPark`, `SharedIdleStamp`, `SharedMemoryFinalClose.Run`, `SharedLogSweep`; F1 reproduces expected deferred completion. |
| Before restore release idle writer; after kill reopen/checkpoint; do not throw away matching WAL | Recovery path and `SharedMemoryFinalClose`; valid warning. |
| Dispose handle-call bound10s/event5, Shared close bound10s/event3, deferred completion | `TransactionHandles.Close`, `SharedEngine.PinRelease`, `SharedDiagnostics`; source bounds checked. Long blocked-callback tests not executed. |
| Blocked Shared call racing Dispose throws ObjectDisposedException; pre-release maps reject different build contracts | `SharedEngine.Calls`, lease Enter and owner wait checks; coordination envelope/runtime contract. |
| Same-thread peer reads throw InvalidOperationException except retained Shared snapshot; no wait opt-in | Direct host transaction ownership and Shared scoped-read checks; source names/types match. |
| Read-only v5 automatically scans unmigrated scalar indexes, `_id` order for unordered results, files unchanged; legacy index scan=false refuses; writable conversion brings indexes back | `IndexMigration.MigrateIndexOrdering`, query planner legacy-scan path, `LegacyIndexScan` fallback to ReadOnly; explicit false distinct from unset. |
| Read-only Shared conversion restrictions (other process/readers, about1s turns, same-thread reader refusal; idle connections/no legacy WAL distinction) | `IndexMigration.PrepareMigration`, `ConversionWait`, `SharedEngine` conversion turns; source read with existing `LegacyConversion*` tests. Not rerun. |
| Exact decimal/double inequality at31.6, casts retain exact comparison; nullable LINQ range rejects null; enums-by-name numeric ranges throw actionable InvalidOperationException | `BsonValue` numeric comparison and `LinqNumericConversions`, `LinqComparisonTranslator`, `LinqExpressionTranslator` enum guard; source matches examples. |
| StringComparison arguments are honored; omission uses collation | `StringResolver`, STRING_* expression functions, `LinqResolverRegression_Tests`; source matches. |
| Global mapper late settings and subclass attributes need no edit; prerelease Clone API gone | `LiteDatabase.ResolveMapper` returns actual Global; no clone method; `LateGlobalMapper_Tests`, `AttributeMappingClone_Tests`. |
| LiteDB4 `cache size=5000` ignored, explicit512KB retained | `ConnectionString.ParseCacheSize`, rendering adds B below1MB; source matches. |
| Unique EnsureIndex over nonunique/vector same-name throws135; nonunique over unique succeeds; drop first | `Engine/Index.cs:ThrowIfScalarIndexMismatch` on read-only and writer paths; code135 constant/message match. |
| Filename+custom Log/TempStream still native admission/host; identical stream objects required; custom DataStream independent | `NativeAdmission.IsFile`, Direct process host settings; source matches. |
| Shared lost explicit transaction Commit throws original failure while Rollback=false; owner-thread release | `SharedEngine` lost-transaction completion path; no fresh fault test. |
| One-file checkpoint can truncate next to idle connections, held readers retain WAL; event4 | `SharedMemoryTruncate`, `WalIndexService.Checkpoint`, `SharedDiagnostics` reader diagnostics; source matches. |
| Unix `-lock` persists, must pre-create for read-only directory; mapped permission fallback vs other attach errors | `SharedMainMutex`, lock-file open and `SharedEngine.OneFile` fallback predicates. Source matches. |
| Legacy WAL conversion rejects readers with120, invalid input103 with no mutation; sole mapped open converts | `IndexMigration.PrepareMigration`, full drain validation, conversion lease, DiskService format gates. |
| Query.Select return type and reassignment/Task/mock compile shapes; extra interface members | `ILiteQueryable.cs` vs `ILiteQueryableResult`: source types establish CS0266/CS0029 distinction. Compiler diagnostics for all shapes not separately rerun. |
| Query.OrderBy list/no setter, Order removed, QueryOrder initializer and Query.All preserved | `Client/Structures/Query.cs`, `QueryOrder`; source signatures checked. |
| ILiteRepository no new required implementer members; .NET8 default array/list/RepositoryItems overloads and extension lookup; mocks need default implementation routing | `ILiteRepository.Collections.cs` conditional/default bodies, repository extensions. Source matches; no Moq execution. |
| BeginTransaction extension hiding; new public type ambiguity; Collation right parameter | Public method declarations and `Collation.Compare`: source confirms names; normal C# resolution rules. |
| EntityMapper optional CancellationToken, ResolveCollectionName property, removed BuildAddEntityMapper, AesStream constructors | Public declarations; binary consumers can fail as documented. Replacement mapper hooks present. |
| Mapping errors221 carry member/inner exception; ToDocument array/list refuses, Serialize returns array | `BsonMapper.SerializationErrors.cs`, `BsonMapper.Serialize.cs`; source matches. |
| ulong->BsonValue Int64; empty Min/Max default/null | `BsonValue` conversion, `Collections/Aggregate.cs`; source matches. |
| Legacy Commit on wrong thread throws; use-after-dispose137; missing read-only file101; readonly transactions allowed but writes fail eagerly | `UnboundEngine`, `LiteDatabase`, engine transaction/read-only gates. Driver confirms Count/Commit137 after Dispose in both modes. Shared **BeginTransaction** after Dispose remains ObjectDisposedException (Direct is137); the general wording is broader than that new-API exception. |
| Typed dictionary invariant keys; de-DE DateTimeOffset exception; inherited ReflectedTypeId mapping; constructor-bound equal member skipped | `BsonMapper.Serialize/Deserialize`, `GetEntityMapper.GetIdMember`, `BsonMapper.Constructors`/constructor scope; source matches warnings and workaround intent. No new culture fixture written. |
| Strong name token retained, assembly major-only version; Framework redirect XML and compiled `_type` generic names | `LiteDB.csproj` signing, `GitVersion.yml` Major scheme, mapper type resolver. Runtime CLR4, auto-generated redirect counts and older Core runtime compatibility not executed here. |
| AOT/trim warnings and generated mapper alternatives | RequiresUnreferencedCode/RequiresDynamicCode annotations on typed API; target analyzer configuration. No AOT publish performed. |
| Error table103/0/110/120/138/139/140/141/999/221 and listed .NET exception categories | `LiteException.cs` constants/messages; IndexMigration*, admission and maintenance guards; source matches. Vector metadata guards/rebuild hints inspected by reference, not a new damaged-vector test. |
| Known limits, deferred background checkpoint, performance gaps, no async/ambient API, callback close delay | Public API and code agree with stated limits. Linked issue status/hosted qualification claims were not independently checked. |

### Other requested documents

| Statement(s) checked | Code/evidence and result |
| --- | --- |
| Connection parsing: no '=' => filename; '='+';' => options/errors propagate; single recognized bare option => option; unknown single option => filename; multi-custom options remain indexer-readable | `ConnectionString.LooksLikeKeyValueConnectionString`, constructor, `ParseKeyValue`; standalone parser output confirms unknown-single and multi-custom behavior. The reserved linger-checkpoint key is recognized for classification but never consumed, as documented. |
| Connection parsing: newly listed linger/one-file/capacity/memory/compact/checkpoint keys classify correctly; case-insensitive trimmed names | Explicit recognizer list and case-insensitive `_values`; all new keys have the correct spelling. `admission` is also recognized at top, although omitted from the prose enumeration. |
| Rendering: zero linger round-trips; default linger omitted; mode and experimental opt-in emitted; Admission emitted; passwords redacted except explicit lossless method | `ConnectionStringRendering.Build`, quoted filename/password handling, `ToStringWithPassword`; standalone output confirms linger0 and mode2+opt-in, Admission. Unknown custom options are not serialized by Build; existing API does not claim their round trip here. |
| Settings-only strings do not supply a data source; negative linger ArgumentOutOfRangeException; invalid checkpoint count ArgumentException; valid nondefault without experimental flag ArgumentException | Parser program and constructor guards. Reserved-only key produces no Filename and its diagnostic rendering is empty. |
| Parser guide read-only v5 details: automatic scan, ReadOnly default LegacyIndexScan, vector exception, unordered `_id`, FileStorage chunk scan cost, preconvert before readers | `IndexMigration`, scalar planner legacy scan path, FileStorage chunk queries, `ConversionWait`; numerical allocation example not independently remeasured. |
| Release notes newly added Shared final-close10s, late admitted work, reentrant disposal, stale build reset, killed Windows lock-release timing | `SharedEngine.PinRelease`, `SharedEngine.Calls`, lease ordering, `SharedMemoryAuthority` envelope checks. No new Windows process-kill test. “Like any call after Dispose” is overbroad at top: ordinary collection/Commit calls use137, as run.log confirms; blocked Shared calls/new handle begin can use ObjectDisposedException. |
| Release-note new event table: ids1–5, levels, payloads, NET8/linger scopes | `SharedDiagnostics.Linger`, other `SharedDiagnostics` partials and `TransactionHandles.Close`; source matches the five event declarations and call sites. |
| Release-note new linger-default/retained state/reuse, opt-out, legacy/build exclusions, Q2 deferred WAL, trigger list, read-only fallback, mixed runtimes | `SharedConnectionLease`, `SharedEngine.Parking`, `SharedParticipantRegistry`, ticker, exclusive requester, `SharedEngine.OneFile`; source matches with F1 backup exception. Native AOT Unix requester specifically refuses without requesting (`SharedExclusiveRequest.Run`); broad '.NET8+' handoff wording needs that platform qualification. |
| Release-note new sole-participant legacy-WAL conversion | `IndexMigration` sole truncation lease and full drain; source matches. |
| Release-note new experimental mode contract | Parser program and `EngineSettings`; matches. |
| Release-note new API/mapper/package compatibility bullets | Same explicit rows as migration table above; major top-of-stack corrections (Global, signing, source changes for Select) are reflected accurately. |
| Checkpoint modes: defaults4, valid4/2/1, opt-in and exact exception, independent of durable setting, diagnostics `checkpointSyncs`/`checkpointPowerLossSafe` | `EngineSettings`, `ConnectionString`, `DiskService.DurableFlush`, `SysDatabase`. Source matches; parser exercised. |
| Checkpoint modes:4 WAL/footer/data/salt sync;2 combined barrier+data;1 data only; sequence/salt/copy flag fields | `DiskService.HeaderJournal`, `HeaderJournal.Checkpoint`, `DiskService.Checksums`, `WalGeneration`, `WalIndexService.Checkpoint`. Source steps/fields match. |
| Mode2 recovery: complete previous chain, footer obsolete only for valid pre/final header, flagged durable header forces4, prior replayed chain forces4, retired roots disallow redo sequence | `WalGeneration`, `HeaderJournal`, checkpoint mode-selection guards in `DiskService.DurableFlush`; source matching, no independent safety proof. |
| Mode2 scope exclusions: partial checkpoints, retirement roots, outstanding journal, conversion, previous chain, sequence overflow | `DiskService.CheckpointSyncsFor`; source matches. |
| Mode2 media-damage limits and older prerelease compatibility warnings | Header/footer/previous generation distinction in verifier and source delta; matches the deliberate weaker-media contract (D03); no new corrupt-input campaign. |
| Mode1 process crash only, Shared refused, unsafe storage experimental modes refused, modes4/2 coexist and fingerprint differs | Constructor Shared mode1 guard; EffectiveCheckpointSyncs; `DirectHostSettings`, fingerprint values; source matches. |
| Checkpoint validation assertions: crash images, mode switches, positive unsafe-mode control, experimental test environment, fuzz metadata/report-only benchmarks, stated missing recovery-write images | Read corresponding focused test scenario definitions and environment gate plus CI script diff. Did not execute safety suites or benchmark harness; no blanket claim that these campaigns passed. |
| Linger configuration, interval fingerprint and lifecycle triggers | Defaults/parser/setter/rendering and `SharedParticipantRegistry`, ticker, `ReleaseIdle`, exit/unload. Source matches; public APIs release only registered idle state. |
| Linger user-action table and Windows snippet | Ordinary release snippet calls ReleaseIdle correctly. Copying-both-files row is F1; recursive cleanup in migration example is F2. Remaining reset/restore/foreign-stamp actions agree with stamp/final-close validation and Q2 caveats. |
| Linger stamp: data identity/times/length/first16KiB, shm identity/content, Q2 WAL first/last8KiB, byte ranges not authenticated | `SharedIdleStamp` component comparisons and capture; source matches, explicitly limited coverage of interior bytes. |
| Linger Q1 sync/publication and Q2 below50page deferral | `DiskService` opted-out repair, Shared pin tenure release, `SharedEngine.IdleCheckpoint`, `SharedMemoryFinalClose`; reproduced40KiB WAL after Dispose and automatic completion after expiry. |
| Linger idle checkpoint:last writable, mapped, no reader, no active writable peer, writable tenure or one bounded250ms reacquisition, CHECKPOINT>0 | `SharedEngine.Linger`, LastWritableFacade/HasReaders/HasPeerInUse, isolated `TransactionWaitBudget`; inspected source matches. |
| Linger failures/remaining WAL diagnostics, defined reason set, final close and post-detach sweep,2s bootstrap bound | `SharedDiagnostics.Linger`, `SharedMemoryReaderTable.ReportClose`, `SharedLogSweep`; constants and declared reasons match. No independent exhaustive reason-interleaving test. |
| Ticker20ms one-shot, two worker lanes, cap8 with transient9resource bound, idle offset96/readOnly104/leaving112, lifecycle references and serialized closing | `SharedIdleTicker`, `SharedMemoryLayout`, `SharedMemoryReaderTable.Linger/Parking`; matches detailed doc (opening user table simplifies cap to8). |
| Exit/unload best effort, shutdown refuses new idle entries,2s bound for running drains, collectible-context fallback | `SharedParticipantRegistry` exit/unload, `SharedIdleTicker` unloading detection; source matches. |
| Exclusive handoff:5s deadline/5ms retry/2s overdue, live idle scan, no grant bypass, release-tail250ms/Windows1000ms, requester holds DMS | `SharedExclusiveRequest`, requester view and native refusal predicate; constants/source match. Unix Native AOT explicitly cannot request. |
| Park/adopt: released lease never reaches reused engine; no in-flight calls/readers/handles, equal fingerprint, canonical lookup, fresh diagnostics, eviction outside gates | `SharedConnectionLease`, `SharedEngine.Parking`, `SharedParticipantRegistry.TryAdopt`, `SharedMemoryReaderTable.Parking`, `EngineSettings.Fingerprint`; code matches. Small reflection/fingerprint edge matrix was not executed. |
| Handle disposal settles then releases even after settlement failure; no parking abandoned tenure; callbacks refuse close before mutation | `LiteDatabase.Dispose/ReleaseEngine`, `DisposeWithoutParking`, `TryPark`, transaction registry; source matches. |
| Qualification/performance numbers, hosted workflows on switch SHA, physical power limits | Read as historical claims, not independently verified CI evidence. Did not fetch external runs or run benchmarks. |

### Links and executable examples

A local Markdown-link scan covered all five documents: relative file existence, heading-derived anchors and explicit HTML ids. It found no missing local files or unmatched anchors (punctuation stripped according to GitHub-style heading slugs). External issue/PR/run links were not fetched; their current state is outside this review. Both C# fenced blocks in migration-v6 were extracted verbatim into retained sample projects with TreatWarningsAsErrors=true. Results are in `C-sol-tests/examples.log`; Windows behavior remains source-traced only. The small inline QueryOrder initializer is consistent with the read-only List<QueryOrder> property; typed pseudo-examples containing ellipses are intentionally not complete programs.

## Already gone at the top

- The original head's warning that all databases clone Global (losing late changes/subclass overrides) is superseded by `ResolveMapper` returning Global itself and corrected documentation.
- The original head's unsigned-assembly migration break is gone: top signs with the 5.x key and documents binding redirects.
- The original head's claim that all Select source compiles unchanged is gone: top lists assignment, Task and mock source edits.

## Runs and limits

- Completed `flock -o /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet run --project /tmp/litedb-proto/reviews/stack/round-1/pr-3174/C-sol-tests/Review.csproj -c Release -p:TestingEnabled=true`, exit0. It builds only this consumer and referenced library, exercises parsing/disposed exceptions, and reproduces F1. Build warnings are retained in run.log; no tests were hidden/skipped.
- Second locked command completed with exit0: `flock -o /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 bash /tmp/litedb-proto/reviews/stack/round-1/pr-3174/C-sol-tests/run-examples.sh`. Both verbatim documentation programs compiled with TreatWarningsAsErrors=true and printed PASS. The NuGet LiteDB5.0.21 control printed `V5 BACKUP saved count=1` for the same copy-data / wait / copy-WAL-if-present sequence. Exact sources, project files and output retained.
- Read complete requested five documents at top, their PR additions, the API-facing/product deltas and surrounding paths listed above, reviewer/rule files and decision register. Read the PR diff file list/stat and selected associated tests/CI/fuzz/evidence changes. Did **not** read all 23,299 added lines of all 237 files end-to-end (large safety inventories and every internal test/harness body were not exhaustively audited). This is an explicit breadth limit, not a claim of full-stack safety review.
- No Windows/macOS/CLR4/ARM32/AOT runtime, physical power-cut model, cloud-filesystem environment, hosted-CI rerun, benchmark, full suite, or stress test was used. Historical performance numbers/CI claims, exact old-runtime assembly-loading behavior and all documented API source snippets beyond the two full programs were not independently executed.

Final control output (`C-sol-tests/examples.log`):

```text
PASS documentation examples
PASS documentation examples
V5 BACKUP saved count=1
```

All review-created bin/obj directories removed after completion; no tracked source edits, commits, pushes or remote mutations. Worktree remains detached at 67b60845d.
