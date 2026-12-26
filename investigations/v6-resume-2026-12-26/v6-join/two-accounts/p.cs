using LiteDB; using System;
try { var ro=args.Length>2&&args[2]=="ro"; using var db=new LiteDatabase((args[0].StartsWith("shared")?"connection=shared;":"")+(ro?"readonly=true;":"")+"filename="+args[1]);
 if(args[0].Contains("rebuild")) db.Rebuild(); if(!ro){if(args[0]!="setup") db.CheckpointSize=0; db.GetCollection("d").Insert(new BsonDocument{["u"]=1});}
 Console.WriteLine("ok "+db.GetCollection("d").Count()); if(args[0].Contains("crash")) Environment.FailFast("x"); } catch(Exception e){Console.WriteLine("ERR "+e.GetType().Name+" "+e.Message.Split('\n')[0]);}
