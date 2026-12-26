using System; using System.IO; using System.Linq; using LiteDB; using LiteDB.Tests;
namespace LiteDB.Tests { static class V7Image { public const int PageSize=4096,PrevPage=5,NextPage=9,ItemCount=13; public const uint None=uint.MaxValue; } }
static class R {
 public static void Up(string t,byte[] b){ var d=Directory.CreateTempSubdirectory(); var f=d.FullName+"/x.db"; File.WriteAllBytes(f,b); Console.WriteLine("== "+t);
  try{ using var db=new LiteDatabase(new ConnectionString{Filename=f,Upgrade=true}); foreach(var c in db.GetCollectionNames()) if(c!="_rebuild_errors") Console.WriteLine($"  {c}: "+string.Join(",",db.GetCollection(c).FindAll().Select(x=>x["_id"].ToString()+"/"+x["own"].AsInt32))); foreach(var x in db.GetCollection("_rebuild_errors").FindAll()) Console.WriteLine("   | "+x["message"].AsString); }catch(Exception e){ Console.WriteLine("  "+e.GetType().Name+" "+e.Message); } d.Delete(true); }
 static string Try(byte[] b){ var d=Directory.CreateTempSubdirectory(); var f=d.FullName+"/x.db"; File.WriteAllBytes(f,b); try{ using var db=new LiteDatabase(new ConnectionString{Filename=f,Upgrade=true}); var c=db.GetCollection("rows").Count(); return c==3?null:"count "+c; } catch(Exception e){ return e.GetType().Name+" "+e.Message; } finally{ d.Delete(true);} }
 static BsonDocument D(int i,int n)=>new BsonDocument{["_id"]=i,["own"]=i,["data"]=new byte[n]};
 static void Main(){
  foreach(var ix in new[]{"n=$.n","name=$.name","tag=LOWER($.tag)","t=$.t[*]","person=$.person.name","n1=$.n1","m=$.person.n"}){ var b=new V7Builder{SecondIndex=ix}; var docs=Enumerable.Range(1,3).Select(i=>{ var d=D(i,1500); d["n"]=i; d["name"]="a"+i; d["person"]=new BsonDocument{["name"]="x"+i,["n"]=i,["bio"]=new string('b',1200)}; return d; }).ToArray(); b.Add("rows",docs); b.Build(); var pg=b[b.CollectionPage(0)];
    int at=System.Text.Encoding.ASCII.GetString(pg).IndexOf(ix); int n=0; for(int i=0;i<ix.Length*8;i++){ pg[at+i/8]^=(byte)(1<<(i%8)); var t=System.Text.Encoding.Latin1.GetString(pg,at,ix.Length); var e=Try(b.ToArray()); if(e!=null) Console.WriteLine($"FAIL {ix} -> {t}: {e}"); n++; pg[at+i/8]^=(byte)(1<<(i%8)); } Console.WriteLine($"{ix}: {n} bits"); }
  
  { var b=new V7Builder(); var x=b.Add("rows",Enumerable.Range(1,3).Select(i=>D(i,500)).ToArray()); b.Build(); var pg=x[0].Page;
    b.Set(pg,x[1].BlockOffset+6,(ushort)2185); Up("LEN only the length of block 2 is damaged",b.ToArray()); b.Set(pg,13,(ushort)2); Up("LEN and the page counts 2",b.ToArray()); }
  foreach(var tail in new[]{10,200}){ var b=new V7Builder(); var x=b.Add("rows",Enumerable.Range(1,6).Select(i=>D(i,200)).ToArray()); b.Build(); var p=b[x[0].Page];
    // an old sector: random bytes over the header of block 4, and inside of block 5 the start of an old block that ended behind the present end
    new Random(5).NextBytes(p.AsSpan(x[3].BlockOffset,300)); int o=x[4].BlockOffset+30, end=x[5].BlockOffset+8+x[5].Document.Length; int len=end+tail-o-8;
    b.Set(x[0].Page,o,(ushort)4); b.Set(x[0].Page,o+2,uint.MaxValue); b.Set(x[0].Page,o+6,(ushort)len); b.Set(x[0].Page,o+8,(uint)len);
    Up("OLD block that ends "+tail+" bytes behind the content",b.ToArray()); }
  { var b=new V7Builder(); var x=b.Add("rows",Enumerable.Range(1,5).Select(i=>D(i,1500)).ToArray()); b.Add("more",D(100,100)); b.Build();
    // the last data page of "rows" was written over the collection page of "rows", and its own place is lost
    foreach(var cut in new[]{false,true}){ var a=b.ToArray(); var last=x.Max(e=>e.Page); 
      // layout: move the last page of rows to the end of the file
      var z=new byte[a.Length+4096]; a.CopyTo(z,0); int np=a.Length/4096; Array.Copy(a,last*4096,z,np*4096,4096); BitConverter.GetBytes((uint)np).CopyTo(z,np*4096); Array.Clear(z,(int)last*4096+4,4092); BitConverter.GetBytes(uint.MaxValue).CopyTo(z,(int)last*4096+5); BitConverter.GetBytes(uint.MaxValue).CopyTo(z,(int)last*4096+9);
      foreach(var e in x.Where(e=>e.Page==last)) BitConverter.GetBytes((uint)np).CopyTo(z,(int)e.NodePage*4096+e.LinkOffset);
      BitConverter.GetBytes((uint)np).CopyTo(z,59);
      Up("healthy moved",z);
      Array.Copy(z,np*4096,z,2*4096,4096); Console.WriteLine("last page "+np+" holds "+string.Join(",",x.Where(e=>e.Page==last).Select(e=>e.Key.ToString())));
      Up("collection page has the content of the last page, truncated="+cut,cut?z[..^4096]:z); } }
  foreach(var other in new[]{false,true}){
  // A: block 1 (doc 2) is overwritten by an old copy of the page in which number 1 was document 3, and number 2 does not exist
  var b=new V7Builder(); var rows=b.Add("rows",D(1,100),D(2,100),D(3,100),D(4,100)); if(other) b.Add("more",D(100,100),D(101,100)); b.Build();
  var p=b[rows[0].Page]; Array.Copy(p,rows[2].BlockOffset+2,p,rows[1].BlockOffset+2,rows[2].Document.Length+6); // number 1 has document 3
  b.Set(rows[0].Page,rows[2].BlockOffset,(ushort)9); Array.Clear(p,rows[2].BlockOffset+8,60); // the new copy of document 3 is damaged
  Up("A other="+other,b.ToArray());
  // B: numbers only: 1->7 and 2->1
  b=new V7Builder(); rows=b.Add("rows",D(1,100),D(2,100),D(3,100),D(4,100)); if(other) b.Add("more",D(100,100),D(101,100)); b.Build();
  b.Set(rows[1].Page,rows[1].BlockOffset,(ushort)7); b.Set(rows[2].Page,rows[2].BlockOffset,(ushort)1); Up("B other="+other,b.ToArray());
  // C: one entry: the entry of 2 leads to the block of 3, and the block of number 2 is entry 3's, whose own link is lost
  b=new V7Builder(); rows=b.Add("rows",D(1,100),D(2,100),D(3,100),D(4,100)); if(other) b.Add("more",D(100,100),D(101,100)); b.Build();
  b.Set(rows[2].Page,rows[2].BlockOffset,(ushort)1); b.Set(rows[1].Page,rows[1].BlockOffset,(ushort)2); Array.Clear(b[rows[1].Page],rows[1].BlockOffset+8,40); Up("C swapped numbers, doc 2 damaged other="+other,b.ToArray());
  }
 } }
