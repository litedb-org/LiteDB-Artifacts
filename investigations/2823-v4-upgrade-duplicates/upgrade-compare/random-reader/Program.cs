using LiteDB; using LiteDB.Engine; using LiteDB.Tests;
int from=int.Parse(args[0]), to=int.Parse(args[1]); int bad=0;
BsonDocument D(BsonValue id,string s,int size)=>new BsonDocument{["_id"]=id,["from"]=s,["data"]=new byte[size]};
for(int seed=from;seed<to;seed++){
 var r=new Random(seed); var b=new V7Builder(); int size=new[]{20,900,3900}[r.Next(3)]; int n=r.Next(3,8);
 var ids=Enumerable.Range(1,n).Select(i=>i>1&&r.Next(5)==0?i-1:i).ToArray();
 var rows=b.Add("rows",ids.Select((x,i)=>D(x,"r"+i,r.Next(4)==0?20:size)).ToArray());
 var all=rows.ToList();
 if(r.Next(2)==0) all.AddRange(b.Add("temp",Enumerable.Range(1,3).Select(x=>D(x+r.Next(3)*10,"t"+x,size)).ToArray()));
 b.Build(); int dm=r.Next(1,5); var log=new List<string>(); int idd=0;
 for(int k=0;k<dm;k++){ var e=rows[r.Next(n)]; int ei=rows.IndexOf(e); int w=r.Next(12);
  if(w<5){ int t=r.Next(n); b.Relink(e,rows[t]); log.Add($"{ei}>{t}"); }
  else if(w==5){ b.Set(e.NodePage,e.LinkOffset+4,(ushort)99); log.Add($"{ei}>x"); }
  else if(w==6){ b.Set(e.NodePage,e.LinkOffset,uint.MaxValue); b.Set(e.NodePage,e.LinkOffset+4,ushort.MaxValue); log.Add($"{ei}>none"); }
  else if(w==7){ var pg=new uint[]{0,1,2,e.NodePage,99999}[r.Next(5)]; b.Set(e.NodePage,e.LinkOffset,pg); log.Add($"{ei}>page{pg}"); }
  else if(w==8){ var v=(uint)r.Next(1,n+2); b.Set(e.Page,e.BlockOffset+17,v); log.Add($"id {ei}={v}"); idd++; }
  else if(w==9){ var v=(uint)r.Next(1,n+2); b.Set(e.NodePage,e.LinkOffset-4,v); log.Add($"key {ei}={v}"); idd++; }
  else if(w==10&&all.Count>n){ b.Relink(e,all[n+r.Next(all.Count-n)]); log.Add($"{ei}>temp"); }
  else { b.Set(e.Page,e.BlockOffset+8,2147483647u); log.Add($"bad {ei}"); } }
 var errs=new List<FileReaderError>(); var docs=new List<(string c,int id,string s)>(); string res;
 try{ using var st=new MemoryStream(b.ToArray()); using var rd=new FileReaderV7(new EngineSettings{DataStream=st},errs); rd.Open();
  foreach(var c in rd.GetCollections()) foreach(var d in rd.GetDocuments(c)) docs.Add((c,d["_id"].AsInt32,d["from"].AsString));
  res=string.Join(" ",docs.Select(x=>$"{x.c[0]}:{x.id}/{x.s}"));
  foreach(var g in docs.GroupBy(x=>x.s)) if(g.Count()>1){bad++;Console.WriteLine($"!! {seed} TWICE {g.Key}");}
  foreach(var e in all){ var name=(rows.Contains(e)?"r"+rows.IndexOf(e):"t"+(all.IndexOf(e)-n+1)); if(!docs.Any(x=>x.s==name)&&!errs.Any(x=>x.Message.Contains(e.Address))){bad++;Console.WriteLine($"!! {seed} SILENT {name}");} }
 }catch(Exception e){ res="EX "+e.Message; bad++; }
 Console.WriteLine($"{seed} [{string.Join(",",ids)}] {size} {string.Join(" ",log)} => {res} || {string.Join(" | ",errs.Select(x=>x.Message))}");
}
Console.WriteLine("bad "+bad);
