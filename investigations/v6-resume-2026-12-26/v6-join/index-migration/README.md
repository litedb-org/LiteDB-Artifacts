# Merging PR 3237, 3239 and 3240

Trial merge of 3237 (ca57469ca) + 3239 (4b12087e8) + 3240 (1e273b51d): not kept here, all three are merged.
1,358 focused tests pass on .NET 10.

What must hold after the merge, whichever PR comes second:

- `Index.cs`, `EnsureIndex`: `ReadDocument(reader, expression.FieldsToRead, utcDate, ...)`: `FieldsToRead` from 3237, `utcDate` from 3240.
- `IndexMigration.cs`: both `data.ReadDocument(reader, null, ...)` for ordinary indexes (`RebuildOrdinaryIndex`, `GetMigrationKeys`)
  must pass `utcDate`, not `false`. Git merges this line without a conflict and leaves `false`, and then compact documents are read as local time.
- `FindStaleMemberPathDocuments`: keep `if (!computedOnly)` and the new last argument (`null`).
- `ReorderMemberPathIndexes` (in `IndexMigrationStaleKeys.cs`) takes over 3240's `sameLength` repair.
- `VectorIndexQuery`: use `this.Field` (3239) with `FieldsToRead` (3237). A limit needs `holdsField` and `HasCurrentKeys`.
- `addtest.py` adds the test that fails if the `utcDate` argument is lost.
- `.github/scripts/test_compose_repro_matrix.py`: the expected set must name the reproductions of all merged PRs (Issue_1776, 3191, 3192, 3198 twice); otherwise the Linux build job fails.
