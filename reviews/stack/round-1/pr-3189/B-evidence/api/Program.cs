using System.Reflection;
using System.Runtime.Loader;
var ctx = new AssemblyLoadContext("api", true);
var asm = ctx.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var lines = new List<string>();
foreach(var t in asm.GetExportedTypes()) {
 lines.Add("TYPE " + t.FullName + " base=" + t.BaseType);
 foreach(var m in t.GetMembers(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly)) {
  bool vis = m switch {MethodBase mb => mb.IsPublic||mb.IsFamily||mb.IsFamilyOrAssembly, FieldInfo f => f.IsPublic||f.IsFamily||f.IsFamilyOrAssembly, PropertyInfo p => p.GetAccessors(true).Any(a=>a.IsPublic||a.IsFamily||a.IsFamilyOrAssembly), _=>false};
  if(!vis)continue;
  var details=m switch {MethodBase mb => " params=" + string.Join(";", mb.GetParameters().Select(p=>$"{p.Name}:{p.ParameterType}:optional={p.IsOptional}:default={p.DefaultValue}"))+" virtual="+mb.IsVirtual+" abstract="+mb.IsAbstract, FieldInfo f when f.IsLiteral => "="+f.GetRawConstantValue(), _=>""};
  lines.Add(t.FullName + " | " + m.MemberType+" "+m+details);
 }
}
foreach(var l in lines.OrderBy(l=>l,StringComparer.Ordinal)) Console.WriteLine(l);
