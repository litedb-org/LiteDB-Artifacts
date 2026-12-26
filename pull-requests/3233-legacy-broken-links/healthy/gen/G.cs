using LiteDB; using System; using System.IO; using System.Linq; using System.Collections.Generic;
static class G {
 static BsonDocument D(params object[] a){var d=new BsonDocument(); for(int i=0;i<a.Length;i+=2) d.RawValue[(string)a[i]]=a[i+1] as BsonValue ?? new BsonValue(a[i+1]); return d;}
 static BsonArray A(params object[] a)=>new BsonArray(a.Select(x=>x as BsonValue??new BsonValue(x)).ToList());
 static DateTime U(long t)=>new DateTime(t,DateTimeKind.Utc);
 static BsonValue[] AllVals()=>new BsonValue[]{ int.MinValue,-1,1,int.MaxValue,long.MinValue,long.MaxValue,5000000000L,0.1,-0.0,double.MaxValue,double.Epsilon,double.PositiveInfinity,double.NegativeInfinity,1.10m,decimal.MaxValue,decimal.MinValue,"a"," sp ","","ß\0x","日本語",new string('k',500),D("a",1),D(),D("a",D("b",A(1,"x",BsonValue.Null))),A(1,2),new byte[0],new byte[]{1,2,3},new byte[500],ObjectId.NewObjectId(),new ObjectId(new byte[12]),Guid.Empty,Guid.NewGuid(),true,false,
   DateTime.MinValue,DateTime.MaxValue,U(0).AddHours(5),U(DateTime.MaxValue.Ticks).AddHours(-5),U(630000000000000000),new DateTime(2016,11,6,1,30,0,DateTimeKind.Local),new DateTime(2016,11,6,8,30,0,DateTimeKind.Utc),new DateTime(2016,11,6,9,30,0,DateTimeKind.Utc),new DateTime(2016,3,13,10,30,0,DateTimeKind.Utc),new DateTime(1969,12,31,23,59,59,999,DateTimeKind.Utc)};
 static string only;
 static void Run(string dir,string ver,string name,Action<LiteEngine> act,string pw=null){ if(only!=null&&!name.Contains(only)) return; var f=Path.Combine(dir,ver+"-"+name+(pw!=null?"-enc-":"")+".db"); File.Delete(f); File.Delete(f+".txt");
  try{ using(var e=new LiteEngine(new FileDiskService(f,new LiteDB.FileOptions{Journal=true}),pw)) act(e);
   using(var e=new LiteEngine(f,pw)) Dump(e,f+".txt"); }catch(Exception x){ Console.WriteLine(ver+" "+name+" OLD FAIL "+(Environment.GetEnvironmentVariable("ST")!=null?x.ToString():"")+x.GetType().Name+" "+x.Message); File.Delete(f+".txt"); } }
 public static void Dump(LiteEngine e,string file){ var l=new List<string>{"V "+e.UserVersion}; foreach(var c in e.GetCollectionNames()){ l.Add("C "+c); foreach(var d in e.FindAll(c)) l.Add("D "+c+" "+Canon.S(d)); foreach(var i in e.GetIndexes(c)) if(i.Field!="_id") l.Add("I "+c+" "+i.Field+" "+i.Unique
#if V4
  +" "+i.Expression
#endif
 );} l.Sort(StringComparer.Ordinal); File.WriteAllLines(file,l);}
 static void T(string n,Action a){ try{a();}catch(Exception x){Console.WriteLine("  op "+n+": "+x.Message.Split('\n')[0]);} }
 static void Idx(LiteEngine e,string c,string f,bool u=false,string ex=null){ T("idx "+f+" "+ex,()=>{
#if V4
  if(ex!=null) e.EnsureIndex(c,f,ex,u); else
#endif
  e.EnsureIndex(c,f,u);}); }
 static void Reopen(string dir,string ver,string name,params Action<LiteEngine>[] acts){ if(only!=null&&!name.Contains(only)) return; var f=Path.Combine(dir,ver+"-"+name+".db"); File.Delete(f); foreach(var x in acts) using(var e=new LiteEngine(f)) x(e); using(var e=new LiteEngine(f)) Dump(e,f+".txt"); }
 class Snap:FileDiskService{ public string P,Dir,Tag; public static int N; public Random R; public bool On; public Snap(string f):base(f,new LiteDB.FileOptions{Journal=true}){P=f;}
  static void Cp(string a,string b){ System.Diagnostics.Process.Start("cp",new[]{a,b}).WaitForExit(); }
  public override void WritePage(uint id,byte[] b){ base.WritePage(id,b); if(On&&N<40&&R.Next(25)==0){
#if !V300
 Flush();
#endif
 var t=Path.Combine(Dir,Tag+"-"+N++.ToString("00")+".db"); Cp(P,t); var j=P.Replace(".db","-journal.db"); if(File.Exists(j)) Cp(j,t.Replace(".db","-journal.db")); } } }
 static void Crash(string dir,string ver,int seed,string pw){ var tag=ver+"-wcrash"+(pw!=null?"-enc-":"")+seed; var f=Path.Combine(dir,"work.db"); File.Delete(f); Snap.N=0; var r=new Random(seed); var sn=new Snap(f){Dir=dir,Tag=tag,R=r};
  using(var e=new LiteEngine(sn,pw)){ for(int i=0;i<60;i++) e.Insert("a",D("_id",i,"b",new byte[r.Next(9000)])); Idx(e,"a","n"); sn.On=true;
   for(int k=0;k<30;k++){ var c="abc"[r.Next(3)].ToString(); switch(r.Next(5)){ case 0: e.DropCollection("c"); break; case 1: foreach(var d in e.FindAll("a").ToList().Where(_=>r.Next(3)==0)) { d["b"]=new byte[r.Next(12000)]; e.Update("a",d);} break; case 2: foreach(var d in e.FindAll(c).ToList().Where(_=>r.Next(3)==0)) e.Delete(c,d["_id"]); break; default: e.Insert(c,Enumerable.Range(0,r.Next(1,50)).Select(i=>D("_id",1000+k*100+i,"n",i,"b",new byte[r.Next(8000)])).ToList()); break; } } }
  foreach(var t in Directory.GetFiles(dir,tag+"-??.db")){ var rec=t.Replace(".db","r.db"); var j=t.Replace(".db","-journal.db"); File.Copy(t,rec,true); if(File.Exists(j)) File.Copy(j,rec.Replace(".db","-journal.db"),true); try{ using(var e=new LiteEngine(rec,pw)) Dump(e,rec+".txt"); File.Copy(rec+".txt",t+".txt",true); }catch(Exception x){ Console.WriteLine("OLDFAIL "+Path.GetFileName(t)+" "+x.Message.Split('\n')[0]); File.Delete(t); File.Delete(rec);} } }
 static void Main(string[] a){ var dir=a[0]; if(a.Length>3){ for(int i=0;i<int.Parse(a[3]);i++) Crash(dir,a[1],i,i%3==2?"pw":null); return; }  var ver=a[1]; only=a.Length>2?a[2]:null;
  { var t0=new DateTime(2016,11,6,7,0,0,DateTimeKind.Utc); Reopen(dir,ver,"zredst",e=>{ for(int i=0;i<3000;i++) e.Insert("log",D("_id",t0.AddMinutes(i*0.1),"n",i,"p",new byte[i%700])); },e=>{ for(int i=3000;i<3004;i++) e.Insert("log",D("_id",t0.AddMinutes(i*10),"n",i)); });
   Reopen(dir,ver,"zredst2",e=>{ for(int i=0;i<3000;i++) e.Insert("log",D("_id",t0.AddMinutes(i*0.1),"n",i,"p",new byte[i%700])); },e=>{ for(int i=0;i<3000;i+=40) if(i<600||i>1800) e.Delete("log",t0.AddMinutes(i*0.1)); for(int i=0;i<30;i++) e.Insert("log",D("_id",t0.AddMinutes(-1-i*10),"n",i)); });
   Reopen(dir,ver,"zredstdoc",e=>{ for(int i=0;i<30;i++) e.Insert("log",D("_id",D("s",1,"t",t0.AddMinutes(i*10)),"n",i)); },e=>{ for(int i=30;i<34;i++) e.Insert("log",D("_id",D("s",1,"t",t0.AddMinutes(i*10)),"n",i)); }); }
  Run(dir,ver,"allids",e=>{ foreach(var v in AllVals()) T("ins",()=>e.Insert("c",D("_id",v,"v",v))); });
  Run(dir,ver,"idxallvals",e=>{ int n=0; foreach(var v in AllVals()) e.Insert("c",D("_id",++n,"v",v,"u",n)); foreach(var v in new[]{BsonValue.MinValue,BsonValue.MaxValue,BsonValue.Null}) e.Insert("c",D("_id",++n,"v",v)); Idx(e,"c","v"); });
  foreach(var pw in new[]{null,"pw"}) Run(dir,ver,"nestedDates",e=>{ int n=0; foreach(var v in AllVals().Where(x=>x.IsDateTime)) { T("ins",()=>e.Insert("c",D("_id",D("d",v,"n",n++),"v",v))); T("ins",()=>e.Insert("arr"+n,D("_id",A(v),"v",v))); T("ins",()=>e.Insert("solo"+n,D("_id",v,"v",v)));} },pw);
  Run(dir,ver,"idxcase",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"Name",i,"name","x"+i)); Idx(e,"c","Name"); Idx(e,"c","name"); });
  Run(dir,ver,"idxdot",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"a",D("b",i),"ab",i*2)); Idx(e,"c","a.b"); Idx(e,"c","ab"); });
  Run(dir,ver,"idxunders",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"user_id",i,"userid",-i)); Idx(e,"c","user_id"); Idx(e,"c","userid"); });
  Run(dir,ver,"idxlong",e=>{ var p=new string('p',34); for(int i=0;i<20;i++) e.Insert("c",D("_id",i,p+"1",i,p+"2",-i)); Idx(e,"c",p+"1"); Idx(e,"c",p+"2"); });
  foreach(var nm in new[]{"_","my-field","1abc","a.b-c","my_f"}) Run(dir,ver,"idxname"+nm.Replace('.','d'),e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,nm,i,"my",1,"field",2,"a",D("b-c",i))); Idx(e,"c",nm); });
  Run(dir,ver,"casefields",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"Name",i,"name","x"+i)); });
  Run(dir,ver,"caseid",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"_ID","x"+i%3)); });
  Run(dir,ver,"caseidnull",e=>{ for(int i=0;i<5;i++) e.Insert("c",D("_id",i,"_ID",BsonValue.Null)); });
  Run(dir,ver,"deep",e=>{ foreach(var depth in new[]{50,200,255,256,300,900}){ BsonValue v=1; for(int i=0;i<depth;i++) v=i%2==0?D("x",v):A(v); e.Insert("c",D("_id",depth,"v",v)); } });
  Run(dir,ver,"deep250",e=>{ foreach(var depth in new[]{50,200,250}){ BsonValue v=1; for(int i=0;i<depth;i++) v=i%2==0?D("x",v):A(v); e.Insert("c",D("_id",depth,"v",v)); } });
  Run(dir,ver,"manycols",e=>{ for(int i=0;i<250;i++) T("c"+i,()=>e.Insert("c"+i,D("_id",i,"v",i))); });
  Run(dir,ver,"longcols",e=>{ for(int i=0;i<90;i++) T("c"+i,()=>e.Insert(new string('q',26)+i,D("_id",i,"v",i))); });
  Run(dir,ver,"unicols",e=>{ for(int i=0;i<33;i++) T("c"+i,()=>e.Insert(new string('語',27)+i,D("_id",i,"v",i))); });
  Run(dir,ver,"files",e=>{ var s=new LiteStorage(e); var r=new Random(1); for(int i=0;i<4;i++){ var b=new byte[i*400000]; r.NextBytes(b); s.Upload("a/b$"+i+".x","näme"+i,new MemoryStream(b)); s.SetMetadata("a/b$"+i+".x",D("k",i)); } s.Upload(new string('i',480),"n",new MemoryStream(new byte[100])); s.Delete("a/b$1.x"); s=null; GC.Collect(); GC.WaitForPendingFinalizers(); Idx(e,"_files","filename"); Idx(e,"_chunks","len"); });
  Run(dir,ver,"docboundary",e=>{ for(int i=1;i<4200;i+=1) { if(i>30&&i<3980&&i%50!=0) continue; e.Insert("c",D("_id",i,"b",new byte[i])); } for(int k=2;k<5;k++) for(int j=-40;j<5;j++) if(k*1000+j>0) e.Insert("x",D("_id",k*1000+j,"b",new byte[4071*k+j-0])); });
  Run(dir,ver,"empty",e=>{ e.Insert("c",D("_id",1)); e.Delete("c",1); e.Insert("d",D("_id",1)); e.DropCollection("d"); e.UserVersion=65535; });
  Run(dir,ver,"dropidxreuse",e=>{ for(int k=0;k<6;k++){ for(int i=0;i<300;i++) e.Insert("c",D("_id",k*1000+i,"a",i,"s",new string('z',i))); Idx(e,"c","a"); Idx(e,"c","s"); e.DropIndex("c","a"); Idx(e,"q"+k,"zz"); e.DropIndex("q"+k,"zz"); e.DropIndex("c","s"); } });
  Run(dir,ver,"idxid",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",D("x",i),"a",i)); Idx(e,"c","_id.x",true); });
  Run(dir,ver,"bignumids",e=>{ foreach(var v in new BsonValue[]{1e300,-1e300,decimal.MaxValue,double.PositiveInfinity,1,2L,3.0}) T("ins",()=>e.Insert("c",D("_id",v,"v",v))); });
  Run(dir,ver,"nan",e=>{ e.Insert("c",D("_id",double.NaN,"v",1)); e.Insert("c",D("_id",1.5,"v",2)); });
  Run(dir,ver,"badfieldnames",e=>{ e.Insert("c",D("_id",1,"with space",1,"$x",2,"a.b",3,"é-ü",4,"",5)); e.Insert("c",D("_id",2,new string('n',199),1)); e.Insert("c",D("_id",3,"d",D("$date",1,"$numberLong","5"))); });
  Run(dir,ver,"zeach",e=>{ int n=0; foreach(var v in AllVals()) {var c="k"+n++; T("ins",()=>{ e.Insert(c,D("_id",v,"v",v)); e.Insert(c,D("_id",new Guid(n,1,1,new byte[8]),"v",v)); }); Idx(e,c,"v"); T("del",()=>e.Delete(c,new Guid(n,1,1,new byte[8]))); } });
  foreach(var step in new[]{10,1}) Run(dir,ver,"zdst"+step,e=>{ var t0=new DateTime(2016,11,6,7,0,0,DateTimeKind.Utc); for(int i=0;i<300/step;i++) e.Insert("log",D("_id",t0.AddMinutes(i*step),"n",i)); });
  Run(dir,ver,"zdstdel",e=>{ var t0=new DateTime(2016,11,6,7,0,0,DateTimeKind.Utc); for(int i=0;i<30;i++) e.Insert("log",D("_id",t0.AddMinutes(i*10),"n",i)); });
  Run(dir,ver,"zunihyphen",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"user-mail","u"+i)); Idx(e,"c","user-mail",true); });
  Run(dir,ver,"zidcase2",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"_Id","ext"+i,"v",i)); });
  Run(dir,ver,"zdollar",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"a$b",i)); Idx(e,"c","a$b"); });
  Run(dir,ver,"zmailtwo",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"user-mail","u"+i,"user_mail",i)); Idx(e,"c","user-mail"); Idx(e,"c","user_mail"); });
  Run(dir,ver,"zunicase",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"x",i)); });
  Run(dir,ver,"zlongname",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"CustomerInformation",D("Address",D("StreetName","n"+i,"StreetNumber",i)))); Idx(e,"c","CustomerInformation.Address.StreetName"); Idx(e,"c","CustomerInformation.Address.StreetNumber"); });
#if V4
  Run(dir,ver,"zlpad",e=>{ for(int i=0;i<20;i++) e.Insert("c",D("_id",i,"no",i,"y2018",i)); Idx(e,"c","code",false,"LPAD(STRING($.no),8,'0')+'-2018'"); });
#endif
#if V4
  var exs=new[]{"$.a","UPPER($.s)","LOWER($.s)","COUNT($.arr)","MIN($.arr[*])","MAX($.arr[*])","FIRST($.arr[*])","LAST($.arr[*])","AVG($.arr[*])","SUM($.arr[*])","ALL($.arr[*])","JOIN($.arr[*])","JOIN($.arr[*],'-')","JSON($.d)","EXTEND($.d,{z:1})","ITEMS($.arr)","INT32($.a)","INT64($.a)","DOUBLE($.a)","DECIMAL($.a)","STRING($.a)","ARRAY($.arr[*])","OBJECTID($.o)","GUID($.g)","DATETIME($.s)","DATE($.dt)","INT($.a)","LONG($.a)","IS_NULL($.a)","IS_INT32($.a)","IS_INT($.a)","IS_LONG($.a)","IS_BOOL($.a)","IS_DATE($.dt)","IS_MINVALUE($.a)","YEAR($.dt)","MONTH($.dt)","DAY($.dt)","HOUR($.dt)","MINUTE($.dt)","SECOND($.dt)","DATEADD('year',1,$.dt)","DATEADD('y',1,$.dt)","DATEDIFF('day',$.dt,$.dt)","KEYS($.d)","IIF($.a>5,'x','y')","LENGTH($.s)","SUBSTRING($.s,1)","SUBSTRING($.s,1,1)","LPAD($.s,10,'0')","RPAD($.s,10,' ')","LPAD(STRING($.a),2020,'0')","FORMAT($.a,'00')","$.a+1","$.a-1","$.a*2","$.a/2","$.a%3","$.arr[0]","$.arr[-1]","$.arr[*]","$.arr[@>1]","$.arr[@>1 && @<4]","$.d.k","$.docs[*].k","$.docs[@.k>1].k","$.docs[0].k","{x:$.a,y:$.s}","[$.a,$.s]","$.my-field","$.$x","$.s+'='+$.s","($.a+1)*2","$","$.d.*","$.A","$.arr[*]+1","'const'+$.s","$.a = 5","$.a>5 || $.a<2","$.s + ' SPLIT (x'","$.s+'''x'","-1+$.a","$.a+.5","$.d.like","$.order","$.docs[*].arr[*]","COUNT($.docs[*].arr[*])","STRING($.dt)","JSON($)"};
  int xi=0; foreach(var ex in exs){ var ix=xi++; Run(dir,ver,"ex"+ix.ToString("00"),e=>{ for(int i=0;i<12;i++) e.Insert("c",D("_id",i,"a",i,"s","Str"+i,"arr",A(i,i+1,i+2),"d",D("k",i,"like","l"+i),"docs",A(D("k",i,"arr",A(1,i)),D("k",i+1)),"o",ObjectId.NewObjectId(),"g",Guid.NewGuid(),"dt",new DateTime(2000+i,1+i,1+i,i,i,i,DateTimeKind.Utc),"my-field",i,"my",9,"field",3,"$x",i,"order",i)); try{ e.EnsureIndex("c","xx",ex,false);}catch(Exception x){Console.WriteLine("  noidx "+ix+" "+ex+": "+x.Message.Split('\n')[0]);}
    var vals=e.FindIndex("c",Query.All("xx")).Select(Canon.S).ToList(); File.WriteAllLines(Path.Combine(dir,ver+"-ex"+ix.ToString("00")+".keys"),vals); }); }
#endif
 }}
#if V4
static class X{ public static IEnumerable<BsonValue> FindIndex(this LiteEngine e,string c,Query q)=> ((IEnumerable<BsonValue>)null) ?? e.Find(c,q).SelectMany(d=>new BsonExpression(e.GetIndexes(c).First(i=>i.Field=="xx").Expression).Execute(d,true)); }
#endif
