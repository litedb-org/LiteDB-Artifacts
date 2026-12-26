# Material for litedb-org/LiteDB#3254

The state of the work and the next steps are in the handoff comment on the pull request.

- `bugs-beside/`: shows bugs that exist on dev, are not fixed by the pull request and have no issue.
  Run `dotnet run -c Release -p:LiteDBRepo=/path/to/LiteDB`. Checked on 2de95cff8: 1, 3 and 4 fail, 2 does not.
- `reviewer-programs/`: throwaway tests and programs of the reviews (mappers and transforms that end the
  transaction, encrypting mappers, engines that fail late, coordinated clients). Copy a `*_Tests.cs` or
  `*_fuzz.cs` file into `LiteDB.Tests/Database/`; a `*.Program.cs` file is a console program. They were
  written against different commits and are not maintained: a failure can be an outdated expectation.
  What matters from them is already in the tests of the pull request.
- `scripts/run-suite.sh`: the full test suite in its sessions, two at a time.
