using LiteDB;
// gen outbase kind ; kinds: twin (two collections same ids/sizes), date (_id dates across DST), 
var o=args[0]; var kind=args[1]; var f=o+"-w.db"; foreach(var x in new[]{f,o+"-w-log.db"}) File.Delete(x);
var r=new Random(5); byte[] B(int n){var b=new byte[n]; r.NextBytes(b); return b;}
var db=new LiteDatabase(f); db.CheckpointSize=0;
var t0=new DateTime(2023,10,28,20,0,0,DateTimeKind.Utc);
BsonValue Id(int i)=> kind.StartsWith("date")? new BsonValue(t0.AddMinutes(10*i)) : kind=="ddoc"? new BsonDocument{["d"]=t0.AddMinutes(10*i),["x"]=new BsonArray{t0.AddMinutes(-i)}} : new BsonValue(i);
int Sz(int i)=> kind=="twin1"? 5000 : kind=="samemix"||kind=="datemix"||kind=="twinmix"||kind=="ddoc"? (i%4==0?9000+i*100:300) : 700;
// local zone repeats an hour: ids in it collide in a released engine's index only by EnsureIndex
int seed=int.Parse(args[2]); r=new Random(seed); string[] cs={"a","b"}; int size=new[]{40,300,700,1500}[r.Next(4)]; int na=5+r.Next(60), nb=1+r.Next(60), sh=r.Next(3)==0?r.Next(20):0; bool big=r.Next(3)==0;
BsonDocument D(string c,int i,int v)=>new BsonDocument{["_id"]=i,["c"]=c,["v"]=v,["d"]=new string((char)(65+v%26),big&&i%5==0?9000+i*40:size)};
int nx=na,ny=nb+sh; var v0=1;
db.GetCollection("a").Insert(Enumerable.Range(1,na).Select(i=>D("a",i,1))); db.GetCollection("b").Insert(Enumerable.Range(1+sh,nb).Select(i=>D("b",i,1)));
db.GetCollection("a").EnsureIndex("v","$.v",false); db.Checkpoint();
int nt=3+r.Next(25);
for(int t=0;t<nt;t++){ v0++; var c=cs[r.Next(2)]; var q=db.GetCollection(c); var ids=q.FindAll().Select(x=>x["_id"].AsInt32).ToList(); switch(r.Next(9)){
 case 0: q.Insert(Enumerable.Range(1,1+r.Next(8)).Select(_=>D(c,c=="a"?++nx:++ny,v0)).ToList()); break;
 case 1: { int k=r.Next(ids.Count+1); foreach(var i in ids.Skip(r.Next(ids.Count+1)).Take(k)) q.Update(D(c,i,v0)); break; }
 case 2: if(ids.Count>3) q.Delete(ids[r.Next(ids.Count)]); break;
 case 4: q.DeleteAll(); break;
 case 5: { var z=ids.Skip(r.Next(ids.Count+1)).Take(1+r.Next(10)).ToList(); foreach(var i in z) q.Delete(i); foreach(var i in z.OrderBy(_=>r.Next())) q.Insert(D(c,i,v0)); break; }
 case 6: { var z=Enumerable.Range(1,1+r.Next(8)).Select(_=>D(c,c=="a"?++nx:++ny,v0)).ToList(); q.Insert(z); foreach(var i in z.Take(r.Next(z.Count+1))) q.Delete(i["_id"]); break; }
 default: if(ids.Count>0) q.Update(ids.Take(1+r.Next(ids.Count)).Select(i=>D(c,i,v0)).ToList()); break; } }
void Cp(string a,string b){using var i=new FileStream(a,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);using var u=File.Create(b);i.CopyTo(u);}
Cp(f,o+kind+".db"); Cp(o+"-w-log.db",o+kind+"-log.db"); Environment.Exit(0);
