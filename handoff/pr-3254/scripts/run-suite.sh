#!/bin/bash
# Runs every test session of scripts/run-ci-tests.ps1, two at a time, about 11 to 17 minutes on 4 cores.
# usage: run-suite.sh <LiteDB checkout> <LiteDB-Artifacts checkout at the revision in LiteDB.Tests/Resources/artifacts.json> [net10.0] [out dir]
# Do not run it as root: some tests need file rights to be enforced.
R=$(realpath "$1"); export LITEDB_ARTIFACTS_DIR=$(realpath "$2") FW=${3:-net10.0} OUT=${4:-$(mktemp -d)} R
cd "$R" && dotnet build LiteDB.Tests -c Release -p:TestingEnabled=true -f $FW -v q || exit 1
python3 - > "$OUT/groups" <<'PY'
import re
s=open('scripts/run-ci-tests.ps1').read(); b=s[s.index('[ordered]@{'):s.index("$results = Join-Path $repoRoot")]
for m in re.finditer(r"^\s+'?([\w-]+)'? = '([^']+)'",b,re.M): print(m[1]+'\t'+m[2])
PY
run(){ n=${1%%$'\t'*}; f=${1#*$'\t'}
 dotnet vstest LiteDB.Tests/bin/Release/$FW/LiteDB.Tests.dll /Settings:tests.runsettings "/TestCaseFilter:$f" '/Logger:console;verbosity=minimal' > "$OUT/$n.txt" 2>&1
 echo "$n: $(grep -E 'Passed!|Failed!|[Aa]borted' "$OUT/$n.txt" | head -2 | tr '\n' ' ')"; }
export -f run
xargs -a "$OUT/groups" -d '\n' -P 2 -I{} bash -c 'run "$@"' _ {} | tee "$OUT/summary"
echo "logs: $OUT"
