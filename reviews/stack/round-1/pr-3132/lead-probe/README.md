Lead's own check at bce0a5431, net8.0, Release. Probe: insert + count with `Connection=shared`.
1. write a/x.db -> count 1; files left: x.db, x.db-lock, x.db-shm
2. mv a b; write b/x.db -> IOException "Shared coordination database identity/namespace mismatch." (repeats forever)
3. cp -r a c; write c/x.db -> same
4. rename x.db and x.db-shm to y.db, y.db-shm -> same
5. relative path, symlinked directory -> fine
