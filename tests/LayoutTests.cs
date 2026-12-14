using System;using System.Linq;using System.IO;using System.Reflection;using System.Collections.Generic;using System.Windows.Forms;
class LayoutTests{
static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS "+text);}
static IEnumerable<Control> All(Control c){yield return c;foreach(Control x in c.Controls)foreach(var y in All(x))yield return y;}
[STAThread]static int Main(string[] args){try{
var asm=Assembly.LoadFrom(args[0]);var type=asm.GetType("ZapretDesktop.MainForm");
var link=type.GetMethod("TelegramProxyLink",BindingFlags.Static|BindingFlags.NonPublic);
string url=(string)link.Invoke(null,new object[]{"0.0.0.0","1443","00112233445566778899aabbccddeeff"});
Check(url=="tg://proxy?server=127.0.0.1&port=1443&secret=dd00112233445566778899aabbccddeeff","Telegram URI matches upstream dd-secret format and wildcard host");
try{link.Invoke(null,new object[]{"127.0.0.1","70000","bad"});throw new Exception("invalid link accepted");}catch(TargetInvocationException){Console.WriteLine("PASS invalid proxy settings cannot be sent to Telegram");}
using(var form=(Form)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{Path.GetFullPath(args[1]),false},null)){
Func<string,Control> field=name=>(Control)type.GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
var settings=field("telegramSettings");var container=field("telegramContainer");
Check(container.Controls.Contains(settings)&&type.GetField("telegramHome",BindingFlags.Instance|BindingFlags.NonPublic)==null,"Telegram settings are the main page without a home screen");
Check(!All(container).Any(c=>c.Text.Contains("Поддержать")),"donation button removed");
Check(All(container).Count(c=>c is Button&&c.Text=="Открыть в Telegram")==1,"one Open in Telegram button");
Check(!All(container).Any(c=>c is Button&&c.Text=="Настройки Telegram"),"redundant Settings button removed");
Check(!All(form).Any(c=>c.Text=="Файлы Zapret"),"duplicate Zapret files card removed");
Check(new[]{"Включить","Остановить","Перезапустить","Скопировать ссылку","Журнал Telegram","Версия TG WS Proxy"}.All(text=>All(settings).Any(c=>c is Button&&c.Text==text)),"all embedded proxy controls remain on settings page");
Check(All(form).Count(c=>c is Button&&c.Text=="Обновить Zapret")==1&&All(form).Any(c=>c is Button&&c.Text=="Папка Zapret"),"one updater in Parameters and root folder access retained");
var combo=field("strategyBox");var items=combo.GetType().GetProperty("Items").GetValue(combo,null) as System.Collections.ICollection;
Check(items.Count==Directory.GetFiles(args[1],"general*.bat").Length,"strategies populated dynamically from installed root");
}
Console.WriteLine("ALL LAYOUT CHECKS PASSED");return 0;
}catch(Exception ex){Console.WriteLine(ex);return 1;}}
}
