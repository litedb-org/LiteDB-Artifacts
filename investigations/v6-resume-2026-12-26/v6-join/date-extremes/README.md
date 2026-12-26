# Index keys of DateTime.MinValue and MaxValue, independent of the time zone

Current: `date-extremes-on-afb3330.bundle`, branch `local/date-extremes-2`, tip `2585225`: one commit on top of PR 3250 at
afb33308 (contains dev a3017068). It needs afb33308.

    git fetch date-extremes-on-afb3330.bundle local/date-extremes-2

- Not pushed. Once PR 3250 is in dev: restart branch claude/project-thread-843e8t from dev, cherry-pick the commit, run one
  more review of the join, open a draft PR. Merging needs the maintainer's go.
- `INDEX_ORDER_VERSION` is 3, so files of prereleases with revision 1 or 2 are corrected once.
- Seven review rounds on 2026-12-25 on the older base; the last found nothing above low. The join itself is not reviewed yet.
- Full suite on 2585225, net8.0, 2026-12-26: 8,007 of 8,010 passed, 0 failed, 3 skipped. net10.0 and net481 not run yet.
- `date-extremes.bundle` is the older version (tip 416f6e3) with the single commits.
