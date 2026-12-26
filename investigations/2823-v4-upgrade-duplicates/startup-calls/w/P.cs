using System;using System.IO;using System.Linq;using LiteDB;
var f="/tmp/v2x/r19/o/a.db";File.Delete(f);
using var db=new LiteDatabase($"filename={f};journal=false");
void T(string c,Action<LiteCollection<M>> a){var col=db.GetCollection<M>(c);col.Delete(Query.All());
 // duplicates in unique indexes arise from the case-insensitive collation or v3; use case variants here
 try{a(col);}catch(Exception e){Console.WriteLine($"{c}: v4 {e.Message}");return;}
 for(int i=1;i<6;i++){var m=M.New(i);if(i==2){m.Email=m.Email.ToUpper();m.Mail2=m.Mail2.ToUpper();m.Größe="l";m.Last="L";m.C1="ABC";}
  try{col.Insert(m);}catch(Exception e){Console.WriteLine($"{c}: insert {e.Message}");}}
 foreach(var x in col.GetIndexes().Where(x=>x.Field!="_id"))Console.WriteLine($"{c}: v4 {x.Field} | {x.Expression} u={x.Unique}");}
T("email_u",c=>c.EnsureIndex("Email",true)); T("email_lu",c=>c.EnsureIndex(x=>x.Email,true)); T("mail_named",c=>c.EnsureIndex("mail","$.Email",true));
T("tags_l",c=>c.EnsureIndex(x=>x.Tags)); T("tags_s",c=>c.EnsureIndex("Tags"));T("tags_su",c=>c.EnsureIndex("Tags","$.Tags[*]",true)); T("arr_l",c=>c.EnsureIndex(x=>x.Arr));
T("addr",c=>{c.EnsureIndex(x=>x.Address.City,true);c.EnsureIndex(x=>x.AddressCity,true);}); T("addr2",c=>{c.EnsureIndex("Address.City");c.EnsureIndex("AddressCity");});
T("dash_s",c=>c.EnsureIndex("first-name")); T("dash_l",c=>c.EnsureIndex(x=>x.First,true)); T("dash_dup",c=>c.EnsureIndex(x=>x.Last,true)); T("dash_e",c=>c.EnsureIndex("fn","$.first-name"));
T("two",c=>c.EnsureIndex(x=>x.Two)); T("gr",c=>c.EnsureIndex(x=>x.Größe,true)); T("mass",c=>c.EnsureIndex(x=>x.Maß,true)); T("under",c=>c.EnsureIndex(x=>x.first_name,true)); T("lng",c=>c.EnsureIndex(x=>x.AVeryLongPropertyNameThatIsLongerThan32Chars,true));
T("items",c=>c.EnsureIndex(x=>x.Items[0].Name));T("items2",c=>c.EnsureIndex(x=>x.Items.Select(z=>z.Name))); T("items3",c=>c.EnsureIndex("ItemsName","$.Items[*].Name",true));
T("lower",c=>c.EnsureIndex("C1","LOWER($.C1)")); T("expr",c=>c.EnsureIndex(x=>x.C1,"UPPER($.C1)")); T("id",c=>c.EnsureIndex("Id"));
T("eq",c=>c.EnsureIndex("iseq","$.C1 = 'Abc'")); T("und_e",c=>c.EnsureIndex("mail_idx","$.Email")); T("lastfield",c=>c.EnsureIndex("Last_Name","$.last-name",true));
T("my-data",c=>c.EnsureIndex(x=>x.Email));
