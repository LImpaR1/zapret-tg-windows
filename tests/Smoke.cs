using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Net.Sockets;
class Smoke {
static object Call(Type type,string name,params object[] args){return type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);}
[STAThread] static int Main(string[] args){
try{
string isolated=Path.Combine(Path.GetTempPath(),"unified-native-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(isolated);Environment.SetEnvironmentVariable("UNIFIED_APPDATA",isolated);var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();int port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();File.WriteAllText(Path.Combine(isolated,"telegram.json"),"{\"port\":"+port+",\"secret\":\"00112233445566778899aabbccddeeff\"}");var app=Assembly.LoadFrom(args[0]);var bundle=app.GetType("ZapretDesktop.BundleSetup");var proxy=app.GetType("ZapretDesktop.NativeProxy");
var release=Call(bundle,"Latest");Console.WriteLine("Release "+release.GetType().GetField("Tag",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(release));
string zip=(string)Call(bundle,"Download",release);string stage=(string)Call(bundle,"Unpack",zip);Console.WriteLine("Downloaded and validated "+zip);
string root=Path.Combine(Path.GetTempPath(),"unified-smoke-"+Guid.NewGuid().ToString("N"));Call(bundle,"Apply",stage,root,"test");
string list=Path.Combine(root,"lists","list-general-user.txt");File.WriteAllText(list,"user-preserved.example\r\n");Call(bundle,"Apply",stage,root,"test2");if(File.ReadAllText(list)!="user-preserved.example\r\n")throw new Exception("User list lost");Console.WriteLine("PASS update preserves user lists");
Call(proxy,"Start");string session=(string)proxy.GetField("Session",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
for(int i=0;i<50&&!File.Exists(Path.Combine(session,"status.json"));i++)Thread.Sleep(300);
Console.WriteLine("Python error: "+proxy.GetField("Error",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null));
string status=File.ReadAllText(Path.Combine(session,"status.json"));Console.WriteLine(status);if(!status.Contains("\"running\": true"))throw new Exception("Embedded proxy not running");
using(var client=new TcpClient()){client.Connect("127.0.0.1",port);}Console.WriteLine("PASS local proxy accepts TCP connections");
Call(proxy,"Send","stop");Thread.Sleep(2500);status=File.ReadAllText(Path.Combine(session,"status.json"));Console.WriteLine(status);if(!status.Contains("\"running\": false"))throw new Exception("Proxy stop failed");
Call(proxy,"Send","start");Thread.Sleep(2500);status=File.ReadAllText(Path.Combine(session,"status.json"));Console.WriteLine(status);if(!status.Contains("\"running\": true"))throw new Exception("Embedded proxy not running");
Call(proxy,"Send","quit");Thread.Sleep(1500);Console.WriteLine("SMOKE OK");return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}
}}
