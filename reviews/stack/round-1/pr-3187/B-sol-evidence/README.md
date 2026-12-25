# Targeted reproduction

Revision: bb3e305e0b527af61bfda39fa0da8baf7c16f63c. Runtime: net8.0, Release, TestingEnabled=true. No child processes are started.

Program.cs forces network classification for every file of one temporary directory, explicitly opts the main database into unsafe shared storage, inserts one document, attempts rebuild and reopens the original to check its count. The process-wide TestDefaultAdmission override is deliberately not set. This models classification only; it does not claim a real mounted NFS run.

Command:

```sh
/tmp/litedb-proto/reviews/stack/build-lock.sh bash -c 'dotnet build /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-sol-evidence/Repro.csproj -c Release -p:TestingEnabled=true && dotnet /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-sol-evidence/bin/Release/net8.0/LiteDB.Tests.dll'
```

Expected current behavior: control insert succeeds; rebuild throws the network-storage default refusal from QualifyCreation of the replacement; reopen reports count 1.

Actual result: NOT RUN. The build was cancelled while still queued for an occupied shared slot. See rebuild-head.log. No build outputs were created.
