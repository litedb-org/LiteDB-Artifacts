using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using System.Security.Cryptography;using LiteDB;
static class Dump{
 public static void Canon(StringBuilder s,BsonValue v){
  s.Append((int)0).Append(v.Type.ToString()).Append(':');
  switch(v.Type){
   case BsonType.Document: s.Append('{');foreach(KeyValuePair<string,BsonValue> k in v.AsDocument.OrderBy(x=>x.Key,StringComparer.Ordinal)){s.Append(k.Key).Append('=');Canon(s,k.Value);s.Append(';');}s.Append('}');break;
   case BsonType.Array: s.Append('[');foreach(var x in v.AsArray.ToArray()){Canon(s,x);s.Append(',');}s.Append(']');break;
   case BsonType.Binary: s.Append(Convert.ToBase64String(v.AsBinary));break;
   case BsonType.DateTime: s.Append(v.AsDateTime.ToUniversalTime().Ticks);break;
   case BsonType.Double: s.Append(BitConverter.DoubleToInt64Bits(v.AsDouble));break;
   case BsonType.Decimal: s.Append(string.Join(",",decimal.GetBits(v.AsDecimal)));break;
   case BsonType.Null: case BsonType.MinValue: case BsonType.MaxValue: break;
   default: s.Append(Convert.ToString(v.RawValue,System.Globalization.CultureInfo.InvariantCulture));break;}
 }
 public static string C(BsonValue v){var s=new StringBuilder();Canon(s,v);return s.ToString();}
 public static string H(string s){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").Substring(0,20);}
 public static List<string> All(LiteDatabase db,bool v4){
  var l=new List<string>();
  foreach(var c in db.GetCollectionNames().OrderBy(x=>x,StringComparer.Ordinal)){ if(c=="_rebuild_errors"&&false)continue;
   foreach(var d in db.GetCollection(c).FindAll()){
    if(v4&&c=="_chunks"){var p=d["_id"].AsString.Split('\\');d["_id"]=new BsonDocument{["f"]=p[0],["n"]=int.Parse(p[1])};}
    var id=C(d["_id"]);l.Add("D\t"+c+"\t"+(id.Length>80?H(id):id)+"\t"+H(C(d)));}
  }
  l.Sort(StringComparer.Ordinal);return l;}
 public static List<string> Files(IEnumerable<string> ids,Func<string,Stream> open){var l=new List<string>();foreach(var i in ids)using(var st=open(i))using(var m=new MemoryStream()){st.CopyTo(m);using(var h=SHA256.Create())l.Add("F\t"+i+"\t"+m.Length+"\t"+BitConverter.ToString(h.ComputeHash(m.ToArray())).Replace("-",""));}l.Sort(StringComparer.Ordinal);return l;}
}
