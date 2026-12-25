# PR #3187 Phase 7: storage support, round 1
- Base b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7
- Head bb3e305e0b527af61bfda39fa0da8baf7c16f63c (local refs/heads/v6up/phase7-storage)
- Top bce0a54311c34aaa993d814577a725a2c11b23b6 (#3189) and origin/v6/fix-3208-lease-once 15992ab07bd6157ec43b91974d1ee87e13536e67 (#3210)
-  56 files changed, 4513 insertions(+), 466 deletions(-)
- Main: LiteDB/Client/Shared/{DatabaseVolumePolicy,StorageVolume,NativeAdmission*,DatabaseFileIdentity,DatabaseFileLock,DatabaseLockFile,DatabaseUnixNative,DatabaseUnixBindings,AdmissionDiagnostics}.cs,
  LiteDB/Client/Direct/DirectProcessHost.cs, LiteDB/Engine/{LiteEngine,EngineSettings}.cs, ConnectionString/AdmissionMode, docs/storage-support.md,
  .github/scripts/storage-*, storage tests
- Areas: A data safety (exclusive ownership per file, identity, lock files, replacement, rebuild, checkpoint mode);
  B concurrency and lifetime (lock/descriptor lifetime, waiting, races between processes and threads, failed opens, dispose, leaks);
  C library users and platforms (classification, defaults, connection string, errors, docs, 5.0.21 compatibility);
  D whole diff in file order, tests, CI scripts and evidence.
