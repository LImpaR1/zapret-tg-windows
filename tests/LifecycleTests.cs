using System;using System.IO;using System.Reflection;using System.Threading;using System.Linq;using System.Collections.Generic;using System.Windows.Forms;using System.Net;using System.Net.Sockets;using System.Diagnostics;using Microsoft.Win32;using System.Web.Script.Serialization;
class LifecycleTests{
static BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
static void Pump(int ms){DateTime end=DateTime.UtcNow.AddMilliseconds(ms);while(DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(20);}}
static IEnumerable<Control> All(Control c){yield return c;foreach(Control x in c.Controls)foreach(var y in All(x))yield return y;}
[STAThread]static int Main(string[] args){
string home=Path.Combine(Path.GetTempPath(),"unified-lifecycle-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);Environment.SetEnvironmentVariable("UNIFIED_APPDATA",home);
string run="LifecycleTest-"+Guid.NewGuid().ToString("N");Environment.SetEnvironmentVariable("UNIFIED_AUTOSTART_NAME",run);
var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
File.WriteAllText(Path.Combine(home,"telegram.json"),"{\"port\":"+port+",\"secret\":\"00112233445566778899aabbccddeeff\",\"check_updates\":false}");
try{
Application.EnableVisualStyles();Assembly asm=Assembly.LoadFrom(args[0]);Type t=asm.GetType("ZapretDesktop.MainForm"),proxy=asm.GetType("ZapretDesktop.NativeProxy"),entry=asm.GetType("ZapretDesktop.UnifiedEntry");
Check((bool)entry.GetMethod("Acquire",flags).Invoke(null,null),"first instance acquires single-instance lock");
proxy.GetMethod("Start",flags).Invoke(null,null);
var form=(Form)Activator.CreateInstance(t,flags,null,new object[]{Path.GetFullPath(args[1]),false,false},null);form.Show();Pump(1800);
Func<string,object> field=name=>t.GetField(name,flags).GetValue(form);
var telegram=(Control)field("telegramSettings");var container=(Control)field("telegramContainer");
Check(!All(telegram).Any(c=>c is Button&&new[]{"Включить","Остановить","Перезапустить","Версия TG WS Proxy"}.Contains(c.Text)),"proxy action and version buttons absent on Telegram page");
Check(!All(telegram).Any(c=>c.Text=="Telegram · TG WS Proxy"||c.Text=="Запуск Windows"),"old proxy card and Telegram startup section removed");
Check(All(telegram).Count(c=>c.Text=="Скопировать ссылку")==1&&All(telegram).Any(c=>c.Text=="Журнал Telegram"),"top link controls and log action present");
var auto=All(form).First(c=>c.Text=="Запуск Windows").Parent;var updates=All(form).First(c=>c is Button&&c.Text=="Обновить TG WS Proxy").Parent;
Check(auto.Parent==updates.Parent&&auto.Top==updates.Bottom+14,"application startup follows Updates in Parameters");
Check(!All(form).Any(c=>c is Button&&c.Text=="Свернуть в трей"),"obsolete tray button removed");
var service=All(form).First(c=>c is Button&&c.Text=="Установить автозапуск").Parent;var buttons=service.Controls.Cast<Control>().OfType<Button>().ToArray();Check(buttons.Length==2&&buttons[0].Width==buttons[1].Width,"service buttons share full width evenly");
var icon=(NotifyIcon)field("trayIcon");string[] menu=icon.ContextMenuStrip.Items.Cast<ToolStripItem>().Select(i=>i.Text).ToArray();
Check(new[]{"Журнал Telegram","Открыть в Telegram","Скопировать ссылку","Перезапустить Telegram"}.All(x=>menu.Contains(x)),"Telegram actions available from tray");
Check(menu.Last()=="Закрыть приложение","Exit is last tray action");
form.Close();Pump(500);Check(!form.IsDisposed&&!form.Visible&&icon.Visible,"window close hides form and retains tray icon");using(var c=new TcpClient())c.Connect(IPAddress.Loopback,port);Console.WriteLine("PASS proxy remains available after closing window");
using(var second=Process.Start(new ProcessStartInfo(Path.GetFullPath(args[0])){UseShellExecute=false,CreateNoWindow=true})){for(int i=0;i<100&&!second.HasExited;i++)Pump(50);Pump(500);Check(second.HasExited&&form.Visible,"relaunch exits and restores existing hidden window");}
form.WindowState=FormWindowState.Minimized;Pump(150);Check(form.Visible,"ordinary Minimize does not hide to tray");form.WindowState=FormWindowState.Normal;
t.GetMethod("OpenTelegramLog",flags).Invoke(form,null);Pump(100);Check(((Control)field("telegramJournal")).Visible&&((TextBox)field("tgLog")).TextLength>0,"Telegram log page opens and contains actual log data");
var advice=t.GetMethod("TelegramUpdateAdvice",flags);Check(((string)advice.Invoke(null,new object[]{new Dictionary<string,object>{{"has_update",false}}})).Contains("актуальная"),"same-version update leaves core unchanged");Check(((string)advice.Invoke(null,new object[]{new Dictionary<string,object>{{"has_update",true},{"latest","9.0"}}})).Contains("совместимая"),"unsupported update explains compatible-build requirement");Check(((string)advice.Invoke(null,new object[]{new Dictionary<string,object>{{"error","offline"}}})).Contains("недоступен"),"GitHub failure is handled");
t.GetMethod("ExitApplication",flags).Invoke(form,null);Pump(300);Check(form.IsDisposed,"tray Exit closes form");
try{using(var c=new TcpClient())c.Connect(IPAddress.Loopback,port);throw new Exception("proxy still listening");}catch(SocketException){Console.WriteLine("PASS tray Exit releases proxy port");}
Check(File.Exists(Path.Combine(home,"session-"+Process.GetCurrentProcess().Id,"stopped")),"embedded bridge acknowledges shutdown");
// Hidden startup gets a native handle without showing the main window.
using(var hidden=(Form)Activator.CreateInstance(t,flags,null,new object[]{Path.GetFullPath(args[1]),false,true},null)){hidden.Show();Pump(200);Check(hidden.IsHandleCreated&&!hidden.Visible,"--tray startup creates hidden window");t.GetField("allowClose",flags).SetValue(hidden,true);hidden.Close();}
Console.WriteLine("ALL LIFECYCLE TESTS PASSED");return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}finally{using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))key.DeleteValue(run,false);}
}}
