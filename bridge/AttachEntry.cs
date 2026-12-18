using System;
using System.IO;
using System.Reflection;
using System.Linq;

namespace TerrariaCompanion
{
    public static class AttachEntry
    {
        static string DirectoryPath;
        public static int Start(string runtime)
        {
            try
            {
                DirectoryPath=Path.GetDirectoryName(typeof(AttachEntry).Assembly.Location);
                if(Path.GetFileName(DirectoryPath)=="versions") DirectoryPath=Path.GetDirectoryName(DirectoryPath);
                AppDomain.CurrentDomain.AssemblyResolve-=Resolve;
                AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
                Launcher.Game=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="Terraria");
                if(Launcher.Game==null) throw new InvalidOperationException("No running Terraria assembly in the default CLR domain.");
                Launcher.Install=Path.GetDirectoryName(Launcher.Game.Location);
                Launcher.Runtime=Path.GetFullPath(runtime);
                Launcher.Token=File.ReadAllText(Path.Combine(Launcher.Runtime,"bridge-token.txt")).Trim();
                if(Launcher.Token.Length<32) throw new InvalidOperationException("Invalid attach token");

                foreach(Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if(assembly==typeof(AttachEntry).Assembly||!assembly.GetName().Name.StartsWith("TerrariaBridge_",StringComparison.Ordinal))continue;
                    Type old=assembly.GetType("Companion",false);
                    if(old==null)continue;
                    var flags=BindingFlags.Static|BindingFlags.NonPublic;
                    FieldInfo attached=old.GetField("Attached",flags),requested=old.GetField("DetachRequested",flags);
                    if(attached!=null&&requested!=null&&(bool)attached.GetValue(null))requested.SetValue(null,true);
                }
                Companion.ScheduleAttach();
                return 0;
            }
            catch(Exception ex)
            {
                File.WriteAllText(Path.Combine(runtime,"attach-error.txt"),ex.ToString());
                return 1;
            }
        }
        static Assembly Resolve(object sender,ResolveEventArgs args)
        {
            string name=new AssemblyName(args.Name).Name;
            Assembly existing=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name==name);
            if(existing!=null) return existing;
            string path=Path.Combine(DirectoryPath,name+".dll");
            if(File.Exists(path)) return Assembly.LoadFrom(path);
            return null;
        }
    }
}
