using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

internal static class Launcher
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetDllDirectory(string path);
    internal static string Install, Token, Runtime;
    internal static Assembly Game;
    internal static string Workspace {
        get {
            string folder=Path.GetDirectoryName(typeof(Launcher).Assembly.Location);
            if(Path.GetFileName(folder)=="versions") folder=Path.GetDirectoryName(folder);
            return Path.GetDirectoryName(folder);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length < 3) throw new ArgumentException("Arguments: installation-directory token runtime-directory [--validate]");
            Install = Path.GetFullPath(args[0]); Token = args[1]; Runtime = Path.GetFullPath(args[2]);
            if (Token.Length < 32) throw new ArgumentException("Authentication token must have at least 32 characters.");
            Directory.CreateDirectory(Runtime);
            string exe = Path.Combine(Install, "Terraria.exe");
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var stream = File.OpenRead(exe))
            {
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (hash != "b328576badf48c4247d2c841dbce2c69f768d5e85491d21f72fc36c2d2d3bb01")
                    throw new InvalidOperationException("Terraria.exe differs from the analyzed 1.4.6.2 build. Revalidate the bridge before using it.");
            }
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            Directory.SetCurrentDirectory(Install);
            SetDllDirectory(Install);
            Game = Assembly.LoadFrom(exe);

            bool testMode = args.Length > 3 && args[3].StartsWith("--", StringComparison.Ordinal);
            string savePath = testMode ? Path.Combine(Runtime,"test-profile") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal),"My Games","Terraria");
            Game.GetType("Terraria.Program",true).GetField("SavePath").SetValue(null,savePath);
            Companion.ConfigureContentPath();
            if (args.Length > 3 && args[3] == "--validate") { Companion.Validate(); return 0; }
            if (args.Length > 3 && args[3] == "--self-test") { Companion.SelfTest(); return 0; }
            if (args.Length > 3 && args[3] == "--transport-test") { Companion.TransportTest(); return 0; }
            if (System.Diagnostics.Process.GetProcessesByName("steam").Length == 0)
                throw new InvalidOperationException("Start Steam and sign in before launching Terraria through the companion. Steam authentication is handled by the original game.");
            Companion.Run();
            return 0;
        }
        catch (Exception ex)
        {
            if (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            string msg = ex.ToString();
            try { File.WriteAllText(Path.Combine(Runtime ?? AppDomain.CurrentDomain.BaseDirectory, "launcher-error.txt"), msg); } catch { }
            Console.Error.WriteLine(msg);
            return 1;
        }
    }

    static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        if (name == "Terraria") return Game ?? Assembly.LoadFrom(Path.Combine(Install, "Terraria.exe"));
        string dll = Path.Combine(Install, name + ".dll");
        if (File.Exists(dll)) return Assembly.LoadFrom(dll);
        if (Game != null)
            foreach (string resource in Game.GetManifestResourceNames())
                if (resource.EndsWith("." + name + ".dll", StringComparison.OrdinalIgnoreCase))
                    using (Stream stream = Game.GetManifestResourceStream(resource))
                    {
                        byte[] bytes = new byte[stream.Length];
                        int read = 0, count;
                        while (read < bytes.Length && (count = stream.Read(bytes, read, bytes.Length-read)) > 0) read += count;
                        return Assembly.Load(bytes);
                    }
        return null;
    }
}
