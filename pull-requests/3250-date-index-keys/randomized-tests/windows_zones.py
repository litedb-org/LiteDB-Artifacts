import subprocess,sys
f=subprocess.check_output('grep -rl "class LocalZone " LiteDB.Tests || grep -rl "sealed class LocalZone" LiteDB.Tests',shell=True,text=True).split()
f=[x for x in f if 'Find(string name)' in open(x,encoding='utf-8-sig').read()][0]
s=open(f,encoding='utf-8-sig').read()
k='            try\n            {\n                return TimeZoneInfo.FindSystemTimeZoneById(name);'
nl='\r\n' if '\r\n' in s else '\n'; k=k.replace('\n',nl)
assert k in s
s=s.replace(k,'''
            {
                TimeZoneInfo.AdjustmentRule Rule(double d, int m1, int w1, int h1, int m2, int w2, int h2) => TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(1900,1,1), new DateTime(9999,12,31), TimeSpan.FromHours(d),
                    TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,h1,0,0), m1, w1, DayOfWeek.Sunday), TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,h2,0,0), m2, w2, DayOfWeek.Sunday));
                TimeZoneInfo Make(double o, TimeZoneInfo.AdjustmentRule r) => TimeZoneInfo.CreateCustomTimeZone("W" + name, TimeSpan.FromHours(o), name, name, name + "D", new[] { r });
                if (name == "America/New_York") return Make(-5, Rule(1, 3, 2, 2, 11, 1, 2));
                if (name == "Europe/Vienna") return Make(1, Rule(1, 3, 5, 2, 10, 5, 3));
                if (name == "Europe/London") return Make(0, Rule(1, 3, 5, 1, 10, 5, 2));
                if (name == "Australia/Lord_Howe") return Make(10.5, Rule(.5, 10, 1, 2, 4, 1, 2));
            }
'''.replace('\n',nl)+k)
open(f,'w',encoding='utf-8').write(s); print(f)
