# Slice 8: let more models and transactions use generated mapping

Orchestrator's brief, 2026-12-23. General rules: `perf-build-brief.md`. Plan: `perf-alloc-design.md`, slice 8. How the emitter is
meant to grow: `perf-s6.md`, "How slices 8a and 8b extend the read method".

## Goal

Slices 5 and 6 only help models the generator accepts. Many ordinary models are refused today. After this slice they can use a
generated collection and get the direct reads. The owner's words for the whole PR: "using source generation to its fullest extend".

## Parts, in this order, one commit each

1. **8c, transactions.** A `GetGeneratedCollection<T>` extension on `ILiteTransaction`, backed by an optional interface. No new member on
   `ILiteTransaction` itself. Another implementation of the interface gets a clear exception, not a cast error. Same results, locking
   and lifetime rules as `GetCollection<T>` on the handle. `LiteTransaction.cs` is at 499 of 500 lines: use a new partial file.
2. **8a, nested data.** Nested entities, `List<T>`, arrays and the common collection interfaces of supported types, lists of entities,
   dictionaries with a typed value.
3. **8b, construction.** Init-only and `required` properties, constructors with parameters, positional records.

## Conditions

1. **Same stored documents and same entities as runtime mapping**, in both directions: a file written by one is read by the other. This
   covers null against missing against empty, field order, enum storage, `TrimWhitespace`/`EmptyStringToNull`/`SerializeNullValues`, and
   which constructor is chosen when there are several.
2. **Never lose data silently.** When an instance in a nested member or list has a more derived type than declared, runtime mapping
   stores `_type` and reads the derived type back. Generated code gives the same result or refuses with a clear exception. The same
   holds for mapper settings it cannot honour (custom types, `BsonRef`, `ResolveMember` and so on), which must be refused as today,
   also when they concern only a nested type.
3. **Type cycles and depth.** A type that contains itself, directly or through a list, must compile, and must respect the mapper's depth
   limit like runtime mapping, or be refused with a diagnostic. No endless generation and no stack overflow.
4. **Compatibility.** A model accepted today keeps the same documents and gets no new error or warning. Maps compiled by an earlier
   generator keep working. New public members are additive, documented as meant for generated code where that is so, and as few as
   possible.
5. **The slice 6 rules stay:** no user code (setters, constructors, `Add` of a user collection) inside the engine; all values are read
   before the entity exists; assignment order like runtime mapping; slots own what they hold; damaged data gives the same exception as the
   document path.
6. **Language and targets:** generated code compiles as C# 8 to 12 where the model itself does, with nullable on and warnings as errors, and
   without trim or AOT warnings. Models in nested, generic or global namespaces: supported or refused with a diagnostic, not broken code.
7. The generator stays incremental: an unrelated edit does not regenerate output.
8. A shape you leave out keeps a diagnostic that names the member and the reason, and is listed in `docs/AOT.md`.

If a condition conflicts with a part, leave the shape refused and say so. Do not weaken the condition.

## Tests

- Compatibility vectors per new shape, over BSON and compact storage, each compared with runtime mapping both ways.
- Generator diagnostics, incrementality and language-version tests; `LiteDB.AotTests`; the feature-parity script.
- The fuzz target `mapper` gets the new shapes without changing what recorded inputs mean.
- Allocated-byte tests for nested entities and lists: reading through the direct path must beat the document path.
- Show for the central tests that they fail without the change.

## Working rules

- Branch `v6/wip-perf-s8`, starting from slice 6 (`65313afa2e70acebf6e07e2c88e19c9f8ed5679d`). When the orchestrator sends the integrated
  head (slices 1 to 7 and 10), rebase onto it. Hosted Full CI runs only after that rebase.
- No benchmarks and no allocation harness on this machine. Allocated-byte unit tests are fine.
- No existing assertion is changed without a coverage-ledger entry and a reason in the log.
- Log: `/tmp/litedb-proto/phases/perf-s8.md`, with decisions marked as yours, never as the owner's.

## Report points

1. After 8c and 8a: commits, what is supported and refused, the new public API, test numbers. An independent review starts then.
2. After 8b: the same.
