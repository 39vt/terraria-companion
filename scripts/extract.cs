using System;
using System.IO;
using System.Linq;
using System.Reflection;

static class Extract
{
    static void Main(string[] args)
    {
        var assembly = Assembly.ReflectionOnlyLoadFrom(args[0]);
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".ReLogic.dll", StringComparison.OrdinalIgnoreCase));
        using (var input = assembly.GetManifestResourceStream(name))
        using (var output = File.Create(args[1])) input.CopyTo(output);
    }
}
