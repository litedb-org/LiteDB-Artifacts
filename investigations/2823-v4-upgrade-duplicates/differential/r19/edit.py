p='/tmp/v4x/r19/fz/P.cs'; s=open(p).read()
def rep(a,b,c=1):
    global s
    assert s.count(a)>=1,(a,s.count(a)); s=s.replace(a,b)
rep('/tmp/v4x/r18/src','/tmp/v4x/r19/src')
rep('bool X=profile.EndsWith("X");','bool N=Environment.GetEnvironmentVariable("MODE")=="N"; bool X=profile.EndsWith("X");')
# builder: more extend docs, dates, repeated keys
rep('int q=X?r.Next(3):0; for(int i=1;i<=n;i++) l.Add(','int q=X?r.Next(3):0; if(N){ n=r.Next(2,12); if(r.Next(2)==0) s1=5000; } bool date=N&&cn!="_chunks"&&r.Next(5)==0; bool rk=N&&r.Next(3)==0; if(date){ long tk=0; var es=new List<V7Builder.Entry>(); for(int i=1;i<=n;i++){ tk+=r.Next(4)==0?0:r.Next(3)==0?9000:3000+r.Next(9000); var t=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc).Ticks+tk; var ms=new DateTime(t-t%10000,DateTimeKind.Utc); if(r.Next(4)==0&&t%10000>=5000) ms=ms.AddMilliseconds(1); es.Add(new V7Builder.Entry{Key=ms,DateTicks=t,Document=BsonSerializer.Serialize(new BsonDocument{["_id"]=ms,["src"]=cn+"/"+i,["data"]=new byte[r.Next(2)==0?s1:s2]})}); } bl.Add(cn,es.ToArray()); kind="builderdate"; continue; } int kk=0; for(int i=1;i<=n;i++) l.Add(rk&&!str&&q!=1&&cn!="_chunks"?new BsonDocument{["_id"]=r.Next(2)==0&&kk>0?kk:kk=i,["src"]=cn+"/"+i,["data"]=new byte[r.Next(2)==0?s1:s2]}:')
# extra mutations
rep('int w=r.Next(20);','int w=N&&r.Next(3)>0?20+r.Next(8):r.Next(20);')
rep('   case 19: if(sec','''   case 20: case 21: case 22:{ var x=img.Blocks.Where(z=>z.Chain.Count>0).ToList(); if(x.Count==0)break; var z=x[r.Next(x.Count)]; var y=x[r.Next(x.Count)]; uint v=r.Next(3)==0?0xFFFFFFu:r.Next(4)==0?(uint)r.Next(pages):y.Chain[0]; U32(z.Off+2,v); log.Add($"extend {z.Src}>{(v==y.Chain[0]?y.Src:v)}");
     if(r.Next(2)==0){ var mine=prim.Where(q=>q.Block==z).ToList(); var to=same.Where(q=>q.Block.Col==z.Col).ToList(); if(mine.Count>0){ var g=prim.Where(q=>q.Block.Col==z.Col).ToList(); var h=r.Next(2)==0?y:g[r.Next(g.Count)].Block; U32(mine[0].Link,h.Page);U16(mine[0].Link+4,h.Idx);log.Add($"link {z.Src}>{h.Src}"); } } break;}
   case 23:{ var y=img.Blocks[r.Next(img.Blocks.Count)]; int pr=r.Next(1,4); foreach(var g in prim.Where(q=>q.KeyLen==(img.IdOff(y)<0?-1:img.IdLen(y))&&q.Block.Col!=y.Col&&r.Next(4)<pr)){ if(r.Next(3)>0&&!clean.AsSpan(g.Off+19,g.KeyLen).SequenceEqual(clean.AsSpan(img.IdOff(y),g.KeyLen))) continue; U32(g.Link,y.Page);U16(g.Link+4,y.Idx);log.Add($"link {g.Block.Src}>>{y.Src}"); } break;}
   case 24:{ var cols=img.Blocks.Select(q=>q.Col).Distinct().ToList(); if(cols.Count<2)break; var c0=cols[r.Next(cols.Count)]; foreach(var g in prim.Where(q=>q.Block.Col!=c0)){ var y=prim.FirstOrDefault(q=>q.Block.Col==c0&&q.KeyLen==g.KeyLen&&clean.AsSpan(q.Off+19,q.KeyLen).SequenceEqual(clean.AsSpan(g.Off+19,g.KeyLen))); if(y==null)continue; U32(g.Link,y.Block.Page);U16(g.Link+4,y.Block.Idx);} log.Add("all>>"+c0); break;}
   case 25:{ int p=(int)img.ColPages[r.Next(img.ColPages.Count)]; if(r.Next(2)==0) Array.Clear(b,p*4096,4096); else b[p*4096+4]=(byte)new[]{0,1,3,9}[r.Next(4)]; log.Add($"lost collection page {p}"); break;}
   case 26:{ int o=any.Link+16; U16(o,77); log.Add($"index damage {any.Page}:{any.Idx}"); break;}
   case 27:{ var x=img.Blocks.Where(z=>z.Chain.Count>0).ToList(); if(x.Count<2)break; var y=x[r.Next(x.Count)]; foreach(var z in x.Where(q=>r.Next(3)==0)) U32(z.Off+2,y.Chain[0]); log.Add("many extend>"+y.Src); break;}
   case 19: if(sec''')
rep('if(l.Count>1) v+="TWICE ";','if(l.Count>1) v+="TWICE "; if(l.GroupBy(x=>x.Split(\':\')[0]).Any(g=>g.Count()>1)) v+="SAMECOL ";')
# dates: no id copy
rep('if(b[o+1]!=\'_\'||b[o+2]!=\'i\') return -1;','if(o+13>b.Length||b[o+1]!=\'_\'||b[o+2]!=\'i\'||b[o]==9) return -1;')
rep('Console.WriteLine(System','if(Environment.GetEnvironmentVariable("ORD")=="1") idx+="|"+string.Join(",",order); Console.WriteLine(System')
rep('foreach(var d in rd.GetDocuments(c)){','foreach(var d in rd.GetDocuments(c)){ order.Add(d["src"].IsString?d["src"].AsString:"?");')
rep('var idx="";','var idx=""; var order=new List<string>();')
open(p,'w').write(s)
