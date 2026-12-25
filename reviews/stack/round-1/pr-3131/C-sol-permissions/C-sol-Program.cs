using System.Runtime.Loader;
using System.Reflection;

foreach (var dll in args)
{
    var context = new AssemblyLoadContext(Guid.NewGuid().ToString(), true);
    var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(dll));
    var directory = Path.Combine(Path.GetTempPath(), "C-sol-permissions-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    File.SetUnixFileMode(directory, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    try
    {
        // Control: creating and reopening a known file needs directory search and write, not listing.
        var control = Path.Combine(directory, "control");
        File.WriteAllText(control, "readable");
        Console.WriteLine($"{assembly.GetName().Version}: raw file control={File.ReadAllText(control)}");
        var file = Path.Combine(directory, "data.db");
        dynamic db = Activator.CreateInstance(assembly.GetType("LiteDB.LiteDatabase"), new object[] { file, null });
        using ((IDisposable)db)
        {
            using (IDisposable reader = db.Execute("INSERT INTO rows VALUES {_id:1, value:'saved'}")) { }
            dynamic reader2 = db.Execute("SELECT COUNT(*) AS n FROM rows");
            using ((IDisposable)reader2)
            {
                reader2.Read();
                Console.WriteLine($"{assembly.GetName().Version}: LiteDB rows={reader2.Current["n"]}");
            }
        }
    }
    catch (Exception ex)
    {
        while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
        Console.WriteLine($"{assembly.GetName().Version}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
    }
    finally
    {
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(directory, true);
        context.Unload();
    }
}
