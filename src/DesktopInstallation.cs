using System;using System.IO;using System.Linq;using System.Diagnostics;using System.Reflection;using System.Runtime.InteropServices;using System.Windows.Forms;using Microsoft.Win32;
namespace ZapretDesktop {
internal static class DesktopInstallation {
    internal const string Marker=".zapret-tg-installation";
    internal static string ProgramsFolder {get{return Environment.GetEnvironmentVariable("UNIFIED_START_MENU")??Environment.GetFolderPath(Environment.SpecialFolder.Programs);}}
    static string Record {get{return Path.Combine(NativeProxy.Data,"install-path.txt");}}
    internal static bool Same(string a,string b){return String.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}
    internal static string DefaultFolder(){try{if(File.Exists(Record)){string value=File.ReadAllText(Record).Trim();if(Path.IsPathRooted(value))return value;}}catch{}return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","ZapretTG");}
    internal static bool Owned(string root){try{return File.ReadAllText(Path.Combine(root,Marker)).Trim()=="ZapretTGUnified";}catch{return false;}}
    internal static string InstalledRoot(){string root=DefaultFolder();try{if(Owned(root)&&BundleSetup.Valid(root)&&File.Exists(Path.Combine(root,"ZapretTG.exe")))return Path.GetFullPath(root);}catch{}return null;}
    static Version VersionOf(string file){Version v;try{if(Version.TryParse(FileVersionInfo.GetVersionInfo(file).FileVersion,out v))return v;}catch{}return new Version(0,0,0,0);}
    static void CopyExecutable(string source,string target){
        if(Same(source,target))return;
        if(File.Exists(target)&&VersionOf(target)>=VersionOf(source))return;
        string staged=target+"."+Guid.NewGuid().ToString("N")+".new";File.Copy(source,staged);
        string backup=null;
        try{if(File.Exists(target)){backup=target+"."+Guid.NewGuid().ToString("N")+".previous";File.Move(target,backup);}File.Move(staged,target);}
        catch{if(backup!=null&&!File.Exists(target))File.Move(backup,target);throw;}
        finally{if(File.Exists(staged))File.Delete(staged);}
    }
    static void Set(object obj,string property,object value){obj.GetType().InvokeMember(property,BindingFlags.SetProperty,null,obj,new[]{value});}
    internal static void Shortcut(string root,string programs){
        string dir=Path.Combine(programs,"Zapret + TG");Directory.CreateDirectory(dir);object shell=null,link=null;
        try{shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));link=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{Path.Combine(dir,"Zapret + TG.lnk")});
            Set(link,"TargetPath",Path.Combine(root,"ZapretTG.exe"));Set(link,"WorkingDirectory",root);Set(link,"IconLocation",Path.Combine(root,"ZapretTG.exe")+",0");Set(link,"Description","Zapret + TG — Zapret и Telegram-прокси");link.GetType().InvokeMember("Save",BindingFlags.InvokeMethod,null,link,null);
        }finally{if(link!=null)Marshal.FinalReleaseComObject(link);if(shell!=null)Marshal.FinalReleaseComObject(shell);}
    }
    static string CommandExecutable(string command){if(String.IsNullOrWhiteSpace(command))return "";command=command.Trim();if(command[0]=='"'){int end=command.IndexOf('"',1);return end>1?command.Substring(1,end-1):"";}int at=command.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);return at>=0?command.Substring(0,at+4):"";}
    internal static void InstallApplication(string source,string root,string programs){
        root=Path.GetFullPath(root);if(!BundleSetup.Valid(root)||!File.Exists(Path.Combine(root,".unified-owned")))throw new IOException("В папке нет файлов объединённого Zapret. Выберите отдельную папку установки.");
        string exe=Path.Combine(root,"ZapretTG.exe");CopyExecutable(source,exe);
        RuntimeInfo info=RuntimeInfo.Read(root);
        if(info.ServiceInstalled&&info.ServiceMatchesRoot&&!Same(info.ServiceBinaryPath,exe)){
            string report=Path.Combine(NativeProxy.Data,"install-service-"+Guid.NewGuid().ToString("N")+".txt");Directory.CreateDirectory(NativeProxy.Data);
            using(var helper=Process.Start(new ProcessStartInfo(exe,"--elevated rebind-service \""+root+"\" \""+report+"\""){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden})){
                if(!helper.WaitForExit(30000)||helper.ExitCode!=0)throw new IOException(File.Exists(report)?File.ReadAllText(report):"Не удалось обновить путь службы. Повторите установку.");
            }
        }
        Shortcut(root,programs);
        string runName=Environment.GetEnvironmentVariable("UNIFIED_AUTOSTART_NAME")??"ZapretTGUnified";
        using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
            if(key!=null){string old=CommandExecutable(Convert.ToString(key.GetValue(runName,"")));if(old.Length>0)key.SetValue(runName,"\""+exe+"\" --tray");}
        }
        Directory.CreateDirectory(NativeProxy.Data);File.WriteAllText(Path.Combine(root,Marker),"ZapretTGUnified");File.WriteAllText(Path.Combine(root,".zapret-tg-root"),root);File.WriteAllText(BundleSetup.State,root);File.WriteAllText(Record,root);
    }
    internal static bool Forward(string[] args){
        string root=InstalledRoot();if(root==null)return false;string target=Path.Combine(root,"ZapretTG.exe");
        if(Same(Application.ExecutablePath,target))return false;
        InstallApplication(Application.ExecutablePath,root,ProgramsFolder);
        UnifiedEntry.Release();Process.Start(new ProcessStartInfo(target,args.Contains("--tray")?"--tray":""){UseShellExecute=true,WorkingDirectory=root});return true;
    }
}
}
