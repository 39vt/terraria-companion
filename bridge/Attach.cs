using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

internal static class Attach
{
    [DllImport("kernel32",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32",SetLastError=true)] static extern IntPtr VirtualAllocEx(IntPtr process,IntPtr address,UIntPtr size,uint allocation,uint protect);
    [DllImport("kernel32",SetLastError=true)] static extern bool VirtualFreeEx(IntPtr process,IntPtr address,UIntPtr size,uint type);
    [DllImport("kernel32",SetLastError=true)] static extern bool WriteProcessMemory(IntPtr process,IntPtr address,byte[] data,UIntPtr size,out UIntPtr written);
    [DllImport("kernel32",SetLastError=true)] static extern IntPtr CreateRemoteThread(IntPtr process,IntPtr attributes,UIntPtr stack,IntPtr start,IntPtr argument,uint flags,out uint thread);
    [DllImport("kernel32",SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32",SetLastError=true)] static extern bool GetExitCodeThread(IntPtr thread,out uint exit);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32",CharSet=CharSet.Ansi,SetLastError=true)] static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32")] static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32",SetLastError=true)] static extern bool IsWow64Process(IntPtr process,out bool wow64);

    static uint RemoteCall(IntPtr process,IntPtr function,string argument)
    {
        byte[] data=Encoding.Unicode.GetBytes(argument+"\0");
        IntPtr memory=VirtualAllocEx(process,IntPtr.Zero,(UIntPtr)data.Length,0x3000,4);
        if(memory==IntPtr.Zero) throw new Win32Exception();
        IntPtr thread=IntPtr.Zero; bool completed=false;
        try
        {
            UIntPtr written; if(!WriteProcessMemory(process,memory,data,(UIntPtr)data.Length,out written)||written.ToUInt32()!=data.Length)throw new Win32Exception();
            uint tid;thread=CreateRemoteThread(process,IntPtr.Zero,UIntPtr.Zero,function,memory,0,out tid);
            if(thread==IntPtr.Zero)throw new Win32Exception();
            uint wait=WaitForSingleObject(thread,15000);
            if(wait!=0)throw new TimeoutException("Attach call did not finish. Do not repeat until attach status is known; Terraria was left running.");
            completed=true;uint result;if(!GetExitCodeThread(thread,out result))throw new Win32Exception();return result;
        }
        finally {if(thread!=IntPtr.Zero)CloseHandle(thread);if(completed||thread==IntPtr.Zero)VirtualFreeEx(process,memory,UIntPtr.Zero,0x8000);}
    }
    static int Main(string[] args)
    {
        string runtime=args.Length>1?Path.GetFullPath(args[1]):AppDomain.CurrentDomain.BaseDirectory;
        try
        {
            if(args.Length!=2)throw new ArgumentException("Arguments: Terraria-process-ID runtime-directory");
            int pid=int.Parse(args[0]);var target=Process.GetProcessById(pid);
            string exe=target.MainModule.FileName;
            if(!string.Equals(Path.GetFileName(exe),"Terraria.exe",StringComparison.OrdinalIgnoreCase)) throw new Exception("Select a running vanilla Terraria.exe process.");
            using(var hash=SHA256.Create())using(var stream=File.OpenRead(exe))
                if(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant()!="b328576badf48c4247d2c841dbce2c69f768d5e85491d21f72fc36c2d2d3bb01")throw new Exception("Unsupported Terraria build; exact 1.4.6.2 hash required.");
            Directory.CreateDirectory(runtime);string token=Path.Combine(runtime,"bridge-token.txt");
            if(!File.Exists(token)){byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);File.WriteAllText(token,BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant());}
            string error=Path.Combine(runtime,"attach-error.txt");if(File.Exists(error))File.Delete(error);
            IntPtr handle=OpenProcess(0x2|0x8|0x10|0x20|0x400,false,pid);
            if(handle==IntPtr.Zero)throw new Win32Exception();
            try
            {
                bool wow;if(!IsWow64Process(handle,out wow))throw new Win32Exception();
                if(Environment.Is64BitOperatingSystem&&!wow)throw new Exception("The selected process must be 32-bit Terraria.");
                string bootstrap=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CompanionBootstrap.dll");
                target.Refresh();ProcessModule module=target.Modules.Cast<ProcessModule>().FirstOrDefault(m=>string.Equals(m.FileName,bootstrap,StringComparison.OrdinalIgnoreCase));
                IntPtr remoteBase;
                if(module==null)
                {
                    var localKernel=Process.GetCurrentProcess().Modules.Cast<ProcessModule>().First(m=>string.Equals(m.ModuleName,"kernel32.dll",StringComparison.OrdinalIgnoreCase));
                    var remoteKernel=target.Modules.Cast<ProcessModule>().First(m=>string.Equals(m.ModuleName,"kernel32.dll",StringComparison.OrdinalIgnoreCase));
                    IntPtr load=GetProcAddress(GetModuleHandle("kernel32.dll"),"LoadLibraryW");

                    var owner=Process.GetCurrentProcess().Modules.Cast<ProcessModule>().First(m=>load.ToInt64()>=m.BaseAddress.ToInt64()&&load.ToInt64()<m.BaseAddress.ToInt64()+m.ModuleMemorySize);
                    var remoteOwner=target.Modules.Cast<ProcessModule>().First(m=>string.Equals(m.ModuleName,owner.ModuleName,StringComparison.OrdinalIgnoreCase));
                    IntPtr remoteLoad=new IntPtr(remoteOwner.BaseAddress.ToInt64()+load.ToInt64()-owner.BaseAddress.ToInt64());
                    uint loaded=RemoteCall(handle,remoteLoad,bootstrap);if(loaded==0)throw new Exception("Native bootstrap could not be loaded into Terraria.");
                    remoteBase=new IntPtr(unchecked((int)loaded));
                }
                else remoteBase=module.BaseAddress;
                IntPtr local=LoadLibraryEx(bootstrap,IntPtr.Zero,1);if(local==IntPtr.Zero)throw new Win32Exception();
                long rva;try{IntPtr export=GetProcAddress(local,"StartCompanion");if(export==IntPtr.Zero)throw new Exception("Missing bootstrap entry point");rva=export.ToInt64()-local.ToInt64();}finally{FreeLibrary(local);}
                string bridge=File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"current-bridge.txt")).Trim();
                uint code=RemoteCall(handle,new IntPtr(remoteBase.ToInt64()+rva),bridge+"|"+runtime);
                if(code!=0)throw new Exception("Managed attach failed with code 0x"+code.ToString("x8")+(File.Exists(error)?": "+File.ReadAllText(error):""));
                Console.WriteLine("Attach scheduled on Terraria's next update; PID "+pid);
                return 0;
            }
            finally{CloseHandle(handle);}
        }
        catch(Exception ex){Directory.CreateDirectory(runtime);File.WriteAllText(Path.Combine(runtime,"attach-error.txt"),ex.ToString());Console.Error.WriteLine(ex.Message);return 1;}
    }
}
