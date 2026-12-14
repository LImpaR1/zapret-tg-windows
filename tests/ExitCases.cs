using System;using System.IO;using System.Linq;using System.Reflection;using System.Windows.Forms;using System.Diagnostics;using System.Threading;using System.Net;using System.Net.Sockets;using System.ServiceProcess;
class ExitCases{
static string exe,root;static BindingFlags flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic;
static void Pump(int ms){var end=DateTime.UtcNow.AddMilliseconds(ms);while(DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(20);}}
static void Act(string action,string value=""){
 string report=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt");string command="--elevated \""+action+"\" \""+root+"\" "+(value.Length>0?"\""+value+"\" ":"")+"\""+report+"\"";
 using(var p=Process.Start(new ProcessStartInfo(exe,command){UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden})){if(!p.WaitForExit(40000)||p.ExitCode!=0)throw new Exception(File.Exists(report)?File.ReadAllText(report):"No admin result");}
}
static void Check(bool yes,string text){if(!yes)throw new Exception(text);Console.WriteLine("PASS "+text);}
[STAThread]static int Main(string[] args){
if(args[0]=="--elevated"){var app=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ZapretTG.exe"));return (int)app.GetType("ZapretDesktop.AdminActions").GetMethod("Run").Invoke(null,new object[]{args.Skip(1).ToArray()});}
bool service=args[2]=="service";exe=Path.GetFullPath(args[0]);root=Path.GetFullPath(args[1]);bool created=false;
try{
 if(ServiceController.GetServices().Any(x=>x.ServiceName=="zapret_unified")||Process.GetProcessesByName("winws").Length>0)throw new Exception("Requires idle own Zapret with no installed service; existing state not changed");
 string home=Path.Combine(Path.GetTempPath(),"unified-exit-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);Environment.SetEnvironmentVariable("UNIFIED_APPDATA",home);
 var listen=new TcpListener(IPAddress.Loopback,0);listen.Start();int port=((IPEndPoint)listen.LocalEndpoint).Port;listen.Stop();File.WriteAllText(Path.Combine(home,"telegram.json"),"{\"port\":"+port+",\"secret\":\"00112233445566778899aabbccddeeff\",\"check_updates\":false}");
 Act(service?"install-service":"start-profile","general (ALT11).bat");created=service;Thread.Sleep(1500);
 Check(Process.GetProcessesByName("winws").Length==1,"real winws runs before application exit");
 var asm=Assembly.LoadFrom(exe);var proxy=asm.GetType("ZapretDesktop.NativeProxy");proxy.GetMethod("Start",flags).Invoke(null,null);var t=asm.GetType("ZapretDesktop.MainForm");
 var form=(Form)Activator.CreateInstance(t,flags,null,new object[]{root,false,true},null);form.Show();Pump(1700);
 t.GetMethod("ExitApplication",flags).Invoke(form,null);for(int i=0;i<200&&!form.IsDisposed;i++)Pump(100);
 Check(form.IsDisposed,"tray Exit finishes application");
 if(service){using(var s=new ServiceController("zapret_unified"))Check(s.Status==ServiceControllerStatus.Running&&Process.GetProcessesByName("winws").Length==1,"installed Zapret service survives application exit");}
 else Check(Process.GetProcessesByName("winws").Length==0,"manual Zapret is stopped on application exit");
 try{using(var c=new TcpClient())c.Connect(IPAddress.Loopback,port);throw new Exception("proxy port remains open");}catch(SocketException){Console.WriteLine("PASS Telegram proxy stopped on application exit");}
 Console.WriteLine("EXIT CASE PASSED "+args[2]);return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}finally{try{Act(created?"remove-service":"stop-engine");}catch(Exception ex){Console.WriteLine("Cleanup: "+ex.Message);}}
}}
