using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ZapretDesktop {
internal static class NativeProxy {
    internal static readonly string Data = Environment.GetEnvironmentVariable("UNIFIED_APPDATA") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretTGUnified");
    internal static string RuntimePath;
    internal static string Session;
    internal static string Error = "";
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32", CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr h, string name);
    [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern bool SetDllDirectory(string path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetHome(IntPtr path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Run([MarshalAs(UnmanagedType.LPStr)] string code);
    static T Function<T>(IntPtr module,string name) where T:class { return Marshal.GetDelegateForFunctionPointer(GetProcAddress(module,name),typeof(T)) as T; }
    internal static void Extract()
    {
        string dataRoot = Path.GetFullPath(Data);
        Directory.CreateDirectory(dataRoot);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var sha = SHA256.Create())
        {
            if (stream == null) throw new IOException("Не найден встроенный пакет TG WS Proxy.");
            string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            RuntimePath = Path.Combine(dataRoot, "runtime-" + hash.Substring(0, 20));
            string ready = Path.Combine(RuntimePath, ".ready");
            if (File.Exists(ready)) return;

            stream.Position = 0;
            string stage = RuntimePath + "-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(stage);
            try
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    foreach (var entry in zip.Entries)
                    {
                        string target = Path.GetFullPath(Path.Combine(stage, entry.FullName));
                        if (!target.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("Некорректный ресурс.");
                        if (entry.FullName.EndsWith("/"))
                        {
                            Directory.CreateDirectory(target);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        entry.ExtractToFile(target, false);
                    }
                }
                File.WriteAllText(Path.Combine(stage, ".ready"), hash);
                try { Directory.Move(stage, RuntimePath); }
                catch (IOException) { if (!File.Exists(ready)) throw; }
            }
            finally
            {
                if (Directory.Exists(stage) &&
                    String.Equals(Path.GetDirectoryName(Path.GetFullPath(stage)), dataRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(stage, true);
            }
        }
    }
    internal static void Start() {
        Extract();
        Session=Path.Combine(Data,"session-"+System.Diagnostics.Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(Session);
        Environment.SetEnvironmentVariable("UNIFIED_DATA",Data);
        Environment.SetEnvironmentVariable("UNIFIED_SESSION",Session);
        Environment.SetEnvironmentVariable("UNIFIED_EXE",Application.ExecutablePath);
        Environment.SetEnvironmentVariable("PYTHONHOME",RuntimePath);
        Environment.SetEnvironmentVariable("PYTHONPATH",Path.Combine(RuntimePath,"Lib","site-packages")+";"+Path.Combine(RuntimePath,"DLLs"));
        Environment.SetEnvironmentVariable("TCL_LIBRARY",Path.Combine(RuntimePath,"tcl","tcl8.6"));
        Environment.SetEnvironmentVariable("TK_LIBRARY",Path.Combine(RuntimePath,"tcl","tk8.6"));
        var thread=new Thread(delegate() {
            try {
                SetDllDirectory(RuntimePath);
                IntPtr dll=LoadLibrary(Path.Combine(RuntimePath,"python312.dll"));
                if(dll==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                IntPtr home=Marshal.StringToHGlobalUni(RuntimePath);
                Function<SetHome>(dll,"Py_SetPythonHome")(home);
                Function<Init>(dll,"Py_Initialize")();
                string path=Path.Combine(RuntimePath,"unified_bridge.py").Replace("\\","/").Replace("'","\\'");
                int rc=Function<Run>(dll,"PyRun_SimpleString")("exec(compile(open('"+path+"', encoding='utf-8').read(), 'unified_bridge.py', 'exec'))");
                if(rc!=0) Error="Не удалось запустить встроенный Python. См. журнал.";
            } catch(Exception ex) {Error=ex.ToString();}
        });
        thread.IsBackground=true; thread.SetApartmentState(ApartmentState.STA); thread.Start();
    }
    internal static void Send(string action) {
        Request(action,null);
    }
    internal static void Shutdown(){
        try{Send("quit");string stopped=Path.Combine(Session,"stopped");for(int i=0;i<50&&!File.Exists(stopped);i++)Thread.Sleep(100);}catch{}
    }
    internal static string Request(string action, object values) {
        if(Session==null) throw new InvalidOperationException("Прокси ещё запускается.");
        string id=Guid.NewGuid().ToString("N");
        string path=Path.Combine(Session,"command-"+DateTime.UtcNow.Ticks+"-"+id+".json");
        string json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new { id=id, action=action, values=values });
        File.WriteAllText(path+".tmp",json,new UTF8Encoding(false));
        File.Move(path+".tmp",path);
        return id;
    }
}
}
