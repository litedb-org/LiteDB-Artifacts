using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using LiteDB;
System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture;
var dir=args[1];Directory.CreateDirectory(dir);
if(args[0]=="rand"){int from=int.Parse(args[2]),to=int.Parse(args[3]);for(int s=from;s<to;s++)Rand(dir,s);}
else if(args[0]=="dump"){Dump(args[2],args.Length>3?args[3]:null);}
else Special(dir);
static string Conn(string f,string p)=>$"filename={f};journal=false"+(p==null?"":$";password={p}");
static void Dump(string f,string p){
  var c=f+".v4copy";File.Copy(f,c,true);
  using var w=new StreamWriter(f+".txt");
  try{using var db=new LiteDatabase(Conn(c,p));
   foreach(var n in db.GetCollectionNames().ToList()){w.WriteLine("C "+n);
     try{foreach(var d in db.GetCollection(n).FindAll())w.WriteLine("D "+Convert.ToBase64String(BsonSerializer.Serialize(d)));}catch(Exception e){w.WriteLine("E "+e.GetType().Name);}}
  }catch(Exception e){w.WriteLine("X "+e.GetType().Name+" "+e.Message.Split('\n')[0]);}
  try{File.Delete(c);}catch{}
}
static BsonValue Val(Random r,int depth=0){switch(r.Next(22)){
 case 0:return BsonValue.Null;case 1:return r.Next(5);case 2:return (long)r.Next(5)+(r.Next(4)==0?long.MaxValue-10:0);case 3:return r.Next(5)/2.0;
 case 4:return r.Next(8)==0?(BsonValue)(r.Next(2)==0?1e300:double.NaN):0.1*r.Next(9);case 5:return (decimal)r.Next(5);case 6:return r.Next(6)==0?BsonValue.MinValue:"q";case 7:return r.Next(6)==0?BsonValue.MaxValue:"Q";
 case 8:return new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).AddHours(r.Next(5));case 9:return r.Next(5)==0?DateTime.MinValue:DateTime.MaxValue;
 case 10:return Guid.NewGuid();case 11:return ObjectId.NewObjectId();case 12:return r.Next(2)==0;case 13:return new byte[r.Next(9)];
 case 14:return depth>3?1:new BsonArray(Enumerable.Range(0,r.Next(4)).Select(_=>Val(r,depth+1)));
 case 15:return depth>3?1:new BsonDocument{["a"]=Val(r,depth+1),["x-y"]=Val(r,depth+1),["City"]="c"+r.Next(9)};
 case 16:return new string("aAbBäÄß"[r.Next(7)],r.Next(200));case 17:return new string('z',r.Next(9000));
 default:return new string(Enumerable.Range(0,r.Next(1,4)).Select(_=>"aAbB1-_"[r.Next(7)]).ToArray());}}
static BsonValue Id(Random r,int k,int n){switch(k){case 0:return n;case 1:return $"id{n:000000}";case 2:return ObjectId.NewObjectId();case 3:return new string(Enumerable.Range(0,3).Select(_=>"aAbBcCäÄ"[r.Next(8)]).ToArray());
 case 4:return new BsonDocument{["k"]="aAbB".Substring(r.Next(4),1)+r.Next(60)};default:{var v=Val(r);return v;}}}
static void Rand(string dir,int s){
 var r=new Random(s);var enc=s%4==0?"pw":null;var f=Path.Combine(dir,$"r{s}.db");File.Delete(f);
 string[] names={"items","my-data","my_data","2019","-files","_rebuild_errors","-rebuild-errors","Üben","a-b","a_b","_chunksx","x-"+new string('я',50)};
 (string,string)[] ix={("a","$.a"),("a-b","$.a-b"),("City","$.a.City"),("tags","$.a[*]"),("up","UPPER($.b)"),("x_y","$.b.x-y"),("xy","$.c"),("2","$.c"),("len","LENGTH($.b)"),("cc","$.a[*].City"),("plus","$.a+$.b"),("arr","$.c[0]"),("cnst","$.b + 'x\\y'"),("filt","$.a[@.x-y>1].a"),("date","YEAR($.a)"),("json","$.a = 1"),("ä","$.b")};
 var patch=new List<(byte[],byte[])>();
 using(var db=new LiteDatabase(Conn(f,enc))){
  foreach(var n in names.OrderBy(_=>r.Next()).Take(r.Next(1,6))){
   var c=db.GetCollection(n);
   foreach(var i in ix.OrderBy(_=>r.Next()).Take(r.Next(0,7)))try{c.EnsureIndex(i.Item1,i.Item2,r.Next(3)==0);}catch(Exception){}
   int k=r.Next(6),cnt=r.Next(4)==0?r.Next(400):r.Next(30);
   for(int j=0;j<cnt;j++){try{c.Insert(new BsonDocument{["_id"]=Id(r,k,j),["a"]=Val(r),["b"]=Val(r),["c"]=Val(r),["a-b"]=Val(r),["s"]=j});}catch(Exception){ if(r.Next(3)==0)break;}}
   if(k==1&&cnt>6&&enc==null)for(int q=0;q<r.Next(4);q++)patch.Add((Encoding.ASCII.GetBytes($"id{r.Next(cnt):000000}"),Encoding.ASCII.GetBytes($"id{r.Next(cnt):000000}")));
   for(int q=0;q<r.Next(5);q++)try{c.Delete(Query.EQ("s",r.Next(1+cnt)));}catch{}
  }
  if(r.Next(3)==0)foreach(var id in new[]{"doc/A.txt","doc/a.txt","b","B","c"}.OrderBy(_=>r.Next()).Take(r.Next(1,6)))try{var b=new byte[r.Next(700000)];r.NextBytes(b);db.FileStorage.Upload(id,"n",new MemoryStream(b));}catch{}
 }
 if(patch.Count>0||s%3==1){var b=File.ReadAllBytes(f);
  foreach(var(x,y)in patch)for(int i=4096;i<b.Length-8;i++)if(b.AsSpan(i,8).SequenceEqual(x))y.CopyTo(b,i);
  if(s%3==1)for(int q=0;q<r.Next(1,12);q++){int pg=r.Next(b.Length/4096);if(s%2==0&&r.Next(2)==0){var cp=Enumerable.Range(1,b.Length/4096-1).Where(z=>b[z*4096+4]==(r.Next(2)==0?2:3)).ToList();if(cp.Count>0)pg=cp[r.Next(cp.Count)];}int at=pg*4096+(r.Next(2)==0?r.Next(120):r.Next(4096));if(at<200&&pg==0)continue;if(r.Next(5)==0)Array.Clear(b,at,Math.Min(r.Next(300),b.Length-at));else b[at]=(byte)r.Next(256);}
  File.WriteAllBytes(f,b);}
 if(!File.Exists(f))return;
 // v4 loops on damage: dump in time limit
 var t=new System.Threading.Thread(()=>Dump(f,enc)){IsBackground=true};t.Start();if(!t.Join(4000))File.WriteAllText(f+".hang","x");
}
static void Special(string dir){
 void mk(int k,Action<LiteDatabase> a,Action<byte[]> post=null){var f=Path.Combine(dir,$"r{9006+12*k}.db");File.Delete(f);
  try{using(var db=new LiteDatabase(Conn(f,null)))a(db);}catch(Exception e){Console.WriteLine($"case {k}: v4 refused {e.Message}");}
  if(post!=null){var b=File.ReadAllBytes(f);post(b);File.WriteAllBytes(f,b);}Dump(f,null);}
 BsonDocument D(BsonValue id)=>new BsonDocument{["_id"]=id,["a"]="x"};
 mk(9,db=>{var c=db.GetCollection("c");c.Insert(new BsonDocument{["_id"]=1});db.GetCollection("other").Insert(new BsonDocument{["_id"]=2});},b=>{for(int p=4096;p<b.Length;p+=4096)if(b[p+4]==2&&b[p+25]==1&&b[p+29]==(byte)99)b[p+25+4+1+8+4+3]=0x7F;});
 mk(1,db=>{db.GetCollection("c").Insert(new BsonDocument{["_id"]=1e300});db.GetCollection("c").Insert(new BsonDocument{["_id"]=double.NaN});});
 if(false)mk(12,db=>{var c=db.GetCollection("c");c.EnsureIndex("n",true);c.EnsureIndex("t","$.t[*]",false);for(int i=0;i<500;i++)foreach(var x in new[]{"k","K"})c.Insert(new BsonDocument{["_id"]=x+i.ToString("000"),["n"]=x+i,["t"]=new BsonArray{x,i},["p"]=new byte[60000]});
  var r=new Random(1);foreach(var id in new[]{"d/x","d/X","D/x","e"}){var b=new byte[3000000+r.Next(3000000)];r.NextBytes(b);db.FileStorage.Upload(id,"n",new MemoryStream(b));}});
}
