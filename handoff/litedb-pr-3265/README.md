# Damaged 5.x logs: test tools for LiteDB pull request 3265

Scratch tools, not a maintained test suite. They look for documents that a rebuild loses, mixes or puts into the wrong
collection when a page in a 5.x log is damaged.

- `generate` writes a random database with LiteDB 5.0.21, whose last changes are only in the log.
- `check` damages it many times, rebuilds each copy with the LiteDB source you point it to, and compares the documents.

```
export LiteDBRepository=/path/to/LiteDB
dotnet build generate -c Release -o out/generate
dotnet build check -c Release -o out/check
dotnet out/generate/gen.dll /tmp/case7006 twin 7006
dotnet out/check/check.dll /tmp/case7006twin pid /tmp/work 40
```

The arguments of `check` are the database without `.db`, the mode, a work folder (**its files are deleted**) and the number
of damages. Modes: `pid` (page number in the log), `col` (collection of a page), `bit` (one bit of that collection), `node`
(document address in the primary key), `bytes` (one random bit); `h` only rebuilds the healthy file.

In the output, `WRONG n` with n above 0 is a document in the wrong collection, which must never happen. `TORN` and `MIX` are
documents with parts of two versions: seed 7006 shows the one that issue 3260 describes. `lost` and `changed` are expected for
damaged pages. `LOSTUNNAMED` means that no report names the document; other reports can still cover it by address or page.
