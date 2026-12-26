using LiteDB;using System;using System.IO;using System.Linq;
foreach(var only in new[]{false,true})foreach(var last in new BsonValue[]{5,5.5,1e300,long.MaxValue,decimal.MaxValue,"x",(1L<<32)+1}){
var f=args[0];foreach(var x in Directory.GetFiles(Path.GetDirectoryName(f),Path.GetFileNameWithoutExtension(f)+"*"))File.Delete(x);
using(var db=new LiteDatabase(f)){var c=db.GetCollection("d");for(int i=0;i<200;i++)c.Insert(new BsonDocument{["_id"]=i,["t"]=new string('q',300)});var r=db.GetCollection("_rebuild_errors");for(int i=1;i<5&&!only;i++)r.Insert(new BsonDocument{["_id"]=i});r.Upsert(new BsonDocument{["_id"]=last,["m"]="own"});db.Checkpoint();}
// break one document page of d: a page type that is unknown
var b=File.ReadAllBytes(f);int n=0;for(int p=1;p<b.Length/8192;p++)if(b[p*8192+4]==4&&b.Skip(p*8192+100).Take(8000).Count(x=>x=='q')>3000&&n++==1){for(int k=200;k<900;k++)b[p*8192+k]=0xEE;}
File.WriteAllBytes(f,b);
try{using(var db=new LiteDatabase(f)){db.Rebuild();var e=db.GetCollection("_rebuild_errors");Console.WriteLine($"{(only?"only ":"1-4 and ")}{last}: ok rows {e.Count()} docs {db.GetCollection("d").Count()}");}}catch(Exception x){Console.WriteLine($"{(only?"only ":"1-4 and ")}{last}: FAIL {x.GetType().Name} {x.Message}");}}
