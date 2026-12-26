D="dotnet /work/out/a/harness/bin/Release/net10.0/harness.dll"
for l in 5000 1000 0; do rm -rf /tmp/rvl; mkdir /tmp/rvl; echo "== shared linger=$l in the process that closed the database and replaced the file"
$D lingerreplace /tmp/rvl/t.db "shared linger=$l" > /tmp/rvl/o & while ! grep -q replaced /tmp/rvl/o; do sleep 0.02; done; $D retry /tmp/rvl/t.db "shared linger=$l"; wait; done
