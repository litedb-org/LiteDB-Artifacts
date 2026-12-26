import sys
p=sys.argv[1]; s=open(p,encoding='utf-8').read()
a='''            for (var attempt = 0; !TryCreateLockFile(path, mayRetry: () => attempt < 100 && IsNewAndEmpty(parent)); attempt++) System.Threading.Thread.Sleep(5);'''
b='''            // An entry in it means that it has its rights: maybe only since the attempt, so one more attempt decides.
            var decided = false;
            for (var attempt = 0; !TryCreateLockFile(path, mayRetry: () => { if (decided) return false; decided = attempt >= 100 || !IsNewAndEmpty(parent); return true; }); attempt++)
                if (!decided) System.Threading.Thread.Sleep(5);'''
assert a in s; open(p,'w',encoding='utf-8').write(s.replace(a,b))
