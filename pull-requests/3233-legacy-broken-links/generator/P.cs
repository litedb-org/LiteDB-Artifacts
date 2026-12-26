using System; using System.IO; using System.Linq; using System.Collections.Generic; using LiteDB;
// writes <out>/<ver>_<n>.db (final), .old (earlier snapshot), .truth
class P { static void Main(string[] a){ var dir=a[0]; var ver=a[1]; int N=int.Parse(a[2]);
 for(int n=0;n<N;n++){ var r=new Random(n*7+3); var f=Path.Combine(dir,ver+"_"+n+".db"); File.Delete(f);
  var truth=new List<string>(); 
  int nc=2+n%4; var maxs=new[]{200,1500,9000,30000}[n%4]; var cnt=new[]{40,25,12,70}[(n/2)%4];
  if(maxs==30000)cnt=Math.Min(cnt,14);
  BsonValue Key(int c,int i){ switch((c+n)%7){ case 0: return i; case 1: return i; // equal ids
     case 2: return "k"+(i*37%101).ToString("d3")+new string('x',i%5*7); case 3: return new Guid(i,(short)c,0,new byte[8]); case 4: return new ObjectId(new byte[]{0,0,0,(byte)c,1,2,3,4,5,6,(byte)(i>>8),(byte)i});
     case 5: return i%5==0?(BsonValue)(i+0.5):i%5==1?(long)i*3000000000L:i%5==2?new DateTime(2001,1,1,0,0,0,DateTimeKind.Utc).AddDays(i):i%5==3?(BsonValue)("s"+i):i;
     default: return i%3==0?new BsonDocument{["a"]=i,["b"]="z"}:i%3==1?(BsonValue)("q"+i):i; } }
  BsonDocument Doc(int c,int i,int v){ var d=new BsonDocument(); if(i%2==0||n%3==0)d["_id"]=Key(c,i); d["own"]="c"+c+"/"+i; d["v"]=v; d["n"]=i%7; d["name"]="nm"+(i*13%17)+(c); var len=r.Next(3)==0?r.Next(maxs+1):r.Next(Math.Min(maxs,400)); var b=new byte[len]; r.NextBytes(b); if(r.Next(2)==0) d["t"]=Convert.ToBase64String(b,0,len*3/4); else d["data"]=b; d["tags"]=new BsonArray(new BsonValue[]{i%3,"t"+i%4}); if(!d.ContainsKey("_id")) d["_id"]=Key(c,i); return d; }
  void Snap(LiteDatabase db,string s){}
  using(var db=new LiteDatabase(f)){ 
   for(int c=0;c<nc;c++){ var col=db.GetCollection("c"+c); if((c+n)%2==0||n%5==0){ col.EnsureIndex("n",false);} if((c+n)%3==0) col.EnsureIndex("own",true); if((c+n)%4==1) col.EnsureIndex("name",false);}
   var ids=Enumerable.Range(0,nc*cnt).OrderBy(x=>n%2==0?x:r.Next()).ToList();
   foreach(var x in ids) db.GetCollection("c"+x%nc).Insert(Doc(x%nc,x/nc+1,0)); }
  File.Copy(f,f+".old",true);
  using(var db=new LiteDatabase(f)){ 
   if(n%3!=0) for(int c=0;c<nc;c++){ var col=db.GetCollection("c"+c); for(int i=1;i<=cnt;i++){ var q=r.Next(10); if(q<2) col.Delete(Key(c,i)); else if(q<5) col.Update(Doc(c,i,1)); } if(n%6!=1) for(int i=cnt+1;i<cnt+cnt/4;i++) col.Insert(Doc(c,i,2)); }
   foreach(var name in db.GetCollectionNames()) foreach(var d in db.GetCollection(name).FindAll()) truth.Add(name+"\t"+Convert.ToBase64String(BsonSerializer.Serialize(d)));
   foreach(var name in db.GetCollectionNames()) foreach(var ix in db.GetCollection(name).GetIndexes()) truth.Add("#"+name+"\t"+ix.Field);
  }
  File.WriteAllLines(f+".truth",truth); File.Delete(f+"-journal");
  Console.WriteLine($"{f} {new FileInfo(f).Length/4096} pages {truth.Count}");
 }}}
