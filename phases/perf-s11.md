# Slice 11: single inserts without durable commits

**Result: no library change.** On a real disk no part of an insert can be made faster in the total without giving up a
guarantee. `v6/wip-perf-s11` stays at its parent `dd57fadd9` with no commit and is not pushed.

## The measured split

Microseconds per insert, net10.0, run 51299306801 (median of 5 rounds of 5 s, timers on). Summed over all callers, so with
16 callers the waits of 15 threads are included. "16/1" = 16 callers on 1 collection, "16/16" = on 16 collections.

| part | Linux disk 1 | 16/1 | 16/16 | RAM disk 1 | 16/1 | 16/16 | Windows disk 1 | 16/1 | 16/16 |
|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| **callers / rate** | **177** | **3,240** | **2,979** | **44.1** | **1,733** | **949** | **326** | **8,718** | **7,134** |
| wait at the transaction gate (for checkpoints) | 0.1 | 1,550 | 1,901 | 0.1 | 301 | 276 | 0.1 | 5,553 | 4,913 |
| wait for the collection lock | 0.1 | 1,374 | 0.1 | 0.1 | 1,299 | 0.1 | 0.1 | 1,879 | 0.1 |
| wait for the commit (header) lock | 0.0 | 0.2 | 718 | 0.0 | 0.0 | 551 | 0.0 | 0.1 | 1,131 |
| **header lock held** | **28.8** | **46.0** | **39.9** | **20.2** | **42.0** | **36.5** | **47.2** | **70.4** | **66.8** |
| - write | 11.4 | 18.5 | 15.0 | 4.9 | 9.6 | 8.5 | 31.5 | 41.8 | 36.4 |
| - writeback request (hint) | 5.6 | 5.6 | 5.8 | 0.2 | 0.2 | 0.2 | 0.1 | 0.2 | 0.2 |
| - checksum | 2.0 | 2.9 | 2.3 | 1.9 | 2.9 | 2.3 | 2.1 | 2.8 | 2.5 |
| - frame copy | 0.8 | 3.0 | 1.6 | 0.7 | 3.2 | 1.6 | 1.0 | 2.2 | 2.7 |
| - file reservation | 0.3 | 0.5 | 0.4 | 4.4 | 10.8 | 9.8 | 0.8 | 2.0 | 1.4 |
| - prepare pages | 1.5 | 3.2 | 3.5 | 1.3 | 3.0 | 3.1 | 1.9 | 4.5 | 5.6 |
| **checkpoint** (includes waits for its locks) | **134** | **215** | **267** | **10.5** | **43.7** | **36.9** | **264** | **790** | **708** |
| - log sync | 117 | 83 | 102 | 0.1 | 0.3 | 0.2 | 172 | 206 | 166 |
| - copy pages, with data sync | 2.9 | 6.0 | 16.6 | 0.3 | 0.7 | 1.5 | 54 | 149 | 142 |
| - header sync | 0.7 | 0.8 | 0.8 | 0.0 | 0.1 | 0.1 | 13 | 14 | 12 |
| - verify the log | 8.7 | 11.5 | 9.4 | 8.0 | 11.2 | 10.0 | 20 | 24 | 20 |
| - truncate | 2.7 | 3.4 | 2.8 | 1.8 | 3.1 | 2.7 | 3.6 | 4.5 | 3.6 |

All parts and net8.0: `split-table.txt`. One caller on 16 collections was not run: in the harness a single caller only uses
the first collection, so the cell equals "1".

## What limits the total

- **Linux disk: the disk's write rate.** An insert adds about 44 KB to the log (5.3 frames of 8,256 bytes). The log must
  reach the disk before each checkpoint, so about 45 to 49 KB per insert are written. The rate is 230 to 280 MB/s in every
  v6 variant, which gives the measured 5k to 6k inserts/s. 5.0.21 did not write its log to the device at all in the traced
  run: 0.75 KB per insert reached its data file. Work saved on the processor or in a lock turns into waiting.
- **Windows disk: the checkpoint syncs.** They are 73 % of the time with one caller on net10.0 and 84 % on net8.0. With
  many callers nearly all waiting is for checkpoints.
- **RAM disk, 16 callers: the serial part.** Header lock (36 us) plus checkpoint work (15 us) is 51 us per insert, which
  matches the rate. This is the cost of one commit order and one log, not of one expensive step.

## Candidates, all against the same build with the switch off

Medians of the paired rounds; ranges are over the cells and both frameworks. Windows net8.0 in run 51299306801 was too noisy
to use (rounds differ up to 48 times), so Windows ranges marked * are net10.0 only.

| candidate | Linux disk | Windows disk | RAM disk | decision |
|---|---|---|---|---|
| no hint, four syncs | 1.00 in all 6 cells | not used there | 0.98 to 1.01 | leave |
| no hint, two syncs in both cases | 0.99 to 1.01 | not used there | 0.98 to 1.03 | leave |
| no 4 MB reservation | 0.99 to 1.00 | **0.50 to 0.59*** | 0.98 to 1.10 | leave |
| checksum before the lock | 0.99 to 1.00 | 0.99 to 1.01* | 0.97 to 1.09 | leave |
| one write per transaction | 0.99 to 1.06 | 0.92 to 1.08, very noisy | 0.93 to 1.17 | leave |
| verify the log in 64 KB reads | 0.99 to 1.01 | 0.98 to 1.15, very noisy | 0.99 to 1.05 | leave |
| one checkpoint pass per full log | 0.94 to 1.02 | 0.98 to 1.02 | 0.99 to 1.00 | leave |
| the last three together | 1.00 to 1.04 | 0.99 to 1.13 | 1.01 to 1.20 | leave, see below |

- **The hint is not the cause.** `perf-speed.md` compared four syncs with the hint to one sync without it. With the syncs
  equal, the total does not change. Without the hint, one caller's p99 falls from 494 to 119 us, but the checkpoint then
  takes that time. In a traced single-round run the build without the hint was even about 20 % slower (one round, so weak).
- **The reservation** costs time only on the RAM disk, where reserving means allocating and clearing memory.
- **Frame copy and checksum** are 3 to 6 us of a 177 to 8,700 us insert.
- **Two checkpoint passes.** With 16 callers there are about two passes per full log, because the back-off is reset before
  the first pass has finished. The second finds little or nothing. Removing it halves the verification passes and gains
  nothing in the total.
- **Larger verification reads need care.** For encrypted files they change how a damaged block is decrypted.
  `TornEncryptedRetiredSlot_HasTheSameJournalBindingDuringPublicationAndRecovery` failed with the prototype.

**Decision (mine, not the owner's):** the last three together are not taken. They do help on a RAM disk (one caller 1.08 and
1.16, 16/16 1.06 and 1.20) and may help on a disk much faster than the hosted ones, which was not measured. On the disks
where v6 is 2 to 5 times behind they give 0 to 4 % on Linux; Windows with one caller gained 6 and 13 %. That is not a clear
gain in the total for a change to the log write path. The prototype has not been through the recovery and fault-point suites.

## Parent against 5.0.21 (nothing changed, so "after" = parent)

Inserts/s, run 51299306801. Runners differ between jobs and runs; compare only within a row.

| | 1 caller: v5 / parent | 16/1: v5 / parent | 16/16: v5 / parent |
|---|--:|--:|--:|
| Linux disk net10.0 | 19,447 / 6,590 | 14,786 / 5,297 | 18,712 / 5,698 |
| Linux disk net8.0 | 18,288 / 6,601 | 13,325 / 5,287 | 18,310 / 5,738 |
| RAM disk net10.0 | 19,912 / 25,694 | 14,828 / 9,916 | 31,712 / 18,999 |
| RAM disk net8.0 | 17,700 / 20,911 | 17,170 / 11,833 | 32,365 / 16,026 |
| Windows disk net10.0 | 6,981 / 3,063 | 5,597 / 1,771 | 9,675 / 2,238 |
| Windows disk net8.0 (very noisy) | 4,319 / 1,961 | 6,983 / 1,213 | 9,976 / 1,338 |

On the Linux disk the parent is 6 to 16 % above the switches-off build (about 5,690 / 4,960 / 5,360). It always ran straight
after 5.0.21, which writes little, and its device rate was higher too. So I read this as unused disk allowance, not as a cost
of the switches; I did not test it separately. The candidates are compared with the switches-off build.

## What would close the gap

Not done here; each needs a decision outside this slice.

- Fewer log bytes per insert: every changed page is logged as a full 8 KB frame, 5.3 per insert.
- Fewer or weaker syncs, or a larger default checkpoint size: excluded by the owner's decision (#3134) and the brief.

## Runs, all on JKamsker/LiteDB, all green

| run | content |
|---|---|
| 51299306801 | split, hint, reservation, checksum, one write |
| 51303389389, 51303710454 | which files the device bytes belong to |
| 51306799105 | verification in larger reads, one write |
| 51313508308 | one checkpoint pass, all three together, durable commits as control |

Evidence: `perf-s11-evidence/`. The MB/s column of the Linux disk jobs in run 51299306801 is twice the real value. The same
counter gives 45 KB per insert on other runners and the traced log is written once, so I take it as one disk counted twice;
that runner's disk layout was not recorded.

## Proof steps of the brief

There is no library change, so these were not run: full CI, allocation report, coverage, fault-point and size checks, and
new tests. There is also nothing to merge with slice 7. Local tests were run only on the prototypes (net8.0): 853 of 854 with the
larger reads (the failure above), 538 of 538 with one checkpoint pass.

## Left on the fork, never to be merged

`v6/wip-perf-s11-diag` (`ee49d9540`, timers and switches), `v6/wip-perf-s11-harness` (`c9ff82c4f`), `v6/wip-perf-s11-probe`
(`b5c189bc1`). They can be deleted once the numbers are accepted.
