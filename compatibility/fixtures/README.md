# Regression fixtures for litedb-org/LiteDB

Binary fixtures consumed by `LiteDB.Tests` and `LiteDB.ReproRunner` through `LiteDB.Tests/Resources/artifacts.json` (`ArtifactFixtures.Path`). Extracted for the #3051 split of PRs #3025/#3027; bytes are identical to `litedb-org/LiteDB` commit 3d136a46f `LiteDB.Tests/Resources/<file>`. Generators live in the LiteDB repo (`tools/RegressionFixtures5021`, `tools/PrereleaseVectorFixture`).

## SHA-256

```
d47ec8e861374618066f9467bcc5979ad38ff9ea782ee8d81279f3e95c4cd131  ConcurrentWalCrash_5_0_21.zip
939cbf90a733d4b9b8ab268aa579d61e3a68463500a3f45d7f5c36303b60a999  DamagedDocument_5_0_21.zip
a6adb806bfdde25ff168518d1002afa3c19d35b46de7419d826a15b7ea85c4d2  DamagedIndexKeys_5_0_21.zip
e3ef86a36b27a54f3231cf28a474db9bd0dc1434b800632c3c77c9b699cf93bc  DamagedSalvageDuplicate_5_0_21.zip
8a54047e4a4aef16f1c5897fd783ace2b9326139edd16f21757579ce77d84117  DamagedUniqueDocuments_5_0_21.zip
6446c54b54cde8d37553ae48b8e7e08ea6c80bc7237ad341ac403cfcd673f75b  DeepDocuments.zip
ea5cf8ae44699ad3f153066f9210fc260126d060a20337afa56a54fd51b4b029  DropIndex_5_0_21.zip
86e2dee805eca14d2ecf2676f1ec5b00561cbe1a6097618211d4d13ca42ca1a6  EarlyV5Files.zip
bdc7ce05c9098a98bc6b1e7b2fcf001bfa5da8d2961f2ec71170871a851bae92  EncryptedWalCrash_5_0_21.zip
5fccf47b7fba0b1ab3d1682fc698de1657f72f77ec6d08240c7442232876cdfc  ForeignWal_5_0_21.zip
25870d4b7c54b8585dc1fea0fe231c5d947f41af36b46f26f422ed21c8f17a8f  VectorFreePages_6_0_0_prerelease_355.zip
6de4b3a88eef365d896a1d61cc2caa50cb096404c739ef2d251a6880e9f496ae  VectorKeys_6_0_0_prerelease_355.zip
419ac1e867e8af98354f826137fa4dd7ee31df81ff5017b71f15600db745ffa1  Vectors_6_0_0_prerelease_114.zip
36898f71faf2d04313b75933bc75f4af39bb026523fe74a7807fd3b90bcd81ab  LegacyLogs_5_0_6_to_5_0_21.zip
3ecc257b66fd94112f39f3b275d7e182c18ecb2e5ebeaa3361fafa682243679a  WalCrash_5_0_21.zip
```

## Provenance recorded by slice S05

### S05 staged artifacts: legacy vector/index metadata compatibility

Upload target: `litedb-org/LiteDB-Artifacts`, path `compatibility/fixtures/<file>`.
Consumer manifest: `LiteDB.Tests/Resources/artifacts.json` on branch `split/05-vector-compatibility`
(the `revision` still pins `88b857f6fde39742cac2ad5399c9372bf54a9b3c`; bump it together with the upload).

The bytes are identical to the blobs committed at `split/src-3027` (3d136a46f):

| File | git blob at split/src-3027 | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| `DropIndex_5_0_21.zip` | `12d7cd10130877b6fffc1fdb196d6c4e800acfcc` | 19,142 | `ea5cf8ae44699ad3f153066f9210fc260126d060a20337afa56a54fd51b4b029` |
| `Vectors_6_0_0_prerelease_114.zip` | `cc005c19adef8c9e963fad9b2f3b3ebdd8309161` | 20,491 | `419ac1e867e8af98354f826137fa4dd7ee31df81ff5017b71f15600db745ffa1` |

Entry hashes, from `LiteDB.Tests/Resources/RegressionFixtures.md` at split/src-3027:

| Archive | Entry | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| DropIndex_5_0_21.zip | `customers.db` | 106,496 | `f35d8ecad0572e4173140b544d1b49177ed4779dbdf8fd0adff37314b835e34c` |
| | `items-a.db` | 57,344 | `07119a463046f1a2894e00a280cbef85d2e23abb8d25c414a7b8989410bd51f7` |
| | `items-b.db` | 81,920 | `272d71c7b08c7e442c23b258d53a1aea35672d7bd9a620a0f1b68d50cb7b287f` |
| Vectors_6_0_0_prerelease_114.zip | `vectors.db` | 90,112 | `538abeb144036eece8068af2543b0ee22140fcd17af53fc29d633d09afce4f5c` |
| | `vectors-encrypted.db` | 98,304 | `605ec25fd7c257af74d2c9bd9de19e8b5d9441cf0a7fccbe7154608c94e6bcf2` |
| | `vector-salvage.db` | 40,960 | `9dd0174b37712814fff89468b31c58cd64c61275b0581983c8bfba20da55d5e2` |

#### Producers

| Package | SHA-256 of the `.nupkg` | Assembly loaded |
| --- | --- | --- |
| LiteDB 5.0.21 | `938a4f5f9d6a28383de8ccfcbdb8897e78432399215232cf38dbf147e03ec167` | `lib/netstandard2.0/LiteDB.dll` 5.0.21.0, SHA-256 `ae31ac6a93549217b9e8b81497d1ee831658ade6df9e1ee20f2838f22de5e218` |
| LiteDB 6.0.0-prerelease.114 | `0d23347a50f1ab9e9bac4e0fb27d33b9187be017a4dd90469843480103eff54e` | `lib/net8.0/LiteDB.dll` 6.0.0.0, SHA-256 `b4055de8b53452c0df6bd2e462ec78f0271a4574ed991a9cf7b27d3924685af6` |

Environment: written 2026-09-27/28 (UTC) on Linux x64 (Ubuntu 24.04.4 LTS, kernel 6.18.44, ext4),
.NET SDK 10.0.401. `LANG` was unset, so the invariant culture was current (collation LCID 127,
IgnoreCase). DropIndex ran on .NET 10.0.12 (Release); Vectors ran on .NET 8.0.31 (vectors.db and
vectors-encrypted.db from a Debug build).

#### DropIndex_5_0_21.zip

- Introduced at #3027 `e8785c4d6`; `items-a.db`/`items-b.db` added in `ac2a81f48`.
- Generator: `tools/RegressionFixtures5021/DropIndex.cs` (on this branch). Its host
  (`tools/RegressionFixtures5021/Program.cs` + `RegressionFixtures5021.csproj`, with the
  `["DropIndex"] = DropIndex.Generate` registry row and the `drop-` child dispatch) lands with S06.
  Command once the host exists:
  `DOTNET_ROLL_FORWARD=LatestMajor dotnet run --project tools/RegressionFixtures5021 -- DropIndex <empty-dir>`.
- Recipe: each file is written by its own process with `new LiteDatabase(path)` and closed
  normally; nothing is patched.
  - `customers.db`: collection `customers`, indexes Name, Age, CustomerId, 200 documents
    `{_id: i, Name: "n"+i, Age: i%90, CustomerId: "C"+i}`, then `DropIndex("Age")`.
  - `items-a.db`: collection `items`, 50 documents `{_id: i, <field>: <field>+i}`, indexes
    CreatedAt, Phone, Status; drop CreatedAt, Phone.
  - `items-b.db`: same shape, indexes LastLogin, Score, CustomerId, Country, Status; drop
    CustomerId, LastLogin, Country, Score. Two of 40 seeded random layouts, the two that failed.
- Archive made with Python `zipfile` (ZIP_DEFLATED), entries in the order above.
- A regeneration differs only in the header creation time (bytes 68..75) and ZIP metadata.
- Expected behavior: 5.0.21 itself keeps inserting, updating, deleting and indexing in all three.
  The current engine's writable open migrates each file and the collection stays writable (exact
  counts and index lookups after reopen); every interrupted-migration image recovers writable; a
  vector index added after migration keeps its metadata. Known bad `6.0.0-prerelease.319` fails
  the first insert with `LiteException` 999 "request page must be less or equals lastest page in
  data file".
- Consumers: `LiteDB.Tests/Regressions/LegacyDroppedIndex_Tests.cs` (S05), ReproRunner
  `Issue_3027_LegacyDroppedIndex` (S05, via linked `ArtifactFixtures`); later
  `LegacyReadOnlyStream_Tests`, `ReadOnlyStorageEngine_Tests` and the
  `Issue_3027_LegacyReadOnlyStream` repro (S07); `scripts/test-5021-regression-compatibility.py`
  `ARCHIVES` (S06 scaffolding).

#### Vectors_6_0_0_prerelease_114.zip

- Introduced at #3027 `cf92a407d`; `vector-salvage.db` added in `e94c95b1a` (first two entries unchanged).
- Generator: `tools/PrereleaseVectorFixture` (on this branch), package LiteDB 6.0.0-prerelease.114:
  `dotnet run --project tools/PrereleaseVectorFixture -- <empty-dir>`.
- Recipe:
  - `vectors.db` / `vectors-encrypted.db` (no password / `Password=vector-secret`): collection
    `docs` `{_id: 1..40, name: "d"+i, Embedding: [i, 1]}` with index `name` and vector index
    `embedding` on `$.Embedding` (2 dims); collection `computed` `{_id: 1..20, Embedding: [1, i]}`,
    every fifth Embedding null, vector index `coalesced` on `COALESCE($.Embedding, [0, 0])`.
    Not patched.
  - `vector-salvage.db` (separate process): collection `vectors` `{_id: 1..3, a: "keep-i",
    b: "u-i", v: [i, 1]}` with vector index `vv` on
    `IIF(SUBSTRING(COALESCE($.b, 'x'), 1, 2) = '-0', $.v, $.v)`, checkpointed and closed;
    post-processing overwrote the BSON length of `b` in document 2 with `0x7FFFFFF0`.
- A regeneration differs in the creation time, the vector pages (unseeded level randomizer), one
  byte of vector metadata per collection page, the encryption salt, and ZIP metadata; logical
  content is identical.
- Expected behavior: a writable open migrates `vectors.db`/`vectors-encrypted.db` and their vector
  indexes plus the ordinary `name` index stay usable; Rebuild and Auto-Rebuild keep them with no
  `_rebuild_errors`; in-test copies with a renamed section entry, a 5.0.21-style rewritten index
  list, or a section naming other indexes open read-only, fail a writable open with
  `INVALID_DATAFILE_STATE` "vector index 'embedding' has no vector metadata", and Auto-Rebuild
  drops only that index and lists it in `_rebuild_errors`. For `vector-salvage.db`,
  `Auto-Rebuild=true` keeps documents 1 and 3 and index `vv`, and reports document 2 because its
  vector value cannot be computed (needs S04 partial-document salvage; not asserted on S05 alone).
- Consumer: `LiteDB.Tests/Regressions/PrereleaseVectorFile_Tests.cs` (S05; the `vector-salvage.db`
  test is deferred to the integrated S04+S05 tree).

## Provenance recorded by slice S06

### S06 staged artifacts (legacy WAL validation and conversion drain)

Destination in litedb-org/LiteDB-Artifacts: `compatibility/fixtures/<file>`. Each file was extracted
byte-for-byte from #3027's head (`split/src-3027` = 3d136a46f,
`git show split/src-3027:LiteDB.Tests/Resources/<file>`); nothing was regenerated. The full
provenance record is `LiteDB.Tests/Resources/RegressionFixtures.md` on branch `split/06-legacy-wal`.

Common to all four:
- Producer: NuGet package LiteDB 5.0.21 (`.nupkg` SHA-256
  `938a4f5f9d6a28383de8ccfcbdb8897e78432399215232cf38dbf147e03ec167`; `lib/netstandard2.0/LiteDB.dll`
  SHA-256 `ae31ac6a93549217b9e8b81497d1ee831658ade6df9e1ee20f2838f22de5e218`).
- Host: Linux x64, Ubuntu 24.04.4 LTS, kernel 6.18.44, ext4, .NET SDK 10.0.401, invariant culture
  (collation LCID 127, IgnoreCase), written 2026-09-27/28 UTC.
- Generator: `dotnet run --project tools/RegressionFixtures5021 -- <Fixture> <empty-dir>` (then zip the
  entries in the listed order). Regenerated bytes differ (creation time, crash timing, ZIP metadata,
  encryption salt); the logical content and consumer outcome must match.

| File | SHA-256 | Bytes | Runtime | Entries (bytes, SHA-256) | Generator subcommand |
| --- | --- | ---: | --- | --- | --- |
| `WalCrash_5_0_21.zip` | `3ecc257b66fd94112f39f3b275d7e182c18ecb2e5ebeaa3361fafa682243679a` | 13,956 | .NET 10.0.12 | `crash.db` (40,960, `a02cbef3…2bbce7`), `crash-log.db` (516,096, `2ae0e11a…726259`) | `WalCrash` |
| `EncryptedWalCrash_5_0_21.zip` | `bdc7ce05c9098a98bc6b1e7b2fcf001bfa5da8d2961f2ec71170871a851bae92` | 18,821 | .NET 10.0.12 | `crash.db` (49,152, `80d9897f…7c417c4`), `crash-log.db` (57,344, `61d08c16…fcec1f`) | `EncryptedWalCrash` |
| `ConcurrentWalCrash_5_0_21.zip` | `d47ec8e861374618066f9467bcc5979ad38ff9ea782ee8d81279f3e95c4cd131` | 2,556 | .NET 8.0.31 | `c.db` (57,344, `e28b1668…fee87b692`), `c-log.db` (106,496, `c6c960a5…c89883`) | `ConcurrentWalCrash` (zipped with Info-ZIP) |
| `ForeignWal_5_0_21.zip` | `5fccf47b7fba0b1ab3d1682fc698de1657f72f77ec6d08240c7442232876cdfc` | 451 | .NET 8.0.31 | `foreign-log.db` (32,768, `0ef3c0ef…d5a519a`) | `ForeignWal` |

Consumers and expected behavior:
- `WalCrash_5_0_21.zip`: process-crash image, 100 docs checkpointed + 21 WAL-only commits. Current engine
  converts on a writable open keeping 101 docs / 21 with value 7; read-only legacy scan reads the same
  without writing; a live shared-reader lease or unreadable reader registry refuses the conversion with
  LOCK_TIMEOUT, both files byte-identical, then converts after unblocking; an appended committed page
  beyond both files or not a page fails with INVALID_DATABASE, files unchanged. Consumers:
  `LegacyWalSharedMigration_Tests`, `LegacyWalTornTail_Tests`, `LegacyWalPageBound_Tests`,
  `scripts/test-5021-regression-compatibility.py`, repros `Issue_3027_LegacyWalConversion` and
  `Issue_3027_ForeignLegacyWal`. Later consumers (S09): `UnsyncableDataFile_Tests`,
  `DataFileStopsSyncing_Tests`, `UnsyncedBackfillPowerLoss_Tests`, `KeptWalStop*`.
- `EncryptedWalCrash_5_0_21.zip`: encrypted crash image (password `wal-secret`), 65 docs / 15 with value 7;
  converts with a torn tail of 16 or 100 bytes. Consumer: `LegacyWalTornTail_Tests`.
- `ConcurrentWalCrash_5_0_21.zip`: 5.0.21 concurrent-writer crash; committed pages 58/59 above the data
  file's LastPageID 6 are legitimate; writable and read-only opens read a=10, b=13 (3 with _id >= 100).
  Consumers: `LegacyWalPageBound_Tests`, `scripts/test-5021-regression-compatibility.py`.
- `ForeignWal_5_0_21.zip`: WAL of another 5.0.21 database, paired by the tests with WalCrash's `crash.db`;
  every open (default, read-only legacy scan, Auto-Rebuild) fails with INVALID_DATABASE "commits the header
  of another database", both files unchanged. Consumers: `LegacyWalPageBound_Tests`,
  `scripts/test-5021-regression-compatibility.py`, repro `Issue_3027_ForeignLegacyWal`
  (which also pins the entry digests).

`LiteDB.Tests/Resources/artifacts.json` on `split/06-legacy-wal` lists these four with
`"path": "compatibility/fixtures/<file>"`; `revision` is unchanged (`88b857f6…`) and must be bumped
when they are uploaded.

## Provenance recorded by slice S07

### S07 staged fixtures (consumed, not produced, by S07)

S07 generates no new binary. Both files are byte-exact copies of split/src-3027
(`LiteDB.Tests/Resources/<file>`), staged so S07's tests and repro can resolve them via
`ArtifactFixtures` with the same pins as their owners. Identical bytes to the owners' staging.

| File | Path in LiteDB-Artifacts | sha256 | Owner (generator) | Producer | S07 consumers |
|---|---|---|---|---|---|
| DropIndex_5_0_21.zip | compatibility/fixtures/DropIndex_5_0_21.zip | ea5cf8ae44699ad3f153066f9210fc260126d060a20337afa56a54fd51b4b029 | S05 (`tools/RegressionFixtures5021/DropIndex.cs`) | LiteDB 5.0.21 package | LegacyReadOnlyStream_Tests, ReadOnlyStorageEngine_Tests.Checkpoint_and_rebuild_of_read_only_streams_do_nothing_as_in_5_0_21, repro Issue_3027_LegacyReadOnlyStream |
| DamagedDocument_5_0_21.zip | compatibility/fixtures/DamagedDocument_5_0_21.zip | 939cbf90a733d4b9b8ab268aa579d61e3a68463500a3f45d7f5c36303b60a999 | S04 | LiteDB 5.0.21 package | ReadOnlyStorageEngine_Tests.Damaged_5_0_21_file_over_a_read_only_stream_reports_the_damage_and_changes_nothing |

Expected consumer behavior: opened over a non-writable stream, each file opens read-only
(`$database.readOnly = true`), reads its documents, and no byte of data or log changes.
Generator commands, runtime and recipes: see the owning slices' MANIFEST.md.


## Provenance recorded by slice S04

# S04 staged artifacts: legacy damaged-document salvage

Upload target: `litedb-org/LiteDB-Artifacts`, path `compatibility/fixtures/<file>`.
Consumer manifest: `LiteDB.Tests/Resources/artifacts.json` on branch `split/04-legacy-salvage`
(pins revision `e059a85e1cbd641e4a682882a70b1c84906d393f`, which already holds
`DamagedDocument_5_0_21.zip`; bump the revision when the other three are uploaded).

The bytes are identical to the blobs committed at `split/src-3027` (3d136a46f,
`LiteDB.Tests/Resources/<file>`), extracted with `git cat-file blob`.

| File | Status | Bytes (archive) | SHA-256 (archive) |
| --- | --- | ---: | --- |
| `DamagedDocument_5_0_21.zip` | already uploaded at e059a85 (staged by S07) | 500 | `939cbf90a733d4b9b8ab268aa579d61e3a68463500a3f45d7f5c36303b60a999` |
| `DamagedUniqueDocuments_5_0_21.zip` | NEW, to upload | 656 | `8a54047e4a4aef16f1c5897fd783ace2b9326139edd16f21757579ce77d84117` |
| `DamagedIndexKeys_5_0_21.zip` | NEW, to upload | 1,786 | `a6adb806bfdde25ff168518d1002afa3c19d35b46de7419d826a15b7ea85c4d2` |
| `DamagedSalvageDuplicate_5_0_21.zip` | NEW, to upload | 663 | `e3ef86a36b27a54f3231cf28a474db9bd0dc1434b800632c3c77c9b699cf93bc` |

Entry hashes (from `LiteDB.Tests/Resources/RegressionFixtures.md` at split/src-3027):

| Archive | Entry | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| DamagedDocument_5_0_21.zip | `damaged.db` | 32,768 | `2e23a96afa6519c0fab10793e5cb3366134c21c59c32c32b2106013464111e16` |
| DamagedUniqueDocuments_5_0_21.zip | `damaged.db` | 40,960 | `64dd221ccf799531880bf8609ec01367c53004100aad7fcf0f6c5305649fe9c6` |
| DamagedIndexKeys_5_0_21.zip | `damaged.db` | 139,264 | `fc57e955b895f9efe8cf74dfaad37d036d07f304de647fb2e1d63e1a9b2ec1af` |
| DamagedSalvageDuplicate_5_0_21.zip | `damaged.db` | 40,960 | `590bc75904d7a1740528143291349f31841003944a7cc263ced96aaaf10378e8` |

#### Producer

LiteDB 5.0.21 NuGet package (`.nupkg` SHA-256
`938a4f5f9d6a28383de8ccfcbdb8897e78432399215232cf38dbf147e03ec167`, assembly
`lib/netstandard2.0/LiteDB.dll` 5.0.21.0, SHA-256
`ae31ac6a93549217b9e8b81497d1ee831658ade6df9e1ee20f2838f22de5e218`).

Environment: written 2026-09-27/28 (UTC) on Linux x64 (Ubuntu 24.04.4 LTS, ext4), .NET SDK
10.0.401, `LANG` unset (invariant culture, collation LCID 127 IgnoreCase). DamagedDocument,
DamagedUniqueDocuments and DamagedIndexKeys ran on .NET 10.0.12 (Release); DamagedSalvageDuplicate
on .NET 8.0.31.

#### Generator

`tools/RegressionFixtures5021/DamagedFiles.cs` (committed on `split/04-legacy-salvage`; its host
`tools/RegressionFixtures5021/Program.cs` + csproj land with S06, and the four registry rows are an
S04 integration patch). Commands, from the repository root of the integrated tree:

```sh
DOTNET_ROLL_FORWARD=LatestMajor dotnet run --project tools/RegressionFixtures5021 -- DamagedDocument /tmp/fixtures/DamagedDocument
DOTNET_ROLL_FORWARD=LatestMajor dotnet run --project tools/RegressionFixtures5021 -- DamagedUniqueDocuments /tmp/fixtures/DamagedUniqueDocuments
DOTNET_ROLL_FORWARD=LatestMajor dotnet run --project tools/RegressionFixtures5021 -- DamagedIndexKeys /tmp/fixtures/DamagedIndexKeys
dotnet run --project tools/RegressionFixtures5021 -- DamagedSalvageDuplicate /tmp/fixtures/DamagedSalvageDuplicate
```

Regenerated bytes differ from the committed ones only in the header creation time (bytes
68..75); the damage is at the same offsets (verified 2026-09-28 at #3027). Every damage is a BSON
string length overwritten with `0x7FFFFFF0` after the package closed the file;
DamagedSalvageDuplicate also rewrites two stored values, so its documents disagree with their
index nodes (5.0.21 could not write that state).

#### Expected consumer behavior (S04 semantics, DECISIONS D2)

- DamagedDocument: the default writable open fails with `INVALID_DATAFILE_STATE` (999), names
  collection `c` and the remedies, and leaves the data file byte-for-byte unchanged (no rebuild
  mark). `Auto-Rebuild=true` keeps documents 1 and 3 and the readable part `{_id: 2, a: "keep-2"}`,
  records it in `_rebuild_errors` (plus the `stage=opening` diagnostic), and keeps a backup equal
  to the original. A read-only `legacy index scan` open reports the damage when a scan reaches
  document 2 and changes nothing.
- DamagedUniqueDocuments: `Auto-Rebuild=true` keeps 1, `{_id: 2}` and 4, reports document 3 (its
  null key would repeat in unique index `b`); the index stays unique.
- DamagedIndexKeys (header byte 191 set by the test): each collection keeps 1 and 3 and index `k`;
  document 2 is reported (invalid key for `maxed`/`mined`/`long`, keys not computable for `throws`).
- DamagedSalvageDuplicate: `Auto-Rebuild=true` keeps 1, `{_id: 7}` (the second readable part) and 9,
  reports the first readable part (repeats unique key "u-1"), reports no "same _id" error.

Consumers: `LiteDB.Tests/Regressions/LegacyDamagedDocument_Tests` (all four);
`ReadOnlyStorageEngine_Tests.Damaged_5_0_21_file_over_a_read_only_stream_reports_the_damage_and_changes_nothing`
(S07, DamagedDocument); repro `Issue_3027_LegacyDamagedDocument` (DamagedDocument);
`scripts/test-5021-regression-compatibility.py` scenario `DamagedDocument` (integration patch).

## DeepDocuments.zip (litedb-org/LiteDB#2981)

Documents nested 300 and 2000 levels deep, which released engines without a nesting limit stored and read. Written
2026-12-25 on Linux x64 (.NET 8) with the released NuGet packages by `tools/DeepDocumentFixture` of litedb-org/LiteDB,
which documents the content. Synthetic data only.

| Entry | Writer | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| `v5.db` | 5.0.21 | 81920 | `f4ea80ee185bf62cfd59700ce0a715a94df94cd61a9db73e9def59bc87be1824` |
| `v5-encrypted.db` | 5.0.21, password `secret` | 90112 | `ff0829313bbdfee1b56110fb1dbaeb0df3ebadcacb5367d4b29de28573c4302e` |
| `v4.db` | 4.1.4 | 61440 | `46f43348c89f878d27deb1a05c6e8d91810278c59b6051decec71bda90da2f4d` |
| `v5-stale-key.db` | 5.0.21 | 40960 | `0ffbc926b836aff2ce35f0feee8c57877baefee7d8f51280db175a50f2e2cf2a` |
| `v6-prerelease-vector.db` | 6.0.0-prerelease.114 | 40960 | `a8648be2d3a2ff5048290371c88d54500ea180ef3890c5c6076dfe27933d1a7e` |

## VectorFreePages_6_0_0_prerelease_355.zip (litedb-org/LiteDB#3235)

Vector indexes whose free page list holds pages without space for another node. Written 2026-12-25 on Linux x64
(.NET 8) with the published NuGet package 6.0.0-prerelease.355 by `tools/VectorFreePagesFixture` of litedb-org/LiteDB,
which documents the content. Synthetic data only. The collation is ordinal, so the files open on every platform. No byte was changed afterwards.

| Entry | Content | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| `ok.db` | as many documents as that package can insert | 139264 | `559ad042cc16e609c136bde1091e7c4870bf6551ef988cc9f868d3e49c257778` |
| `failed.db` | the same, then one failed insert (marked as damaged) | 139264 | `9ff78a1ccacbf5dacaad8ec62d1f664fe259a3133cbaad368ee0b8d6ecbe90c3` |
| `list.db` | two pages that are too full listed before one with space | 368640 | `80cc4b69475d4af3078a471cc954cd0facd5ff5915da5989acc4d99be9b9677c` |

### LegacyLogs_5_0_6_to_5_0_21.zip

1,354,323 bytes. Data and log pairs of five released packages, plain and encrypted (password `wal-secret`), copied while the
database was open. The log alone holds inserts, updates, deletes, a new, a dropped and a multikey index, a dropped and a new
collection, a stored file, a deleted file, the user version, and the pages of a transaction that never committed. No byte was
changed after the package wrote it. Each package read the expected content back from a copy of its pair.

To keep the logs small, the generator lowered the package's in-memory page limits by reflection just before that last
transaction, so that the package's own code wrote its pages to the log early.

Generator: `tools/LegacyLogFixtures` in the LiteDB repository, run once per version on Linux x64, .NET 8, invariant culture.
Content and expected result: `LiteDB.Tests/Utils/LegacyLogContent.cs` there.

| Package | SHA-256 of the `.nupkg` | SHA-256 of `lib/netstandard2.0/LiteDB.dll` |
| --- | --- | --- |
| LiteDB 5.0.6 | `117391549c6132b1e2745e790c3b08f034b9a4a634587536275147bd16dc3ec1` | `136ddfc7b0d786c869458231f17b2b935d67f42291949e2df0b08f7f29d8ed75` |
| LiteDB 5.0.9 | `a070629136807327b70f0dc66900e2ebc4f1ba9ccf39bbd8208ac7d07ad3768c` | `50da7a71860addd3f894d396d449e6063180311860db9b0475db51f6e47d5162` |
| LiteDB 5.0.12 | `24b45f61d5ee3aadcd5d49d9cd14294c454ff8c0d46d5e9fcf57e22ad79fcaa1` | `65a1580c7b3220fb40df0fc55617c0fb6971297757e72d78d3cdd31b59a9a478` |
| LiteDB 5.0.17 | `96d654cb17aa6935ffda9a5d50c4d3cd53b49e966e470e376e865950d003d088` | `93923d6a5437edd987f4a774e99631239716791ad2f56c96d06e67e2b68a147f` |
| LiteDB 5.0.21 | `938a4f5f9d6a28383de8ccfcbdb8897e78432399215232cf38dbf147e03ec167` | `ae31ac6a93549217b9e8b81497d1ee831658ade6df9e1ee20f2838f22de5e218` |

| Entry | Bytes | SHA-256 |
| --- | ---: | --- |
| `5.0.6-plain.db` | 172,032 | `491bf8e6a9b6844fb625cf4d597695bfd8a4cb2b9bc68939bad21c9aea89779a` |
| `5.0.6-plain-log.db` | 655,360 | `756b2093d291eb16d08c9e7f53765a969c9ebe490066434b3b5cea53df89d8b0` |
| `5.0.6-encrypted.db` | 180,224 | `795160e097dd0a83645a2269dfac0302dce804215fd534e46e4c7e29b1f760aa` |
| `5.0.6-encrypted-log.db` | 827,392 | `c40996a513eb83fbdee235587be13d47e316e64dbab2f3440f412ce59d140c5d` |
| `5.0.9-plain.db` | 172,032 | `b9a92e0872e5a54de9e5592f66e7849a1f2cedcf18dc06eec1f11c9d769ed1ef` |
| `5.0.9-plain-log.db` | 819,200 | `b76520ef91d0c3918a630a6d1479d3d27103dc1b367e14c02115a6122c1f36ea` |
| `5.0.9-encrypted.db` | 180,224 | `edc42997e61634cf95fa18829023daff87d6b865f2ec408eaad49ca0448ec9e8` |
| `5.0.9-encrypted-log.db` | 827,392 | `e07deb2d5c899681e108f1e6bcfd7df630c82d086346e1c71d3d15ec94bcc8a0` |
| `5.0.12-plain.db` | 172,032 | `181b8535a58b1b830d76747b2fa4fe0ba8521dceb4d847e417621e9ecf1922b1` |
| `5.0.12-plain-log.db` | 811,008 | `f0607433db8d5c1f7dfc7e977d886ac0c26ca8b95d062567bc0f2ffc1356fc73` |
| `5.0.12-encrypted.db` | 180,224 | `599d5c775e3af1043e44651ad139184e6ec98cd28875f1b434a1723c2b885be9` |
| `5.0.12-encrypted-log.db` | 827,392 | `f34a9fdbb66669a8a5a9765167271c627e386267d4997e4c8a5ee920b2038b18` |
| `5.0.17-plain.db` | 172,032 | `19c0589a9316c0a6c9c5846b14ea1733a38c7fd3a768d3d09b6076168ae5365d` |
| `5.0.17-plain-log.db` | 811,008 | `1b1aa77a51b75217f36d5b2b4cb6bc3b11b1431aba0ac59905fcebc2f9cc6685` |
| `5.0.17-encrypted.db` | 180,224 | `b663aef75e594522236eb71342849933df329ef00365d2accb39a99b4c128896` |
| `5.0.17-encrypted-log.db` | 819,200 | `03df99ad0e1e3aa8a823f00ff01d14a49613d50011bae187471da55acf4408f2` |
| `5.0.21-plain.db` | 172,032 | `0c01af519269fb5a7ef3c5b9315cf93d53b59f563d0a6ce897975d5b8386c4b3` |
| `5.0.21-plain-log.db` | 811,008 | `3ec7a5d7673ccf2c8512986e7be8c02eb3eeb36eb74953f0c70d9b5958b58c35` |
| `5.0.21-encrypted.db` | 180,224 | `e98f62342d7a7c5e0b1127f16c48bb06aefc4c0b25f4a65584478276f61a1a92` |
| `5.0.21-encrypted-log.db` | 819,200 | `e4083b0d5f10f9489638c92da742fb2e7b71dd1ff5fbeae90dea1f6d4f7dc23a` |

## VectorKeys_6_0_0_prerelease_355.zip

Vectors as keys of ordinary indexes, alone and inside documents and arrays, as the published 6.0.0-prerelease.355 package
wrote them, with an ordinal collation. Written 2026-12-25 on Linux x64 (.NET 8) by `tools/VectorKeysFixture` of litedb-org/LiteDB. Synthetic data only.
Consumer: `Issue3190_Tests`.

| Entry | Bytes | SHA-256 |
| --- | ---: | --- |
| `keys.db` | 98304 | `49832b732faac87a89603041d103b0dedd6b0d0391984ea81d2bd194579ade50` |

## `EarlyV5Files.zip`

Real files of LiteDB 5.0.0 to 5.0.5, which stored `LIMIT_SIZE` in the header bytes 92 to 95. Written on .NET Core
3.1 (except `behind-end.db`) by `tools/EarlyV5Fixture` of litedb-org/LiteDB; its header comment has the commands and the contents.

| Entry | Written by | State |
| --- | --- | --- |
| `v500.db` | 5.0.0 | default limit, bytes 92 to 95 are `FF FF FF FF` |
| `limit.db` | 5.0.5 | `LIMIT_SIZE` 100 MiB, bytes `00 00 40 06` |
| `encrypted.db` | 5.0.5 | as `limit.db`, password `secret` |
| `wal.db`, `wal-log.db` | 5.0.4 | `CHECKPOINT` 0: everything but an empty data file is in the log |
| `continued.db` | 5.0.5, then 5.0.21 | 5.0.21 left the old limit in bytes 92 to 95 |
| `behind-end.db` | 5.0.0 on .NET 8 | every index entry is linked behind the end of its index: found by `_id`, not by a scan |

| Entry | Bytes | SHA-256 |
| --- | ---: | --- |
| `v500.db` | 57,344 | `480123843609495ab6fd6eb36c62d6e93f03bb86ad2ea3d13e101d7d99ae8bd1` |
| `limit.db` | 57,344 | `129e45382e6200cb2ca6e82afc6e27e6b266ccd4583b5628623e077ce4ad1c10` |
| `encrypted.db` | 65,536 | `79a0892382795a3fd0d6cfb7808ebf0a8d0e3dd36150dae9a5e2feaecc60bc6d` |
| `wal.db` | 8,192 | `132292620e2951f7e70804695510d8e2f84c42f9aa3ea56732f7faa7e76f8f02` |
| `wal-log.db` | 155,648 | `dac732eec99556ded676fec2e6d94edd23d48a333621418d346eb4fe6e027bca` |
| `continued.db` | 57,344 | `efdd9ed9c284772dbed0f15b97efc2fb99ee726b86e970d2b03f6b2d15906b9d` |
| `behind-end.db` | 57,344 | `7406c827f2338864364e56536ae8208f9d59fc893fdd406330378286eb5443ac` |
