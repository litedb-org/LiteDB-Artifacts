# PR #3189, focus A (upgrade 5.0.21 -> v6), reviewer A-opus

Head `bce0a5431`, top of the stack `67b60845d` (#3210). Harness: two small consoles, one on the public
LiteDB 5.0.21 package, one on the head (source in `A-opus-harness/` next to this file). All runs on linux-x64, .NET 10, Release.

**Result: 0 critical, 0 high, 2 medium, 1 low.** No defect is introduced by the diff of this PR; the code
comes from lower layers, is present at the head and unchanged at the top of the stack.

---

## 1. Default Shared: a second process fails after 5 s while the first one converts a 5.0.21 file

- **Severity:** medium (fails a valid open; no data is affected; the open works once the conversion is over)
- **Where:** `LiteDB/Client/Shared/SharedMemoryAuthority.cs:119-121` at head; same lines at the top of the stack.
- **Steps:**
  1. A 5.0.21 file of some size. Mine: 157 MB, 400,000 documents, 3 secondary indexes, no log.
  2. Process A opens it with `connection=shared` (one-file mode, the default).
  3. Process B opens it with the same connection string 1.5 s later.
- **Wrong result:** B's `new LiteDatabase(...)` throws `IOException: Shared bootstrap is busy.` after 5 s.
  A needs 35 s for the conversion. Every other process that starts in that time fails the same way.
- **Expected:** B waits for the conversion, as it does in the two-file mode, or at least gets a message that says
  that another process is converting the file and that the open can be repeated.
- **Cause:** the first opener converts inside its attach, so it holds the bootstrap mutex for the whole
  conversion. An opener waits for that mutex for a fixed 5 s and then throws a plain `IOException`.
  The limit was made for an attach of milliseconds. `TIMEOUT` of the database has no effect on it.
- **Why it is realistic:** Shared exists for several processes, and `docs/migration-v6.md` (step 2 of "When you
  deploy") tells the user to let a writable process open the file first. The others then start into this window.
  I found no text in `docs/` about the 5 s or about this exception. By proportion the limit is
  reached at very roughly 20-25 MB on this machine (estimate, not measured; it runs at `nice 10`).
- **Evidence (reproduced):**

  ```
  === two processes, mode [] (one file, default)
  A  opened 35226 ms    count 400000 ok
  B  OPEN EXC after 5067ms IOException Shared bootstrap is busy.
  === two processes, mode [;shared one file=false]
  A  opened 57 ms       count 400000 ok 36675ms
  B  opened 69 ms       count 400000 ok 35506ms    ins ok 96ms
  ```

  Three connections on three threads of **one** process all wait and succeed (Direct, one-file, two-file), so only
  other processes are affected.
- **Confidence:** reproduced.
- **Proposed fix:** while the holder converts, let an opener keep waiting for the bootstrap mutex (for example
  while the header of the data file is still version 8 or 9), up to a much longer limit. If a limit stays, throw
  `LiteException` 120 with a text that names the conversion, and document it in `migration-v6.md`.

---

## 2. v6 refuses a 5.x file and its log after an interrupted drain, because it takes its own journal page for damage

- **Severity:** medium (the file cannot be opened by v6 and the message points to deleting committed data, but it
  takes an interrupted conversion, a return to 5.0.21 and then a 5.0.21 process that ends without closing)
- **Where:** `LiteDB/Engine/Services/WalIndexService.cs:254-258` (`RestoreIndex`), message at `:356-359`. The page
  is written by `HeaderJournal.Write`, `LiteDB/Engine/Disk/HeaderJournal.cs` (descriptor with page ID 0 and page
  type 0). Same code and lines at the top of the stack.
- **Steps:**
  1. A 5.0.21 file with a non-empty log (the 5.0.21 process was killed).
  2. v6 opens it writable and dies while it drains the log: after the header journal was appended to the log and
     before the log was cut.
  3. 5.0.21 opens the file again, which works, commits a transaction and is killed before it checkpoints.
  4. v6 opens the file.
- **Wrong result:** `LiteException: Cannot open this database: its log file commits a page (ID 0) that is not a
  valid page of its type, so the log is damaged or belongs to another data file. [...] move the log file aside to
  open the database without its uncheckpointed transactions.` The log is neither damaged nor foreign. The page is
  the second page of v6's own journal, and it is not committed. A user who follows the advice loses all
  transactions in the log, those of step 1 (only partly drained into the data file) and of step 3.
- **Expected:** the log is replayed. The journal pages belong to a transaction that is never confirmed, so they can
  be ignored. `docs/header-publication.md` promises this for the later conversion records ("If older engines append
  commits after the completed footer, current recovery [...] replays the subsequent legacy transactions too");
  the journal of the drain, which comes before them, has no such handling.
- **Cause:** v6 recognises its journal only at the end of the log. After 5.0.21 appended pages it is in the middle,
  and `IsLegacyPage` is applied to every page of a legacy log, before the code looks at whether its transaction is
  confirmed.
- **Evidence (reproduced):** I recorded every write, length change and flush of a real conversion, built the files
  for each prefix (also with the last write torn), opened each with the real 5.0.21, let it check the content and
  insert one document, copied the files without closing (= kill) and opened the copy with v6:

  | fixture | states | 5.0.21 still opens it | of these, v6 refuses with the message above | all other states |
  | --- | --- | --- | --- | --- |
  | plain, with log | 118 | 70 | **49** | correct |
  | encrypted, with log | 128 | 74 | **49** | correct |
  | plain, no log | 98 | 19 | 0 | correct |
  | encrypted, no log | 116 | 30 | 0 | correct |

  Log of the first refused state (after the very first write of the drain): slots 0-42 are the old 5.0.21 log, slot
  43 = page 0, type 1, transaction 7, unconfirmed; slot 44 = page 0, **type 0**, transaction 7, unconfirmed
  (`LDBJRNL1` descriptor); slots 45-48 = the new 5.0.21 commit, transaction 394, valid.
  The window is the whole drain, not one instant: of the processes I killed during the conversion of a 7 MB file
  with a 1.2 MB log, five of the 24 plain runs left exactly this state (version 8, log grown by 16 KB).
- **Way out for a user:** open the file with 5.0.21 and close it normally (checkpoint). After that v6 converts it
  correctly in all states (118/118 and 128/128). The message does not say so.
- **Confidence:** reproduced.
- **Proposed fix:** check the page type only for pages of confirmed transactions (when the confirmation is read, as
  the page-ID limit already is), or skip a page pair that is a valid own journal. Add the case "drain interrupted,
  5.0.21 commits, v6 opens" next to `LegacyJournalTail_Tests`.

---

## 3. v6 refuses a connection string with an empty option (`;;`) that 5.0.21 opened, and the guide does not say so

- **Severity:** low (clear failure at the first open, easy to correct; the message does not name the cause)
- **Where:** `LiteDB/Utils/Extensions/DictionaryExtensions.cs:78` at head; same line at the top of the stack
  (since #2757). Outside focus A, found on the way.
- **Steps:** open `filename=q.db;;timeout=1`. Two semicolons are common when an application joins optional parts.
- **Wrong result:** `FormatException: Expected '=' after a connection option name.`
- **Expected:** the database opens, as with 5.0.21 (which reads the next key as `;timeout`, so it ignores that
  option without a word), or `migration-v6.md` names the change. `docs/` does not mention it.
- **Evidence (reproduced):** 5.0.21 opens the file, writes and reopens it with that string. v6 throws after 9 ms,
  and opens the file with one semicolon.
- **Confidence:** reproduced.
- **Proposed fix:** skip empty options, or add a line to the migration guide and name the empty option in the message.

---

## Already gone at the top

Nothing.

## Checked and found correct

- **5.0.21 against v6, same data:** 16 files written by 5.0.21 (8 collations, plain and encrypted; about 60 kinds of
  index expression, multikey, unique, mixed types, LINQ indexes, renamed and dropped collections, file storage),
  each closed and with a log. v6 opened each one read-only Direct, read-only Shared, writable Direct, Shared one-file
  and Shared two-file, then reopened and rebuilt it. I ran this for 11 of the 16 files; two of them only in part
  (time limit). No lost or changed document, no index that misses a document, all modes agree, read-only opens
  leave the data file and the log unchanged. What differs from 5.0.21 is numeric comparison (settled), 5.0.21's
  incomplete `StartsWith` results, which v6 fixes, and `OrderBy` on an expression with several results, which v6 refuses.
- **Crash at any point:** 1,028 states (every write prefix, last write torn, random loss of unsynced writes) for
  plain/encrypted with/without log: v6 opens all with the right content.
- **`kill -9` of a real process** at 8 times in each of 3 modes, plain and encrypted (48 runs): the next open gives the
  full content each time.
- **5.0.21 on a finished v6 file** (Direct, Shared, read-only, `upgrade=true`): refused, data file unchanged.
- **5.0.21 on every intermediate state:** refuses it or reads the right content. If it closes normally, the next v6
  open is correct in all 460 states.
- **Five processes that open a small 5.0.21 file at the same time** (plain with and without log, encrypted with log;
  one-file and two-file): no error, no lost insert.
- **A 5.0.21 file with `initial size=20MB`** (plain; 5.0.21 does not allow it with a password), Direct and Shared: opens, size and content kept.

## Looked at, not reported

- An index on `$` (the whole document) over documents above 1,023 bytes: 5.0.21 stores a wrong short key when it
  builds such an index over existing documents; v6 refuses the conversion ("Invalid key while migrating
  collection ..."). Nothing is changed, and dropping the index with 5.0.21 helps. Such an index has no use.
- With a `-readers` folder left from the two-file mode, processes that start at the same moment in one-file mode can get
  `AdmissionConflictException: Offline coordination upgrade requires all other processes closed`. That is a change of mode
  between v6 versions, not an upgrade from 5.0.21.

## Read

`docs/migration-v6.md`, `header-publication.md`, `connection-string-parsing.md`, the parts of `release-notes.md`,
`shared-one-file-ownership.md` and `v6-decisions.md` on conversion. The PR diff for `LiteDB/`. In full, beyond the
diff: index migration, header journal, disk service (open, checksums, trailing pages), WAL index (restore,
checkpoint, drain), recovery, and most of the Shared engine and its shared-memory attach. Tests:
`LegacyConversionOpenReader`, `LegacyConversionReaderWait`, part of `LegacyIndexScanSharing`, `LegacyJournalTail`.

## Not read

Most other tests of the diff, strong-name tooling, workflow and script changes, `tools/`, `LiteDB.Fuzz` except the
start of `ConversionWaitScenario`.

## Could not check

- Windows and macOS, .NET Framework / netstandard2.0, real power loss.
- Files of 5.0.x versions other than 5.0.21.
- The matrix for 5 of the 16 files (not run: encrypted `de-DE`, `en-US/None`,
  `/None`, `sv-SE` and `en-US` with three ignore options). Their plain counterparts were run.
- The findings were not run on a build of the top of the stack. I compared the code: the files involved are
  the same there in the relevant lines.
