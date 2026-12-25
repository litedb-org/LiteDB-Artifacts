# Scope: PR #3147, phase 4 (transaction handles), round 1

- Base `d1492819fb35e01df38422fbe9a15b3159decb63`
- Head `5f71605a3b3be6efafde14a59b419d86af685556` (214 commits, 179 files, +16957 / -426)
- Top of the stack `bce0a54311c34aaa993d814577a725a2c11b23b6` (v6up/compat-5021), plus #3210 `67b60845d4116bdd08e2194ad10d7855cb9fad34` (`origin/v6/fix-3208-lease-once`)

Main files:
- `LiteDB/Client/Transactions/*` (new: `LiteTransaction`, `TransactionHandles`, `TransactionCollection`, `TransactionEngine`, `TransactionEnumerable`, `TransactionQueryable`, `TransactionQueryResult`, `HandleCallScope`, `EngineFacade`), `LiteDatabase.Transactions.cs`
- `LiteDB/Client/Shared/SharedEngine.Handles.cs`, `SharedEngine.Transactions.cs`, `SharedLocalTransactionOwner`, `SharedMutexPin`, `SharedMutexTurnstile`, `TransactionHolderContext`
- `LiteDB/Client/Direct/DirectProcessHost.cs`
- `LiteDB/Engine/TransactionContext.cs`, `UnboundEngine.cs`, `DisposeElection.cs`, `Engine/Transaction.cs`, `Engine/TransactionHandle.cs`, `Engine/TransactionCompletionGuard.cs`
- `LiteDB/Engine/Services/{CollectionLock,LockService,TransactionGate,TransactionMonitor,TransactionBeginScope,TransactionRegistry,TransactionService,TransactionWaitBudget,OwnershipAssertions}.cs`, `Structures/{HandleCallLifetime,TransactionLease}.cs`
- `docs/transaction-handles.md`, `docs/transaction-handles/*`, `docs/release-notes.md`
- Tests `LiteDB.Tests/**/TransactionHandle*`, CI scripts and workflows, `tools/TransactionHandleValidation`
