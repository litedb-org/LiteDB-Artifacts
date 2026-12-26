using LiteDB; using System; using System.Linq; using System.Text;
static class Canon { public static string S(BsonValue v){ switch(v.Type){
 case BsonType.Document: return "{"+string.Join(",",v.AsDocument.Keys.OrderBy(x=>x,StringComparer.Ordinal).Select(k=>k+":"+S(v.AsDocument[k])))+"}";
 case BsonType.Array: return "["+string.Join(",",v.AsArray.Select(S))+"]";
 case BsonType.DateTime: return "D("+v.AsDateTime.ToUniversalTime().Ticks/10000+")";
 case BsonType.Binary: return "B"+v.AsBinary.Length+":"+Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(v.AsBinary)).Substring(0,12);
 case BsonType.String: return v.AsString.Length>60?"S"+v.AsString.Length+":"+Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(v.AsString))).Substring(0,12):"\""+v.AsString.Replace("\n","\\n").Replace("\0","\\0")+"\"";
 case BsonType.Double: return "d"+BitConverter.DoubleToInt64Bits(v.AsDouble).ToString("x")+"="+v.AsDouble.ToString("R");
 case BsonType.Decimal: return "m"+v.AsDecimal; case BsonType.Int64: return "L"+v.AsInt64; case BsonType.Int32: return ""+v.AsInt32;
 case BsonType.Guid: return "g"+v.AsGuid; case BsonType.ObjectId: return "o"+v.AsObjectId; case BsonType.Boolean: return ""+v.AsBoolean; default: return v.Type.ToString(); } } }
