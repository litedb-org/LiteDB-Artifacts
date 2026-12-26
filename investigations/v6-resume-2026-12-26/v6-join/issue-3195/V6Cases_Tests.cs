using System; using System.Collections.Generic; using System.Linq; using FluentAssertions; using Xunit; using Xunit.Abstractions;
namespace LiteDB.Tests.Issues { public class V6Cases_Tests {
 readonly ITestOutputHelper _o; public V6Cases_Tests(ITestOutputHelper o){_o=o;}
 static ILiteCollection<BsonDocument> Fill(LiteDatabase db,int n,int pay=0){var c=db.GetCollection("rows");c.EnsureIndex("rank");c.EnsureIndex("u",true);c.Insert(Enumerable.Range(1,n).Select(i=>new BsonDocument{["_id"]=i,["rank"]=i,["u"]=i,["p"]=new string('x',pay)}));return c;}
 [Theory][InlineData(50,false,"direct")][InlineData(500,false,"direct")][InlineData(5000,false,"direct")][InlineData(500,true,"direct")][InlineData(500,false,"shared")][InlineData(500,true,"shared")]
 public void Copy_into_itself(int n,bool trans,string kind){using var f=new TempFile();using var db=new LiteDatabase($"filename={f.Filename};connection={kind}");var c=Fill(db,n);
  c.DropIndex("u"); if(trans)db.BeginTrans(); var made=0;
  c.Insert(c.FindAll().Select(x=>{if(++made>n*3)throw new Exception("endless");return new BsonDocument{["_id"]=x["_id"].AsInt32+100000,["rank"]=x["rank"]};})).Should().Be(n); if(trans)db.Commit(); c.Count().Should().Be(2*n);}
 [Theory][InlineData("u IN [1,2,3,4,5,6,7,8]",8)][InlineData("rank IN [1,2,3,4,5,6,7,8]",8)][InlineData("u != 3",399)]
 public void Drop_index(string q,int expected){using var db=new LiteDatabase(":memory:");var c=Fill(db,400);db.BeginTrans();c.Update(c.FindById(400));var seen=new List<int>();
  foreach(var r in c.Find(q)){seen.Add(r["_id"]);if(seen.Count==2)c.DropIndex(q.Split(' ')[0]).Should().BeTrue();}
  db.Commit();seen.Should().OnlyHaveUniqueItems().And.HaveCount(expected);c.Count().Should().Be(400);}
 [Theory][InlineData("rank > 0")][InlineData("rank != -5")][InlineData("rank < 100000000")]
 public void Move_all(string q){using var db=new LiteDatabase(":memory:");var c=Fill(db,400);db.BeginTrans();c.Update(c.FindById(400));var seen=new List<int>();var w=System.Diagnostics.Stopwatch.StartNew();
  foreach(var r in c.Find(q)){seen.Add(r["_id"]);if(seen.Count<=100)c.UpdateMany("{rank: rank + 1000}","_id > 0").Should().Be(400);seen.Count.Should().BeLessThan(401);}
  db.Commit();_o.WriteLine(w.ElapsedMilliseconds+"ms");seen.Should().Equal(Enumerable.Range(1,400));}
 [Theory][InlineData("delete")][InlineData("update")]
 public void Sorted_key_only(string ch){using var db=new LiteDatabase(":memory:");var c=Fill(db,400);db.BeginTrans();c.Update(c.FindById(400));var seen=new List<int>();
  using(var r=db.Execute("SELECT { rank } FROM rows WHERE rank > 0 ORDER BY rank % 7, rank"))while(r.Read()){var k=r.Current["rank"].AsInt32;seen.Add(k%1000);if(seen.Count==1){if(ch=="delete")c.DeleteMany("rank > 300");else c.UpdateMany("{rank: rank + 7000}","rank > 300");}}
  db.Commit();seen.Should().OnlyHaveUniqueItems().And.HaveCount(ch=="delete"?300:400);}
 [Theory][InlineData(false)][InlineData(true)]
 public void Memory(bool change){using var f=new TempFile();using var db=new LiteDatabase(f.Filename);var c=Fill(db,200000,200);db.BeginTrans();c.Update(c.FindById(1));
  GC.Collect();var b=GC.GetTotalMemory(true);long peak=0;var n=0;foreach(var r in c.FindAll()){n++;if(change&&n==2)c.Update(c.FindById(200000));if(n%40000==0)peak=Math.Max(peak,GC.GetTotalMemory(true)-b);}
  db.Commit();_o.WriteLine($"change={change} n={n} peak MB {peak/1048576.0:F1}");n.Should().Be(200000);}
}}
