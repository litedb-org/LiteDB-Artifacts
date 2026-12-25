using LiteDB; using System; using System.IO;
var d=args[0]; Directory.CreateDirectory(d);
void T(string n, Action a) { try { a(); Console.WriteLine($"{n}: ok"); } catch(Exception e) { Console.WriteLine($"{n}: {e.GetType().Name}{(e is LiteException l ? " "+l.ErrorCode : "")}: {e.Message}"); } }
LiteDatabase O(string f, string x="") => new LiteDatabase($"filename={Path.Combine(d,f)};connection=shared{x}");
void I(LiteDatabase db,int n) { for(var i=0;i<n;i++) db.GetCollection("c").Insert(new BsonDocument{["x"]=i}); }
int C(LiteDatabase db) => db.GetCollection("c").Count();
T("6 copy .db beside idle shared connection", () => { using var db=O("a.db"); I(db,20); File.Copy(d+"/a.db", d+"/a2.db"); using var c=O("a2.db"); Console.WriteLine($"   copy has {C(c)} of 20"); });
T("7a upgrade=true then none", () => { using var a=O("b.db",";upgrade=true"); I(a,1); using var b=O("b.db"); C(b); });
T("7b initial size on one", () => { using var a=O("c.db",";initial size=1MB"); I(a,1); using var b=O("c.db"); C(b); });
T("7c wrong password beside open", () => { using var a=O("p.db",";password=x"); I(a,1); using var b=O("p.db",";password=y"); C(b); });
T("7d wrong password alone", () => { using (var a=O("q.db",";password=x")) I(a,1); System.Threading.Thread.Sleep(1500); using var b=O("q.db",";password=y"); C(b); });
T("8 rename after dispose, open new name", () => { using (var a=O("m.db")) I(a,1); File.Move(d+"/m.db", d+"/m2.db"); using var b=O("m2.db"); C(b); });
T("9 missing file readonly shared", () => { using var a=O("none.db",";readonly=true"); C(a); });
T("9b missing file readonly direct", () => { using var a=new LiteDatabase($"filename={d}/none.db;readonly=true"); C(a); });
