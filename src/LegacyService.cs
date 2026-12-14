using System;using System.IO;using System.Security.Cryptography;using System.Text;using System.ServiceProcess;using Microsoft.Win32;
namespace ZapretDesktop {
internal static class LegacyService {
    internal static bool Running(){try{using(var service=new ServiceController("zapret"))return service.Status==ServiceControllerStatus.Running;}catch{return false;}}
    internal static bool AutoStartEnabled(){using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret"))return key!=null&&Convert.ToInt32(key.GetValue("Start",3))==2;}
    static string Fingerprint(){using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\zapret")){if(key==null)return "";string image=Convert.ToString(key.GetValue("ImagePath",""));using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(image)));}}
    internal static bool Paused(string root){return File.Exists(Marker(root));}
    static string Marker(string root){return Path.Combine(root,".app-state","paused-legacy-service");}
    internal static void Pause(string root){
        if(!Running())return;
        string marker=Marker(root);Directory.CreateDirectory(Path.GetDirectoryName(marker));File.WriteAllText(marker,Fingerprint());
        using(var service=new ServiceController("zapret")){service.Stop();service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(25));}
    }
    internal static void Restore(string root){
        string marker=Marker(root);if(!File.Exists(marker))return;
        // The user may have uninstalled the old service since the last switch.
        // Its absence is not a failure to stop our own engine.
        if(Fingerprint().Length==0){File.Delete(marker);return;}
        if(File.ReadAllText(marker)!=Fingerprint())throw new IOException("Настройки прежней службы изменились. Запустите прежний Zapret вручную.");
        if(!Running())using(var service=new ServiceController("zapret")){service.Start();service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(25));}
        File.Delete(marker);
    }
    internal static void ReleaseDriver(string root){
        // Never unload a driver used by a different Zapret or other WinDivert app.
        foreach (string name in BundleSetup.EngineNames)
        {
            var processes = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
            foreach (var process in processes) process.Dispose();
            if (processes.Length != 0) return;
        }
        try{using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDivert")){
            string image=key==null?"":Convert.ToString(key.GetValue("ImagePath",""));
            if(image.StartsWith(@"\??\"))image=image.Substring(4);
            if(!String.Equals(Path.GetFullPath(image.Trim('"')),Path.Combine(root,"bin","WinDivert64.sys"),StringComparison.OrdinalIgnoreCase))return;
            using(var driver=new ServiceController("WinDivert")){if(driver.Status==ServiceControllerStatus.Running){driver.Stop();driver.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(10));}}
        }}catch{}
    }
}
}
