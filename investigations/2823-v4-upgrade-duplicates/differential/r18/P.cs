using LiteDB; using LiteDB.Tests; using System.Diagnostics; using System.Text; using System.Text.RegularExpressions; 
int from=int.Parse(args[0]), to=int.Parse(args[1]); var work=args[2]; var profile=args[3]; double budget=double.Parse(args[4]); Directory.CreateDirectory(work); var clock=Stopwatch.StartNew();
string keep=args.Length>5?args[5]:null;
bool NM=Environment.GetEnvironmentVariable("NM")=="1"; bool X=profile.EndsWith("X"); profile=profile.TrimEnd('X'); var realFiles=Directory.GetFiles("/tmp/v4x/r18/src","*.db").OrderBy(x=>x).ToArray();
for(int seed=from;seed<to&&clock.Elapsed.TotalSeconds<budget;seed++){
 var r=new Random(seed); byte[] b; string kind;
 if(!NM&&r.Next(X?6:2)==0){ var f=realFiles[r.Next(realFiles.Length)]; b=File.ReadAllBytes(f); kind=Path.GetFileName(f); }
 else { kind="builder"; var bl=new V7Builder(); bl.IsOrdered=r.Next(2)==0; int[] sizes={10,60,900,3900,9000,25000}; int cc=1+r.Next(3);
  for(int c=0;c<cc;c++){ int n=r.Next(1,9), s1=sizes[r.Next(6)], s2=sizes[r.Next(3)]; bool str=r.Next(3)==0; var l=new List<BsonDocument>(); string cn=X&&c==0&&r.Next(3)==0?"_chunks":NM?new[]{"my-data","my_data","2x"}[c]:"c"+c; int q=X?r.Next(3):0; for(int i=1;i<=n;i++) l.Add(new BsonDocument{["_id"]=cn=="_chunks"?new BsonValue("f\\"+i.ToString("00000")):q==1?new BsonValue((i%2==0?"K":"k")+(i+1)/2):str?new BsonValue("k"+i):new BsonValue(i),["src"]=cn+"/"+i,["data"]=new byte[r.Next(2)==0?s1:s2]}); bl.Add(cn,l.ToArray()); }
  b=bl.Build().ToArray(); }
 var img=new Img(b); 
 var log=new List<string>();
 // duplicates
 bool dups=profile!="nodup"&&r.Next(2)==0;
 if(dups) for(int k=r.Next(1,4);k>0;k--){ var prim=img.Nodes.Where(x=>x.Slot==0&&x.Block!=null&&x.KeyLen>0).ToList(); if(prim.Count<2) break; var a=prim[r.Next(prim.Count)]; var nx=img.Node(a.Next0); if(nx==null||nx.Block==null||nx.KeyLen!=a.KeyLen||nx.KeyLen==0) continue; 
   var ko=a.Off+19; Buffer.BlockCopy(b,ko,b,nx.Off+19,a.KeyLen); int src=img.IdOff(a.Block), dst=img.IdOff(nx.Block); if(src<0||dst<0){ continue; } Buffer.BlockCopy(b,src,b,dst,a.KeyLen); log.Add($"dup {a.Block.Src}={nx.Block.Src}"); }
 img=new Img(b); if(!img.Blocks.Any(x=>x.Col=="my_data")) foreach(var x in img.Blocks) if(x.Col=="my_data_2") x.Col="my_data"; var clean=(byte[])b.Clone(); 
 int dm=profile=="clean"?0:X?r.Next(1,r.Next(4)==0?10:4):r.Next(1,r.Next(3)==0?6:3); int pages=b.Length/4096;
 for(int k=0;k<dm;k++){ var prim=img.Nodes.Where(x=>x.Slot==0&&x.Block!=null).ToList(); var e=prim[r.Next(prim.Count)]; var same=prim.Where(x=>x.Block.Col==e.Block.Col).ToList(); var t=same[r.Next(same.Count)]; var bk=img.Blocks[r.Next(img.Blocks.Count)]; int w=r.Next(20);
  var any=img.Nodes[r.Next(img.Nodes.Count)]; var sec=img.Nodes.Where(x=>x.Slot>0).ToList();
  void U16(int o,int v)=>BitConverter.GetBytes((ushort)v).CopyTo(b,o); void U32(int o,uint v)=>BitConverter.GetBytes(v).CopyTo(b,o);
  switch(w){
   case 0: case 1: U32(e.Link,t.Block.Page);U16(e.Link+4,t.Block.Idx);log.Add($"link {e.Block.Src}>{t.Block.Src}");break;
   case 2: t=prim[r.Next(prim.Count)];U32(e.Link,t.Block.Page);U16(e.Link+4,t.Block.Idx);log.Add($"link {e.Block.Src}>>{t.Block.Src}");break;
   case 3: {uint p=new uint[]{0,1,(uint)r.Next(pages),e.Page,99999,uint.MaxValue}[r.Next(6)];U32(e.Link,p); if(r.Next(2)==0)U16(e.Link+4,r.Next(2)==0?65535:r.Next(9)); log.Add($"link {e.Block.Src}>page{p}");break;}
   case 4: if(e.KeyLen>=4){ if(e.KeyLen==t.KeyLen&&r.Next(2)==0){Buffer.BlockCopy(clean,t.Off+19,b,e.Off+19,e.KeyLen);log.Add($"key {e.Block.Src}=that of {t.Block.Src}");}else{b[e.Off+19+r.Next(e.KeyLen)]=(byte)r.Next(256);log.Add($"key {e.Block.Src} rnd");}}break;
   case 5: case 6: {int o=img.IdOff(bk),s=img.IdOff(t.Block); if(o>=0){ if(s>=0&&r.Next(3)>0&&t.KeyLen==img.IdLen(bk)){Buffer.BlockCopy(clean,s,b,o,t.KeyLen);log.Add($"id {bk.Src}=that of {t.Block.Src}");}else{b[o]=(byte)r.Next(256);log.Add($"id {bk.Src} rnd");}}break;}
   case 7: {int o=img.DocOff(bk); U32(o,new uint[]{0,5,2147483647,(uint)r.Next(70000)}[r.Next(4)]);log.Add($"doclen {bk.Src}");break;}
   case 8: U16(bk.Off+6,r.Next(5000));log.Add($"blocklen {bk.Src}");break;
   case 9: {int p=r.Next(1,pages);b[p*4096+4]=(byte)r.Next(7);log.Add($"type page {p} {clean[p*4096+4]}>{b[p*4096+4]}");break;}
   case 10:{int p=r.Next(1,pages),q=r.Next(1,pages);Buffer.BlockCopy(clean,p*4096,b,q*4096,4096);Buffer.BlockCopy(clean,q*4096,b,p*4096,4096);log.Add($"exchange {p}({clean[p*4096+4]}) {q}({clean[q*4096+4]})");break;}
   case 11: case 12:{int p=r.Next(1,pages);int s=r.Next(8),l=r.Next(1,3);l=Math.Min(l,8-s);Array.Clear(b,p*4096+s*512,l*512);log.Add($"zero page {p}({clean[p*4096+4]}) sector {s}+{l}");break;}
   case 13:{int o=any.Link+6+6*r.Next(2*any.Levels); if(r.Next(2)==0)U32(o,(uint)r.Next(pages)); U16(o+4,r.Next(12));log.Add($"list link node {any.Page}:{any.Idx} slot {any.Slot} at +{o-any.Link}");break;}
   case 14:{ var x=img.Blocks.Where(z=>z.Chain.Count>0).ToList(); if(x.Count==0)break; var z=x[r.Next(x.Count)]; uint v=r.Next(2)==0?(uint)r.Next(pages):x[r.Next(x.Count)].Chain[0]; if(r.Next(2)==0){U32(z.Off+2,v);log.Add($"extend {z.Src}>{v}");}else{int c=r.Next(z.Chain.Count);int o=(int)z.Chain[c]*4096+(r.Next(2)==0?5:9);U32(o,v);log.Add($"chain {z.Src}#{c} {(o&4095)}>{v}");}break;}
   case 15:{int p=r.Next(1,pages),q=r.Next(1,pages);Buffer.BlockCopy(clean,p*4096,b,q*4096,4096);log.Add($"copy {p}({clean[p*4096+4]}) over {q}({clean[q*4096+4]})");break;}
   case 16:{int p=r.Next(pages);int o=p*4096+r.Next(4096);b[o]^=(byte)(1<<r.Next(8));log.Add($"bit page {p}({clean[p*4096+4]}) at {o&4095}");break;}
   case 17:{int p=r.Next(1,pages);int o=p*4096+new[]{0,5,9,13,13,15}[r.Next(6)];U16(o,r.Next(pages+2));log.Add($"header page {p}({clean[p*4096+4]}) at {o&4095}");break;}
   case 18:{int p=(int)img.ColPages[r.Next(img.ColPages.Count)];int o=p*4096+25+r.Next(120);b[o]=(byte)r.Next(256);log.Add($"collection page {p} at {o&4095}");break;}
   case 19: if(sec.Count>0){var x=sec[r.Next(sec.Count)];U32(x.Link,t.Block.Page);U16(x.Link+4,t.Block.Idx);log.Add($"sec link {x.Page}:{x.Idx}>{t.Block.Src}");}break;
  } }
 foreach(var x in Directory.GetFiles(work)) File.Delete(x); var file=work+"/x.db"; File.WriteAllBytes(file,b); if(keep!=null) File.WriteAllBytes(keep,b);
 var found=new Dictionary<string,List<string>>(); var rows=new List<BsonDocument>(); string ex=null; var sw=Stopwatch.StartNew(); var idx="";
 if(profile=="reader"){ var errs=new List<LiteDB.Engine.FileReaderError>(); try{ using var st=new MemoryStream(b); using var rd=new LiteDB.Engine.FileReaderV7(new LiteDB.Engine.EngineSettings{DataStream=st},errs); rd.Open(); foreach(var c in rd.GetCollections().ToList()) { idx+=string.Join(",",rd.GetIndexes(c).Select(i=>i.Collection+"."+i.Name+(i.Unique?"!":"")))+","; foreach(var d in rd.GetDocuments(c)){ var s=d["src"].IsString?d["src"].AsString:"?"; if(!found.TryGetValue(s,out var l)) found[s]=l=new(); l.Add(c+":"+Convert.ToHexString(System.Security.Cryptography.MD5.HashData(BsonSerializer.Serialize(d)))[..8]); } } }catch(Exception e){ex=e.GetType().Name+": "+e.Message;} rows=errs.Select(x=>new BsonDocument{["message"]=x.Message}).ToList(); }
 else try{ using var db=new LiteDatabase($"filename={file};upgrade=true"+(profile=="nodup"?";collation=en-US/None":"")); 
  foreach(var c in db.GetCollectionNames()){ if(c=="_rebuild_errors"){rows=db.GetCollection(c).FindAll().ToList();continue;}
   foreach(var d in db.GetCollection(c).FindAll()){ var s=d["src"].IsString?d["src"].AsString:"?"; if(!found.TryGetValue(s,out var l)) found[s]=l=new(); l.Add(c+":"+Convert.ToHexString(System.Security.Cryptography.MD5.HashData(BsonSerializer.Serialize(d)))[..8]); } }
  idx=string.Join(",",db.GetCollection("$indexes").FindAll().Where(i=>i["name"]!="_id"&&!i["collection"].AsString.StartsWith("_")).Select(i=>i["collection"].AsString+"."+i["name"].AsString+(i["unique"].AsBoolean?"!":"")).OrderBy(x=>x));
  }catch(Exception e){ ex=e.GetType().Name+": "+e.Message; var left=Directory.GetFiles(work); if(left.Length!=1||!File.ReadAllBytes(file).SequenceEqual(b)) ex+=" LEFT "+string.Join(",",left.Select(Path.GetFileName)); }
 var ms=sw.ElapsedMilliseconds; if(ex==null&&profile!="reader"){ var bak=work+"/x-backup.db"; if(!File.Exists(bak)||!File.ReadAllBytes(bak).SequenceEqual(b)) ex="BACKUP CHANGED"; }
 var msgs=rows.Select(x=>x["message"].AsString).ToList(); var all=string.Join("\n",msgs);
 var docRows=new HashSet<string>(); foreach(var x in rows){ var d=x["document"]; if(d.IsDocument&&d["src"].IsString) docRows.Add(d["src"].AsString); else if(d.IsBinary){ try{var q=BsonSerializer.Deserialize(d.AsBinary); if(q["src"].IsString)docRows.Add(q["src"].AsString);}catch{} } }
 var res=new Dictionary<string,string>();
 foreach(var k in img.Blocks){ var want=k.Hash; bool touched=k.Ranges.Any(z=>!clean.AsSpan(z.o,z.l).SequenceEqual(b.AsSpan(z.o,z.l))); found.TryGetValue(k.Src,out var l); string v;
  bool addr=Regex.IsMatch(all,$@"(?<![\d:]){k.Page}:{k.Idx}(?!\d)"); 
  if(l==null) v=docRows.Contains(k.Src)?"REP":addr?"NAMED":(k.Id is string id&&(all.Contains("(_id "+id+")")||all.Contains("_id "+id)))?"ID":all.Contains("page "+k.Page)||k.Chain.Any(c=>Regex.IsMatch(all,$@"\b{c}\b"))?"PAGE":msgs.Any(m=>m.StartsWith("v4 counted")&&m.Contains("`"+k.Col+"`"))?"COUNT":msgs.Count>0?"VAGUE":"SILENT";
  else { v=""; if(l.Count>1) v+="TWICE "; if(l.Any(x=>x.Split(':')[0]!=k.Col)) v+=addr?"MOVEDNAMED ":"MOVED "; if(l.Any(x=>x.Split(':')[1]!=want)) v+="CHANGED "; if(v=="") v="OK"; }
  if(docRows.Contains(k.Src)&&l!=null) v+="+REP"; if(touched) v+="~"; res[k.Src]=v.Trim(); }
 foreach(var s in found.Keys.Where(s=>!res.ContainsKey(s))) res["extra "+s]="EXTRA "+string.Join(",",found[s]);
 Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{seed,kind,dups,log,ex,ms,res,idx,rows=msgs})); }

class Blk{ public uint Page; public int Idx,Off,Len; public string Src,Col,Id,Hash; public List<uint> Chain=new(); public List<(int o,int l)> Ranges=new(); }
class Nd{ public uint Page; public int Idx,Off,KeyLen,Levels,Slot,Link; public Blk Block; public (uint,int) Next0; }
class Img{ byte[] b; public List<Blk> Blocks=new(); public List<Nd> Nodes=new(); public List<uint> ColPages=new(); Dictionary<(uint,int),Nd> nd=new();
 public Nd Node((uint,int) a)=>nd.TryGetValue(a,out var n)?n:null;
 uint U32(int o)=>BitConverter.ToUInt32(b,o); int U16(int o)=>BitConverter.ToUInt16(b,o);
 public int DocOff(Blk k)=>k.Chain.Count>0?(int)k.Chain[0]*4096+25:k.Off+8;
 // _id is the first field in these files
 public int IdOff(Blk k){ int o=DocOff(k)+4; if(b[o+1]!='_'||b[o+2]!='i') return -1; return o+5+(b[o]==2?4:0); }
 public int IdLen(Blk k){ int o=DocOff(k)+4; return b[o]==2?BitConverter.ToInt32(b,o+5)-1:b[o]==0x12?8:4; }
 public Img(byte[] x){ b=x; var by=new Dictionary<(uint,int),Blk>(); 
  for(int p=1;p<b.Length/4096;p++){ int t=b[p*4096+4]; if(t==2)ColPages.Add((uint)p); if(t!=4)continue; int o=p*4096+25; for(int i=U16(p*4096+13);i>0;i--){ var k=new Blk{Page=(uint)p,Idx=U16(o),Off=o,Len=U16(o+6)}; k.Ranges.Add((o,8+k.Len)); var m=new MemoryStream(); if(U32(o+2)!=uint.MaxValue){ for(uint e=U32(o+2);e!=uint.MaxValue;e=U32((int)e*4096+9)){k.Chain.Add(e);k.Ranges.Add(((int)e*4096,4096));m.Write(b,(int)e*4096+25,U16((int)e*4096+13));} } else m.Write(b,o+8,k.Len);
    var d=BsonSerializer.Deserialize(m.ToArray()); k.Src=d["src"].AsString;k.Col=k.Src.Split('/')[0] switch{"my-data"=>"my_data_2","2x"=>"_2x",var z=>z};k.Id=d["_id"].ToString();k.Hash=Convert.ToHexString(System.Security.Cryptography.MD5.HashData(BsonSerializer.Serialize(d)))[..8]; Blocks.Add(k); by[(k.Page,k.Idx)]=k; o+=8+k.Len; } }
  for(int p=1;p<b.Length/4096;p++){ if(b[p*4096+4]!=3)continue; int o=p*4096+25; for(int i=U16(p*4096+13);i>0;i--){ var n=new Nd{Page=(uint)p,Idx=U16(o),Off=o,Levels=b[o+2],Slot=b[o+3],KeyLen=U16(o+16)}; n.Link=o+19+n.KeyLen; by.TryGetValue((U32(n.Link),U16(n.Link+4)),out n.Block); n.Next0=(U32(n.Link+12),U16(n.Link+16)); Nodes.Add(n); nd[(n.Page,n.Idx)]=n; o=n.Link+6+12*n.Levels; } } } }
