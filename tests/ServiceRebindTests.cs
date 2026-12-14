using System;using System.IO;using System.Reflection;using System.Diagnostics;using System.Linq;using System.ServiceProcess;using System.Threading;
class ServiceRebindTests{
static string exe,root;static bool created;
static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
static void Act(string action,string value=""){
 string report=Path.Combine(Path.GetTempPath(),"install-service-test-"+Guid.NewGuid()+".txt");string command="--elevated \""+action+"\" \""+root+"\" "+(value.Length>0?"\""+value+"\" ":"")+"\""+report+"\"";
 using(var p=Process.Start(new ProcessStartInfo(exe,command){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden})){if(!p.WaitForExit(40000)||p.ExitCode!=0)throw new Exception(File.Exists(report)?File.ReadAllText(report):"Admin operation failed");}
}
[STAThread]static int Main(string[] args){try{
 Check(!ServiceController.GetServices().Any(x=>x.ServiceName=="zapret_unified")&&Process.GetProcessesByName("winws").Length==0,"test starts without existing engine or private service");
 exe=Path.GetFullPath(args[0]);string source=Path.GetFullPath(args[1]);string home=Path.Combine(Path.GetTempPath(),"zapret-rebind-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);root=Path.Combine(home,"Installed files");Directory.CreateDirectory(root);Environment.SetEnvironmentVariable("UNIFIED_APPDATA",home);Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME","ServiceRebindTest-"+Guid.NewGuid().ToString("N"));
 foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){string target=Path.Combine(root,file.Substring(source.Length).TrimStart('\\'));Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(file,target);}
 Act("install-service","general (ALT11).bat");created=true;Thread.Sleep(1000);int pid=Process.GetProcessesByName("winws").Single().Id;
 var assembly=Assembly.LoadFrom(exe);var install=assembly.GetType("ZapretDesktop.DesktopInstallation");install.GetMethod("InstallApplication",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{exe,root,Path.Combine(home,"Start Menu")});
 var info=assembly.GetType("ZapretDesktop.RuntimeInfo").GetMethod("Read").Invoke(null,new object[]{root});string host=(string)info.GetType().GetField("ServiceBinaryPath").GetValue(info);
 Check(String.Equals(host,Path.Combine(root,"ZapretTG.exe"),StringComparison.OrdinalIgnoreCase),"service rebound to installed executable");
 Check(Process.GetProcessesByName("winws").Single().Id==pid,"service path migration does not interrupt current engine");
 exe=Path.Combine(root,"ZapretTG.exe");Act("stop-engine");Act("install-service","general (ALT11).bat");
 using(var service=new ServiceController("zapret_unified"))Check(service.Status==ServiceControllerStatus.Running,"service starts from new permanent executable");
 Console.WriteLine("ALL SERVICE REBIND TESTS PASSED");return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}finally{if(created)try{Act("remove-service");}catch(Exception ex){Console.WriteLine("Cleanup failed: "+ex.Message);}}
}}
