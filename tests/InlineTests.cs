using System;using System.IO;using System.Linq;using System.Reflection;using System.Net;using System.Net.Sockets;using System.Threading;using System.Collections.Generic;using System.Web.Script.Serialization;using Microsoft.Win32;
class InlineTests{
static Type proxy;static string session;static JavaScriptSerializer json=new JavaScriptSerializer();
static object Call(Type t,string method,params object[] args){return t.GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);}
static int Port(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
static Dictionary<string,object> Read(string p){return json.Deserialize<Dictionary<string,object>>(File.ReadAllText(p));}
static Dictionary<string,object> State(){return Read(Path.Combine(session,"status.json"));}
static Dictionary<string,object> Request(string action,object values){string id=(string)Call(proxy,"Request",action,values);string file=Path.Combine(session,"reply-"+id+".json");for(int i=0;i<200&&!File.Exists(file);i++)Thread.Sleep(100);if(!File.Exists(file))throw new Exception("No reply: "+action);return Read(file);}
static void Assert(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
[STAThread]static int Main(string[] args){
string home=Path.Combine(Path.GetTempPath(),"unified-inline-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);string run="UnifiedInlineTest-"+Guid.NewGuid().ToString("N");
Environment.SetEnvironmentVariable("UNIFIED_APPDATA",home);Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME",run);
try{
int port=Port();File.WriteAllText(Path.Combine(home,"telegram.json"),json.Serialize(new{port=port,secret="00112233445566778899aabbccddeeff",check_updates=false}));
Assembly app=Assembly.LoadFrom(args[0]);proxy=app.GetType("ZapretDesktop.NativeProxy");Call(proxy,"Start");session=(string)proxy.GetField("Session",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
for(int i=0;i<100&&!File.Exists(Path.Combine(session,"status.json"));i++)Thread.Sleep(100);
Assert((bool)State()["running"],"embedded proxy starts in this process");
var cfg=(Dictionary<string,object>)State()["config"];var input=new Dictionary<string,object>(cfg);
input["dc_ip"]="2:149.154.167.220\n4:149.154.167.220";input["port"]="70000";
foreach(string n in new[]{"buf_kb","pool_size","log_max_mb"})input[n]=Convert.ToString(input[n],System.Globalization.CultureInfo.InvariantCulture);
Assert(!(bool)Request("save-settings",input)["ok"],"invalid port rejected without saving");
int next=Port();input["port"]=next.ToString();input["host"]="127.0.0.1";input["cfproxy_user_domain"]="one.example, two.example";input["cfproxy_worker_domain"]="one.workers.dev";input["cfproxy_user_domain_enabled"]=false;input["cfproxy_worker_enabled"]=false;input["verbose"]=true;input["no_secure"]=false;input["h2"]=true;input["buf_kb"]="512";input["pool_size"]="0";input["log_max_mb"]="7.5";input["language"]="en";input["appearance"]="dark";input["autostart"]=true;
Assert((bool)Request("save-settings",input)["ok"],"all settings saved through upstream validation");Thread.Sleep(1000);
using(var c=new TcpClient())c.Connect(IPAddress.Loopback,next);
Assert((bool)State()["running"],"proxy restarted and binds changed port");
var saved=Read(Path.Combine(home,"telegram.json"));Assert(Convert.ToInt32(saved["buf_kb"])==512&&Convert.ToDouble(saved["log_max_mb"])==7.5,"numeric settings persisted");
using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){string command=Convert.ToString(key.GetValue(run));Assert(command.Contains("InlineTests.exe")&&!command.Contains("TgWsProxy.exe"),"autostart points at unified host executable");}
Call(proxy,"Send","stop");Thread.Sleep(1500);Assert(!(bool)State()["running"],"stop operates on embedded engine");
input["autostart"]=false;input["appearance"]="light";Assert((bool)Request("save-settings",input)["ok"],"UI preferences save while stopped");Assert(!(bool)State()["running"],"saving UI preferences does not start stopped proxy");
using(var locked=new FileStream(Path.Combine(session,"status.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){Thread.Sleep(3000);}
Assert(!(bool)Request("test-worker",new{domains="",no_secure=false})["ok"],"worker validation returns inline response without window");
Assert(proxy.GetField("Error",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null).ToString()=="","status file locks do not terminate command loop");
Assert((bool)Request("set-autostart",new{enabled=true})["ok"],"moved startup toggle saves independently of Telegram input edits");
using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))Assert(Convert.ToString(key.GetValue(run)).EndsWith(" --tray"),"autostart launches directly into tray");
Assert((bool)Request("set-autostart",new{enabled=false})["ok"],"startup toggle removes only its own Run entry");
var occupied=new TcpListener(IPAddress.Loopback,next);occupied.Start();Call(proxy,"Send","start");Thread.Sleep(1400);
Assert(!(bool)State()["running"]&&Convert.ToString(State()["error"]).Length>0,"busy port is reported as failed startup");occupied.Stop();
input["port"]=Port().ToString();Assert((bool)Request("save-settings",input)["ok"],"port correction saves after startup failure");Thread.Sleep(700);Assert((bool)State()["running"],"saving corrected port automatically retries failed proxy");
Call(proxy,"Send","restart");Thread.Sleep(2200);Assert((bool)State()["running"],"tray restart command starts embedded proxy again");
var beforeInterface=(Dictionary<string,object>)State()["config"];
Assert((bool)Request("save-interface",new{language="ru",appearance="dark"})["ok"],"Interface preferences save independently from Telegram form");
var afterInterface=Read(Path.Combine(home,"telegram.json"));Assert(Convert.ToString(afterInterface["language"])=="ru"&&Convert.ToString(afterInterface["appearance"])=="dark"&&Convert.ToInt32(afterInterface["port"])==Convert.ToInt32(beforeInterface["port"]),"language and theme persist without modifying proxy connection settings");
Assert((bool)State()["running"],"proxy continues running after interface change");
Assert(!(bool)Request("save-interface",new{language="bad",appearance="dark"})["ok"],"invalid interface preference rejected");
var bundle=app.GetType("ZapretDesktop.BundleSetup");string dir=Path.Combine(home,"portable");string data=Path.Combine(dir,"ZapretTG_data");Directory.CreateDirectory(Path.Combine(data,"bin"));File.WriteAllText(Path.Combine(data,"bin","winws.exe"),"fixture");File.WriteAllText(Path.Combine(data,"general.bat"),"fixture");
Assert((string)Call(bundle,"ResolveInstalledRoot",dir)==data,"existing root detected without pointer or ownership marker");
File.WriteAllText(Path.Combine(home,"bundle-root.txt"),data);Assert((string)Call(bundle,"ResolveInstalledRoot",Path.Combine(home,"moved-exe"))==data,"remembered root survives EXE move");
Console.WriteLine("ALL INLINE TESTS PASSED");return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}finally{try{if(proxy!=null)Call(proxy,"Send","quit");}catch{}try{using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.DeleteValue(run,false);}catch{}Thread.Sleep(800);}
}}
